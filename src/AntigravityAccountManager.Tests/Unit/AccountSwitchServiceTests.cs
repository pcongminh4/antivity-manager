using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Antigravity;
using Xunit;

namespace AntigravityAccountManager.Tests.Unit;

public sealed class AccountSwitchServiceTests
{
    private const string AccountA = "account-a@example.test";
    private const string AccountB = "account-b@example.test";

    [Fact]
    public async Task Switch_A_To_B_Succeeds_WithIndependentValidation()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true);
        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.True(result.Succeeded);
        Assert.Equal(SwitchState.Completed, result.FinalState);
        Assert.Equal(AccountB, result.ValidatedAccountId);
        Assert.Equal(AccountB, harness.ActiveAccount);
        Assert.Contains(SwitchState.BackupCurrentState, result.StateTrace);
        Assert.Contains(SwitchState.ValidateTargetAccount, result.StateTrace);
    }

    [Fact]
    public async Task Switch_B_To_A_Succeeds_WithIndependentValidation()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountB, isRunning: true);
        var result = await harness.Service.SwitchAsync("profile-A", "profile-B");

        Assert.True(result.Succeeded);
        Assert.Equal(SwitchState.Completed, result.FinalState);
        Assert.Equal(AccountA, result.ValidatedAccountId);
        Assert.Equal(AccountA, harness.ActiveAccount);
    }

    [Fact]
    public async Task Switch_A_To_B_To_A_Repeated_10_Times_AllPass()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true);

        for (var i = 1; i <= 10; i++)
        {
            var toB = await harness.Service.SwitchAsync("profile-B", "profile-A");
            Assert.True(toB.Succeeded, $"Cycle {i} A->B failed: {toB.Summary}");
            Assert.Equal(AccountB, toB.ValidatedAccountId);

            var toA = await harness.Service.SwitchAsync("profile-A", "profile-B");
            Assert.True(toA.Succeeded, $"Cycle {i} B->A failed: {toA.Summary}");
            Assert.Equal(AccountA, toA.ValidatedAccountId);
        }

        Assert.Equal(20, harness.BackupCount);
    }

    [Fact]
    public async Task Switch_WhenAntigravityAlreadyClosed_SucceedsWithoutCallingStop()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: false);
        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.True(result.Succeeded);
        Assert.Equal(0, harness.StopCalls);
        Assert.Equal(AccountB, harness.ActiveAccount);
    }

    [Fact]
    public async Task Switch_WhenAntigravityRefusesToClose_AbortsWithoutTouchingState()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            RefuseToStop = true
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Aborted, result.FinalState);
        Assert.Equal(SwitchFailureCategory.ProcessRefusedToStop, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
        Assert.Equal(0, harness.BackupCount);
        Assert.Equal(0, harness.ActivationCalls);
    }

    [Fact]
    public async Task Switch_WhenBackupFails_AbortsWithoutTouchingState()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            FailBackup = true
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Aborted, result.FinalState);
        Assert.Equal(SwitchFailureCategory.BackupFailed, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
        Assert.Equal(0, harness.ActivationCalls);
    }

    [Fact]
    public async Task Switch_WhenBackupHashVerificationFails_AbortsWithoutTouchingState()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            FailBackupVerification = true
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Aborted, result.FinalState);
        Assert.Equal(SwitchFailureCategory.BackupVerificationFailed, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
        Assert.Equal(0, harness.ActivationCalls);
    }

    [Fact]
    public async Task Switch_WhenTargetSnapshotMissing_AbortsCleanly()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true);
        var result = await harness.Service.SwitchAsync("profile-missing", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Aborted, result.FinalState);
        Assert.Equal(SwitchFailureCategory.TargetSnapshotMissing, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
    }

    [Fact]
    public async Task Switch_WhenTargetSnapshotVersionUnsupported_AbortsCleanly()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true);
        var result = await harness.Service.SwitchAsync("profile-unsupported-version", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Aborted, result.FinalState);
        Assert.Equal(SwitchFailureCategory.TargetSnapshotIncompatible, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
    }

    [Fact]
    public async Task Switch_WhenInstalledVersionUnsupported_AbortsCleanly()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true, installedVersion: "9.9.9");
        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Aborted, result.FinalState);
        Assert.Equal(SwitchFailureCategory.UnsupportedVersion, result.FailureCategory);
    }

    [Fact]
    public async Task Switch_WhenRestoreFailsHalfway_RollsBackToPreviousAccount()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            FailActivationHalfway = true
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.RolledBack, result.FinalState);
        Assert.Equal(SwitchFailureCategory.ActivationFailed, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
        Assert.Contains(SwitchState.RollingBack, result.StateTrace);
    }

    [Fact]
    public async Task Switch_WhenAppFailsToLaunch_RollsBackToPreviousAccount()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            FailLaunch = true
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.RolledBack, result.FinalState);
        Assert.Equal(SwitchFailureCategory.LaunchFailed, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
    }

    [Fact]
    public async Task Switch_WhenValidationReportsWrongAccount_RollsBackToPreviousAccount()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            OverrideValidatedAccount = "unexpected-account@example.test"
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.RolledBack, result.FinalState);
        Assert.Equal(SwitchFailureCategory.ValidationFailed, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
    }

    [Fact]
    public async Task Switch_WhenDiskFullDuringBackup_AbortsCleanly()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            SimulateDiskFullOnBackup = true
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Aborted, result.FinalState);
        Assert.Equal(SwitchFailureCategory.DiskFull, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
    }

    [Fact]
    public async Task Switch_WhenAccessDeniedOnBackup_AbortsCleanly()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            SimulateAccessDeniedOnBackup = true
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Aborted, result.FinalState);
        Assert.Equal(SwitchFailureCategory.AccessDenied, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
    }

    [Fact]
    public async Task Switch_WhenUserCancelsBeforeActivation_CancelsCleanlyWithoutMutatingState()
    {
        using var cts = new CancellationTokenSource();
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            OnAfterStage = () => cts.Cancel()
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A", cts.Token);

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.Cancelled, result.FinalState);
        Assert.Equal(SwitchFailureCategory.Cancelled, result.FailureCategory);
        Assert.Equal(AccountA, harness.ActiveAccount);
        Assert.Equal(0, harness.ActivationCalls);
        Assert.True(harness.StagingCleanedUp);
    }

    [Fact]
    public async Task Switch_WhenRollbackFails_EntersRecoveryRequiredWithManualSteps()
    {
        var harness = new FakeSwitchHarness(activeAccount: AccountA, isRunning: true)
        {
            FailLaunch = true,
            FailRollback = true
        };

        var result = await harness.Service.SwitchAsync("profile-B", "profile-A");

        Assert.False(result.Succeeded);
        Assert.Equal(SwitchState.RecoveryRequired, result.FinalState);
        Assert.Equal(SwitchFailureCategory.RollbackFailed, result.FailureCategory);
        Assert.NotEmpty(result.ManualRecoverySteps);
        Assert.Contains(result.ManualRecoverySteps, s => s.Contains("state.vscdb", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(result.PreSwitchBackupId);
    }

    private sealed class FakeSwitchHarness :
        IProfileStorageDiscovery,
        IProfileSnapshotStore,
        IAntigravityProcessController,
        IProfileBackupService,
        IProfileRestoreService,
        IAccountStateValidator
    {
        private readonly ProfileStorageMap _storage;
        private readonly Dictionary<string, ProfileSnapshot> _snapshots;
        private readonly Dictionary<string, string> _backupAccountMap = [];
        private bool _isRunning;
        private int _pid = 1000;

        public string ActiveAccount { get; private set; }
        public int StopCalls { get; private set; }
        public int BackupCount { get; private set; }
        public int ActivationCalls { get; private set; }
        public bool StagingCleanedUp { get; private set; }

        public bool RefuseToStop { get; set; }
        public bool FailBackup { get; set; }
        public bool FailBackupVerification { get; set; }
        public bool SimulateDiskFullOnBackup { get; set; }
        public bool SimulateAccessDeniedOnBackup { get; set; }
        public bool FailActivationHalfway { get; set; }
        public bool FailLaunch { get; set; }
        public bool FailRollback { get; set; }
        public string? OverrideValidatedAccount { get; set; }
        public Action? OnAfterStage { get; set; }

        public InMemoryRedactedLogger Logger { get; } = new();
        public AccountSwitchService Service { get; }

        public FakeSwitchHarness(string activeAccount, bool isRunning, string installedVersion = "2.9.0")
        {
            ActiveAccount = activeAccount;
            _isRunning = isRunning;
            _storage = new ProfileStorageMap(
                "Antigravity IDE",
                installedVersion,
                @"C:\Test\Antigravity IDE.exe",
                @"C:\Test\User\globalStorage\state.vscdb",
                "gemini:antigravity",
                @"C:\Test\daemon");

            _snapshots = new Dictionary<string, ProfileSnapshot>(StringComparer.OrdinalIgnoreCase)
            {
                ["profile-A"] = MakeSnapshot("profile-A", AccountA, "2.9.0"),
                ["profile-B"] = MakeSnapshot("profile-B", AccountB, "2.9.0"),
                ["profile-unsupported-version"] = MakeSnapshot("profile-unsupported-version", AccountB, "1.0.0")
            };

            Service = new AccountSwitchService(
                this,
                new DefaultVersionCompatibilityPolicy(),
                this,
                this,
                this,
                this,
                this,
                Logger);
        }

        private static ProfileSnapshot MakeSnapshot(string id, string account, string version) =>
            new(id, account, "Antigravity IDE", version, $@"C:\Test\Snapshots\{id}",
                new BackupManifest($"m_{id}", id, "Antigravity IDE", version, DateTimeOffset.UtcNow, [], true, 64, "ABC", BackupStatus.Verified));

        public Task<ProfileStorageMap?> DiscoverAsync(CancellationToken ct) => Task.FromResult<ProfileStorageMap?>(_storage);

        public Task<ProfileSnapshot?> GetSnapshotAsync(string profileId, CancellationToken ct) =>
            Task.FromResult(_snapshots.TryGetValue(profileId, out var s) ? s : null);

        public Task<bool> IsRunningAsync(CancellationToken ct) => Task.FromResult(_isRunning);

        public Task<bool> StopAsync(CancellationToken ct)
        {
            StopCalls++;
            if (RefuseToStop)
            {
                return Task.FromResult(false);
            }
            _isRunning = false;
            return Task.FromResult(true);
        }

        public Task<int> StartAsync(string executablePath, CancellationToken ct)
        {
            if (FailLaunch)
            {
                throw new InvalidOperationException("Simulated launch failure.");
            }
            _isRunning = true;
            return Task.FromResult(++_pid);
        }

        public Task<BackupResult> CreateBackupAsync(ProfileStorageMap storage, string sourceProfileId, CancellationToken ct)
        {
            if (SimulateDiskFullOnBackup)
            {
                throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
            }
            if (SimulateAccessDeniedOnBackup)
            {
                throw new UnauthorizedAccessException("Access to state.vscdb is denied.");
            }
            if (FailBackup)
            {
                return Task.FromResult(new BackupResult(false, null, null, SwitchFailureCategory.BackupFailed, "Simulated backup failure."));
            }

            BackupCount++;
            var id = $"bkp_{BackupCount}";
            _backupAccountMap[id] = ActiveAccount;
            var manifest = new BackupManifest(id, sourceProfileId, storage.ClientName, storage.AntigravityVersion, DateTimeOffset.UtcNow, [], true, 64, "HASH", BackupStatus.Verified);
            return Task.FromResult(new BackupResult(true, $@"C:\Test\Backups\{id}", manifest));
        }

        public Task<BackupVerificationResult> VerifyBackupAsync(string backupDirectory, BackupManifest manifest, CancellationToken ct)
        {
            return Task.FromResult(FailBackupVerification
                ? new BackupVerificationResult(false, "Simulated SHA-256 mismatch.")
                : new BackupVerificationResult(true));
        }

        public Task<StageResult> StageAsync(ProfileSnapshot snapshot, CancellationToken ct)
        {
            var staged = new StagedRestore($"stg_{snapshot.ProfileId}", $@"C:\Test\Staging\{snapshot.ProfileId}", snapshot);
            OnAfterStage?.Invoke();
            return Task.FromResult(new StageResult(true, staged));
        }

        public Task<RestoreResult> ActivateStagedAsync(StagedRestore staged, ProfileStorageMap targetStorage, CancellationToken ct)
        {
            ActivationCalls++;
            if (FailActivationHalfway)
            {
                ActiveAccount = "CORRUPTED_PARTIAL_STATE";
                return Task.FromResult(new RestoreResult(false, SwitchFailureCategory.ActivationFailed, "Simulated mid-restore failure."));
            }
            ActiveAccount = staged.SourceSnapshot.ExpectedAccountId;
            return Task.FromResult(new RestoreResult(true));
        }

        public Task<RestoreResult> RestoreBackupAsync(string backupDirectory, BackupManifest backupManifest, ProfileStorageMap targetStorage, CancellationToken ct)
        {
            if (FailRollback)
            {
                return Task.FromResult(new RestoreResult(false, SwitchFailureCategory.RollbackFailed, "Simulated rollback failure."));
            }
            ActiveAccount = _backupAccountMap[backupManifest.BackupId];
            return Task.FromResult(new RestoreResult(true));
        }

        public Task CleanupStagingAsync(StagedRestore staged, CancellationToken ct)
        {
            StagingCleanedUp = true;
            return Task.CompletedTask;
        }

        public Task<AccountValidationResult> ValidateAsync(string expectedAccountId, int launchedProcessId, ProfileStorageMap storage, CancellationToken ct)
        {
            var observed = OverrideValidatedAccount ?? ActiveAccount;
            var ok = string.Equals(observed, expectedAccountId, StringComparison.OrdinalIgnoreCase);
            return Task.FromResult(new AccountValidationResult(ok, observed, ok ? null : "Mismatch"));
        }
    }
}
