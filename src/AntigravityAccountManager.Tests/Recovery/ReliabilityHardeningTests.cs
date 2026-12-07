using System.Text.Json;
using AntigravityAccountManager.Core.Backups;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.FileSystem;
using AntigravityAccountManager.Infrastructure.Security;
using Xunit;

namespace AntigravityAccountManager.Tests.Recovery;

public sealed class ReliabilityHardeningTests : IDisposable
{
    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), $"agy-rel-{Guid.NewGuid():N}"[..22]);

    public ReliabilityHardeningTests()
    {
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_rootDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task BackupRetention_PrunesOldBackups_ButNeverDeletesLastKnownGood()
    {
        var backupRoot = Path.Combine(_rootDir, "retention-backups");
        Directory.CreateDirectory(backupRoot);

        // Create 4 backups where the OLDEST one is explicitly marked as last known-good
        var baseTime = DateTimeOffset.UtcNow.AddHours(-4);
        await SeedManifestDirAsync(backupRoot, "bkp_1_oldest_lkg", baseTime.AddHours(0));
        await SeedManifestDirAsync(backupRoot, "bkp_2", baseTime.AddHours(1));
        await SeedManifestDirAsync(backupRoot, "bkp_3", baseTime.AddHours(2));
        await SeedManifestDirAsync(backupRoot, "bkp_4_newest", baseTime.AddHours(3));

        var retention = new BackupRetentionService(new InMemoryRedactedLogger());
        var result = await retention.ApplyRetentionAsync(
            backupRoot,
            new BackupRetentionPolicy(MaxBackupsToKeep: 2),
            lastKnownGoodBackupId: "bkp_1_oldest_lkg",
            CancellationToken.None);

        // bkp_4_newest and bkp_3 kept by count (2), PLUS bkp_1_oldest_lkg MUST be protected -> only bkp_2 deleted
        Assert.Equal("bkp_1_oldest_lkg", result.ProtectedLastKnownGoodBackupId);
        Assert.Equal(1, result.DeletedCount);
        Assert.Contains("bkp_2", result.DeletedBackupIds);
        Assert.True(Directory.Exists(Path.Combine(backupRoot, "bkp_1_oldest_lkg")));
        Assert.True(Directory.Exists(Path.Combine(backupRoot, "bkp_4_newest")));
        Assert.False(Directory.Exists(Path.Combine(backupRoot, "bkp_2")));
    }

    [Fact]
    public async Task BackupRetention_SkipsCorruptedManifestWithoutSilentDelete()
    {
        var backupRoot = Path.Combine(_rootDir, "corrupt-backups");
        var badDir = Path.Combine(backupRoot, "bkp_corrupt");
        Directory.CreateDirectory(badDir);
        await File.WriteAllTextAsync(Path.Combine(badDir, FileSystemBackupRestoreService.ManifestFileName), "{ invalid json");

        var logger = new InMemoryRedactedLogger();
        var retention = new BackupRetentionService(logger);
        var result = await retention.ApplyRetentionAsync(backupRoot, new BackupRetentionPolicy(1), null, CancellationToken.None);

        Assert.Equal(0, result.DeletedCount);
        Assert.True(Directory.Exists(badDir));
        Assert.Contains(logger.Entries, e => e.Contains("manifest unreadable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CompatibilityRegistry_EnforcesStrictVersionGate()
    {
        var registry = new CompatibilityRegistry();
        registry.Register(new VersionCompatibilityRecord(
            "Antigravity IDE", "2.5.0", CompatibilityClassification.Unsupported, "legacy-sqlite", "Legacy SQLite-only schema not enabled."));

        // Exact verified versions
        Assert.True(registry.Evaluate("Antigravity IDE", "2.9.0").IsSupported);
        Assert.True(registry.Evaluate("Antigravity", "2.36.0").IsSupported);
        Assert.True(registry.Evaluate("Antigravity", "2.38.0").IsSupported);

        // Safe 2.x auto-update range
        Assert.True(registry.Evaluate("Antigravity IDE", "2.12.0").IsSupported);
        Assert.True(registry.Evaluate("Antigravity", "2.45.0").IsSupported);

        // Legacy, explicitly unsupported, future major 3.0+, and empty versions remain blocked
        Assert.False(registry.Evaluate("Antigravity IDE", "2.5.0").IsSupported);
        Assert.False(registry.Evaluate("Antigravity IDE", "3.0.0").IsSupported);
        Assert.False(registry.Evaluate("Antigravity", "2.30.0").IsSupported);
        Assert.False(registry.Evaluate("Antigravity", "3.0.0").IsSupported);
        Assert.False(registry.Evaluate("Antigravity IDE", "").IsSupported);
    }

    [Fact]
    public async Task AccountSwitch_ConcurrentSwitchIsRejectedDeterministically()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new ConcurrencyHarness(gate);

        var firstTask = harness.Service.SwitchAsync("profile-B", "profile-A");
        await harness.EnteredPreflight.Task;

        var secondResult = await harness.Service.SwitchAsync("profile-B", "profile-A");
        Assert.False(secondResult.Succeeded);
        Assert.Equal(SwitchState.Aborted, secondResult.FinalState);
        Assert.Equal(SwitchFailureCategory.SwitchAlreadyInProgress, secondResult.FailureCategory);

        gate.SetResult();
        var firstResult = await firstTask;
        Assert.True(firstResult.Succeeded);
    }

    [Fact]
    public async Task AccountSwitch_RollbackValidatesPreviousAccount_AndEscalatesIfValidationFails()
    {
        // Case 1: Rollback succeeds and validates previous account A
        var okHarness = new RollbackValidationHarness(rollbackValidationSucceeds: true);
        var rolledBack = await okHarness.Service.SwitchAsync("profile-B", "profile-A", CancellationToken.None, expectedPreviousAccountId: "a@example.test");
        Assert.False(rolledBack.Succeeded);
        Assert.Equal(SwitchState.RolledBack, rolledBack.FinalState);
        Assert.Equal("a@example.test", rolledBack.ValidatedAccountId);

        // Case 2: Post-rollback validation fails -> escalates to RecoveryRequired with manual steps
        var failHarness = new RollbackValidationHarness(rollbackValidationSucceeds: false);
        var recovery = await failHarness.Service.SwitchAsync("profile-B", "profile-A", CancellationToken.None, expectedPreviousAccountId: "a@example.test");
        Assert.False(recovery.Succeeded);
        Assert.Equal(SwitchState.RecoveryRequired, recovery.FinalState);
        Assert.Equal(SwitchFailureCategory.RollbackFailed, recovery.FailureCategory);
        Assert.NotEmpty(recovery.ManualRecoverySteps);
    }

    [Fact]
    public async Task RedactedFileLogger_WritesStructuredJsonlAndScrubsSecrets()
    {
        var logDir = Path.Combine(_rootDir, "logs");
        var logger = new RedactedFileLogger(logDir);

        logger.Info("Switching profile with Authorization: Bearer secret_abc_1234567890");
        logger.Error("Auth error", new InvalidOperationException("Failed with refresh_token=1//0gSECRET_REFRESH_999 and ya29.a0SECRET_ACCESS_888"));

        var content = await File.ReadAllTextAsync(logger.LogFilePath);
        Assert.DoesNotContain("secret_abc_1234567890", content);
        Assert.DoesNotContain("SECRET_REFRESH_999", content);
        Assert.DoesNotContain("SECRET_ACCESS_888", content);
        Assert.Contains("[REDACTED]", content);
    }

    private static async Task SeedManifestDirAsync(string root, string backupId, DateTimeOffset createdUtc)
    {
        var dir = Path.Combine(root, backupId);
        Directory.CreateDirectory(dir);
        var manifest = new BackupManifest(backupId, "profile-A", "Antigravity IDE", "2.9.0", createdUtc, [], true, 32, "HASH", BackupStatus.Verified);
        await File.WriteAllTextAsync(Path.Combine(dir, FileSystemBackupRestoreService.ManifestFileName), JsonSerializer.Serialize(manifest));
    }

    private sealed class ConcurrencyHarness :
        IProfileStorageDiscovery, IProfileSnapshotStore, IAntigravityProcessController,
        IProfileBackupService, IProfileRestoreService, IAccountStateValidator
    {
        private readonly TaskCompletionSource _gate;
        public TaskCompletionSource EnteredPreflight { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public AccountSwitchService Service { get; }

        public ConcurrencyHarness(TaskCompletionSource gate)
        {
            _gate = gate;
            Service = new AccountSwitchService(this, new CompatibilityRegistry(), this, this, this, this, this, new InMemoryRedactedLogger());
        }

        public async Task<ProfileStorageMap?> DiscoverAsync(CancellationToken ct)
        {
            EnteredPreflight.TrySetResult();
            await _gate.Task;
            return new ProfileStorageMap("Antigravity IDE", "2.9.0", "exe", "db", "gemini:antigravity", "daemon");
        }

        public Task<ProfileSnapshot?> GetSnapshotAsync(string id, CancellationToken ct) =>
            Task.FromResult<ProfileSnapshot?>(new ProfileSnapshot(id, "b@example.test", "Antigravity IDE", "2.9.0", "snap",
                new BackupManifest("m", id, "Antigravity IDE", "2.9.0", DateTimeOffset.UtcNow, [], true, 10, "H", BackupStatus.Verified)));
        public Task<bool> IsRunningAsync(CancellationToken ct) => Task.FromResult(false);
        public Task<bool> StopAsync(CancellationToken ct) => Task.FromResult(true);
        public Task<int> StartAsync(string exe, CancellationToken ct) => Task.FromResult(1234);
        public Task<BackupResult> CreateBackupAsync(ProfileStorageMap s, string id, CancellationToken ct) =>
            Task.FromResult(new BackupResult(true, "bkp", new BackupManifest("b1", id, s.ClientName, s.AntigravityVersion, DateTimeOffset.UtcNow, [], true, 10, "H", BackupStatus.Verified)));
        public Task<BackupVerificationResult> VerifyBackupAsync(string d, BackupManifest m, CancellationToken ct) => Task.FromResult(new BackupVerificationResult(true));
        public Task<StageResult> StageAsync(ProfileSnapshot s, CancellationToken ct) => Task.FromResult(new StageResult(true, new StagedRestore("stg", "dir", s)));
        public Task<RestoreResult> ActivateStagedAsync(StagedRestore s, ProfileStorageMap t, CancellationToken ct) => Task.FromResult(new RestoreResult(true));
        public Task<RestoreResult> RestoreBackupAsync(string d, BackupManifest m, ProfileStorageMap t, CancellationToken ct) => Task.FromResult(new RestoreResult(true));
        public Task CleanupStagingAsync(StagedRestore s, CancellationToken ct) => Task.CompletedTask;
        public Task<AccountValidationResult> ValidateAsync(string exp, int pid, ProfileStorageMap s, CancellationToken ct) =>
            Task.FromResult(new AccountValidationResult(true, exp));
    }

    private sealed class RollbackValidationHarness :
        IProfileStorageDiscovery, IProfileSnapshotStore, IAntigravityProcessController,
        IProfileBackupService, IProfileRestoreService, IAccountStateValidator
    {
        private readonly bool _rollbackValidationSucceeds;
        private int _validationCalls;
        public AccountSwitchService Service { get; }

        public RollbackValidationHarness(bool rollbackValidationSucceeds)
        {
            _rollbackValidationSucceeds = rollbackValidationSucceeds;
            Service = new AccountSwitchService(this, new CompatibilityRegistry(), this, this, this, this, this, new InMemoryRedactedLogger());
        }

        public Task<ProfileStorageMap?> DiscoverAsync(CancellationToken ct) =>
            Task.FromResult<ProfileStorageMap?>(new ProfileStorageMap("Antigravity IDE", "2.9.0", "exe", "db", "gemini:antigravity", "daemon"));
        public Task<ProfileSnapshot?> GetSnapshotAsync(string id, CancellationToken ct) =>
            Task.FromResult<ProfileSnapshot?>(new ProfileSnapshot(id, "b@example.test", "Antigravity IDE", "2.9.0", "snap",
                new BackupManifest("m", id, "Antigravity IDE", "2.9.0", DateTimeOffset.UtcNow, [], true, 10, "H", BackupStatus.Verified)));
        public Task<bool> IsRunningAsync(CancellationToken ct) => Task.FromResult(false);
        public Task<bool> StopAsync(CancellationToken ct) => Task.FromResult(true);
        public Task<int> StartAsync(string exe, CancellationToken ct) => Task.FromResult(2222);
        public Task<BackupResult> CreateBackupAsync(ProfileStorageMap s, string id, CancellationToken ct) =>
            Task.FromResult(new BackupResult(true, "bkp", new BackupManifest("b1", id, s.ClientName, s.AntigravityVersion, DateTimeOffset.UtcNow, [], true, 10, "H", BackupStatus.Verified)));
        public Task<BackupVerificationResult> VerifyBackupAsync(string d, BackupManifest m, CancellationToken ct) => Task.FromResult(new BackupVerificationResult(true));
        public Task<StageResult> StageAsync(ProfileSnapshot s, CancellationToken ct) => Task.FromResult(new StageResult(true, new StagedRestore("stg", "dir", s)));
        public Task<RestoreResult> ActivateStagedAsync(StagedRestore s, ProfileStorageMap t, CancellationToken ct) => Task.FromResult(new RestoreResult(true));
        public Task<RestoreResult> RestoreBackupAsync(string d, BackupManifest m, ProfileStorageMap t, CancellationToken ct) => Task.FromResult(new RestoreResult(true));
        public Task CleanupStagingAsync(StagedRestore s, CancellationToken ct) => Task.CompletedTask;

        public Task<AccountValidationResult> ValidateAsync(string exp, int pid, ProfileStorageMap s, CancellationToken ct)
        {
            _validationCalls++;
            // First validation (target B) always fails to trigger rollback
            if (_validationCalls == 1)
            {
                return Task.FromResult(new AccountValidationResult(false, "wrong@example.test", "Target mismatch"));
            }
            // Second validation (rollback to A) controlled by test
            return Task.FromResult(_rollbackValidationSucceeds
                ? new AccountValidationResult(true, exp)
                : new AccountValidationResult(false, "still-broken@example.test", "Rollback validation failed"));
        }
    }
}
