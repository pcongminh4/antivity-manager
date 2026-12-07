using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Antigravity;
using AntigravityAccountManager.Infrastructure.FileSystem;
using AntigravityAccountManager.Infrastructure.Security;
using Xunit;

namespace AntigravityAccountManager.Tests.Integration;

public sealed class BackupRestoreAndSecurityTests : IDisposable
{
    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), $"agy-test-{Guid.NewGuid():N}"[..22]);

    public BackupRestoreAndSecurityTests()
    {
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_rootDir, recursive: true); } catch { }
    }

    [Fact]
    public void DpapiSecretProtector_RoundTrip_EncryptsAndRestoresExactBytes()
    {
        var protector = new DpapiSecretProtector();
        var secret = Encoding.UTF8.GetBytes("synthetic-test-blob-never-real-secret-12345");

        var protectedBytes = protector.Protect(secret);
        Assert.NotEqual(secret, protectedBytes);

        var restored = protector.Unprotect(protectedBytes);
        Assert.Equal(secret, restored);
    }

    [Fact]
    public void SecretRedactor_ScrubsTokensJwtsAndBearerHeaders()
    {
        var logger = new InMemoryRedactedLogger();
        logger.Info("Authorization: Bearer super_secret_token_value_123456");
        logger.Warn("jwt=eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U");
        logger.Error("refresh_token=1//0gFAKE_REFRESH_TOKEN_VALUE_XYZ and access_token=ya29.a0FAKE_ACCESS_TOKEN_VALUE");

        var combined = string.Join("\n", logger.Entries);
        Assert.DoesNotContain("super_secret_token_value_123456", combined);
        Assert.DoesNotContain("dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U", combined);
        Assert.DoesNotContain("FAKE_REFRESH_TOKEN_VALUE_XYZ", combined);
        Assert.DoesNotContain("FAKE_ACCESS_TOKEN_VALUE", combined);
        Assert.Contains("[REDACTED]", combined);
    }

    [Fact]
    public async Task FileSystemBackupRestore_DetectsTamperedFileAndRefusesWalLock()
    {
        var activeDir = Path.Combine(_rootDir, "active");
        var backupRoot = Path.Combine(_rootDir, "backups");
        var stagingRoot = Path.Combine(_rootDir, "staging");
        Directory.CreateDirectory(activeDir);

        var dbPath = Path.Combine(activeDir, "state.vscdb");
        await File.WriteAllTextAsync(dbPath, "ACTIVE_STATE_A");

        var credStore = new InMemoryCredStore();
        await credStore.WriteSnapshotAsync("gemini:antigravity",
            new CredentialSnapshot(0, 1, 2, "a@test", null, null, Encoding.UTF8.GetBytes("SYNTHETIC_CRED_A")),
            CancellationToken.None);

        var storage = new ProfileStorageMap("Antigravity IDE", "2.9.0", "Antigravity IDE.exe", dbPath, "gemini:antigravity", Path.Combine(_rootDir, "daemon"));
        var svc = new FileSystemBackupRestoreService(backupRoot, stagingRoot, credStore, new DpapiSecretProtector(), new InMemoryRedactedLogger());

        // 1. Refuse backup while -wal file exists (prevents SQLite WAL corruption)
        var walPath = $"{dbPath}-wal";
        await File.WriteAllTextAsync(walPath, "active-wal");
        var blocked = await svc.CreateBackupAsync(storage, "profile-A", CancellationToken.None);
        Assert.False(blocked.Succeeded);
        File.Delete(walPath);

        // 2. Backup succeeds when WAL is absent & manifest verifies cleanly
        var created = await svc.CreateBackupAsync(storage, "profile-A", CancellationToken.None);
        Assert.True(created.Succeeded);
        Assert.NotNull(created.Manifest);
        Assert.NotNull(created.BackupDirectory);

        var verifyOk = await svc.VerifyBackupAsync(created.BackupDirectory!, created.Manifest!, CancellationToken.None);
        Assert.True(verifyOk.IsValid);

        // Ensure manifest contains zero secret strings
        var manifestJson = await File.ReadAllTextAsync(Path.Combine(created.BackupDirectory!, FileSystemBackupRestoreService.ManifestFileName));
        Assert.DoesNotContain("SYNTHETIC_CRED_A", manifestJson);

        // 3. Tampering with backed-up state.vscdb is detected by SHA-256 verification
        await File.WriteAllTextAsync(Path.Combine(created.BackupDirectory!, FileSystemBackupRestoreService.StateDbFileName), "TAMPERED_BYTES");
        var verifyTampered = await svc.VerifyBackupAsync(created.BackupDirectory!, created.Manifest!, CancellationToken.None);
        Assert.False(verifyTampered.IsValid);
    }

    [Fact]
    public async Task FileSystemEndToEnd_10RoundTrips_WithRealDpapiAndRollbackOnWrongAccount()
    {
        var activeDir = Path.Combine(_rootDir, "e2e-active");
        var backupRoot = Path.Combine(_rootDir, "e2e-backups");
        var stagingRoot = Path.Combine(_rootDir, "e2e-staging");
        var profilesRoot = Path.Combine(_rootDir, "e2e-profiles");
        Directory.CreateDirectory(activeDir);

        var dbPath = Path.Combine(activeDir, "state.vscdb");
        var storage = new ProfileStorageMap("Antigravity IDE", "2.9.0", "Antigravity IDE.exe", dbPath, "gemini:antigravity", Path.Combine(_rootDir, "daemon"));
        var protector = new DpapiSecretProtector();
        var credStore = new InMemoryCredStore();
        var logger = new InMemoryRedactedLogger();
        var fs = new FileSystemBackupRestoreService(backupRoot, stagingRoot, credStore, protector, logger);

        var snapA = await CreateSeedSnapshotAsync("profile-A", "a@example.test", "DB_A_CONTENT", "CRED_A_SECRET", profilesRoot, protector);
        var snapB = await CreateSeedSnapshotAsync("profile-B", "b@example.test", "DB_B_CONTENT", "CRED_B_SECRET", profilesRoot, protector);

        await File.WriteAllTextAsync(dbPath, "DB_A_CONTENT");
        await credStore.WriteSnapshotAsync(storage.CredentialTargetName, new CredentialSnapshot(0, 1, 2, "a@example.test", null, null, Encoding.UTF8.GetBytes("CRED_A_SECRET")), CancellationToken.None);

        var validator = new DiskValidator(dbPath, credStore, storage.CredentialTargetName);
        var switcher = new AccountSwitchService(
            new StaticDiscovery(storage),
            new DefaultVersionCompatibilityPolicy(),
            new StaticSnapshotStore(snapA, snapB),
            new FakeProcess(),
            fs,
            fs,
            validator,
            logger);

        // 10 consecutive round trips on real temp disk + real Windows DPAPI
        for (var i = 1; i <= 10; i++)
        {
            var rB = await switcher.SwitchAsync("profile-B", "profile-A");
            Assert.True(rB.Succeeded, $"Cycle {i} A->B failed: {rB.Summary}");
            Assert.Equal("DB_B_CONTENT", await File.ReadAllTextAsync(dbPath));

            var rA = await switcher.SwitchAsync("profile-A", "profile-B");
            Assert.True(rA.Succeeded, $"Cycle {i} B->A failed: {rA.Summary}");
            Assert.Equal("DB_A_CONTENT", await File.ReadAllTextAsync(dbPath));
        }

        // Inject wrong-account validation failure -> must roll back on-disk state.vscdb & credential store to A
        validator.ForceWrongAccount = true;
        var failed = await switcher.SwitchAsync("profile-B", "profile-A");
        Assert.False(failed.Succeeded);
        Assert.Equal(SwitchState.RolledBack, failed.FinalState);
        Assert.Equal("DB_A_CONTENT", await File.ReadAllTextAsync(dbPath));
        var restoredCred = await credStore.ReadSnapshotAsync(storage.CredentialTargetName, CancellationToken.None);
        Assert.Equal("CRED_A_SECRET", Encoding.UTF8.GetString(restoredCred!.RawPayloadBytes));

        // Verify zero secrets in logs
        var allLogs = string.Join("\n", logger.Entries);
        Assert.DoesNotContain("CRED_A_SECRET", allLogs);
        Assert.DoesNotContain("CRED_B_SECRET", allLogs);
    }

    private static async Task<ProfileSnapshot> CreateSeedSnapshotAsync(
        string profileId, string accountId, string dbText, string credText, string root, ISecretProtector protector)
    {
        var dir = Path.Combine(root, profileId);
        Directory.CreateDirectory(dir);
        var dbFile = Path.Combine(dir, FileSystemBackupRestoreService.StateDbFileName);
        await File.WriteAllTextAsync(dbFile, dbText);
        var dbHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(dbFile)));

        var cred = new CredentialSnapshot(0, 1, 2, accountId, null, null, Encoding.UTF8.GetBytes(credText));
        var protectedBytes = protector.Protect(JsonSerializer.SerializeToUtf8Bytes(cred));
        await File.WriteAllBytesAsync(Path.Combine(dir, FileSystemBackupRestoreService.ProtectedCredentialFileName), protectedBytes);
        var credHash = Convert.ToHexString(SHA256.HashData(protectedBytes));

        var manifest = new BackupManifest($"seed_{profileId}", profileId, "Antigravity IDE", "2.9.0", DateTimeOffset.UtcNow,
            [new BackupManifestEntry(FileSystemBackupRestoreService.StateDbFileName, new FileInfo(dbFile).Length, dbHash)],
            true, cred.RawPayloadBytes.Length, credHash, BackupStatus.Verified);
        return new ProfileSnapshot(profileId, accountId, "Antigravity IDE", "2.9.0", dir, manifest);
    }

    private sealed class InMemoryCredStore : ICredentialStoreAdapter
    {
        private readonly Dictionary<string, CredentialSnapshot?> _map = new(StringComparer.OrdinalIgnoreCase);
        public Task<CredentialSnapshot?> ReadSnapshotAsync(string target, CancellationToken ct) =>
            Task.FromResult(_map.TryGetValue(target, out var v) && v is not null ? v with { RawPayloadBytes = [.. v.RawPayloadBytes] } : null);
        public Task WriteSnapshotAsync(string target, CredentialSnapshot? snapshot, CancellationToken ct)
        {
            _map[target] = snapshot is null ? null : snapshot with { RawPayloadBytes = [.. snapshot.RawPayloadBytes] };
            return Task.CompletedTask;
        }
    }

    private sealed class StaticDiscovery(ProfileStorageMap map) : IProfileStorageDiscovery
    {
        public Task<ProfileStorageMap?> DiscoverAsync(CancellationToken ct) => Task.FromResult<ProfileStorageMap?>(map);
    }

    private sealed class StaticSnapshotStore(params ProfileSnapshot[] items) : IProfileSnapshotStore
    {
        private readonly Dictionary<string, ProfileSnapshot> _map = items.ToDictionary(x => x.ProfileId, StringComparer.OrdinalIgnoreCase);
        public Task<ProfileSnapshot?> GetSnapshotAsync(string id, CancellationToken ct) => Task.FromResult(_map.TryGetValue(id, out var s) ? s : null);
    }

    private sealed class FakeProcess : IAntigravityProcessController
    {
        private bool _running = true;
        private int _pid = 5000;
        public Task<bool> IsRunningAsync(CancellationToken ct) => Task.FromResult(_running);
        public Task<bool> StopAsync(CancellationToken ct) { _running = false; return Task.FromResult(true); }
        public Task<int> StartAsync(string exe, CancellationToken ct) { _running = true; return Task.FromResult(++_pid); }
    }

    private sealed class DiskValidator(string dbPath, ICredentialStoreAdapter credStore, string credTarget) : IAccountStateValidator
    {
        public bool ForceWrongAccount { get; set; }
        public async Task<AccountValidationResult> ValidateAsync(string expected, int pid, ProfileStorageMap storage, CancellationToken ct)
        {
            if (ForceWrongAccount)
            {
                return new AccountValidationResult(false, "wrong@example.test", "Forced mismatch");
            }
            var db = await File.ReadAllTextAsync(dbPath, ct);
            var cred = await credStore.ReadSnapshotAsync(credTarget, ct);
            var observed = (db, cred?.UserName) switch
            {
                ("DB_A_CONTENT", "a@example.test") => "a@example.test",
                ("DB_B_CONTENT", "b@example.test") => "b@example.test",
                _ => null
            };
            return new AccountValidationResult(string.Equals(observed, expected, StringComparison.OrdinalIgnoreCase), observed);
        }
    }
}
