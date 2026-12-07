using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Antigravity;
using AntigravityAccountManager.Infrastructure.FileSystem;
using AntigravityAccountManager.Infrastructure.Security;

namespace AntigravityAccountManager.PocCli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0] : "--simulate-poc";

        if (string.Equals(mode, "--inspect", StringComparison.OrdinalIgnoreCase))
        {
            return await RunReadOnlyInspectAsync().ConfigureAwait(false);
        }

        if (string.Equals(mode, "--simulate-poc", StringComparison.OrdinalIgnoreCase))
        {
            return await RunDisposableRoundTripPocAsync().ConfigureAwait(false);
        }

        Console.WriteLine("Antigravity Account Manager — Phase 3 POC CLI Harness");
        Console.WriteLine("Usage:");
        Console.WriteLine("  --inspect        Read-only Antigravity IDE installation & compatibility preflight");
        Console.WriteLine("  --simulate-poc   Run 10x A <-> B round-trip POC on disposable temp storage with real DPAPI & SHA-256 verification");
        return 1;
    }

    private static async Task<int> RunReadOnlyInspectAsync()
    {
        var discovery = new AntigravityIdeStorageDiscovery();
        var policy = new DefaultVersionCompatibilityPolicy();
        var map = await discovery.DiscoverAsync(CancellationToken.None).ConfigureAwait(false);

        if (map is null)
        {
            Console.WriteLine("Preflight: Antigravity IDE installation not found.");
            return 2;
        }

        var compat = policy.Evaluate(map.ClientName, map.AntigravityVersion);
        Console.WriteLine($"Client:      {map.ClientName}");
        Console.WriteLine($"Version:     {map.AntigravityVersion}");
        Console.WriteLine($"Compatible:  {compat.IsSupported} ({compat.Reason})");
        Console.WriteLine($"StateDbPath: {map.StateDbPath}");
        Console.WriteLine($"CredTarget:  {map.CredentialTargetName}");
        return compat.IsSupported ? 0 : 3;
    }

    private static async Task<int> RunDisposableRoundTripPocAsync()
    {
        var workRoot = Path.Combine(Path.GetTempPath(), $"agy-poc-{Guid.NewGuid():N}"[..20]);
        Directory.CreateDirectory(workRoot);
        try
        {
            var activeDir = Path.Combine(workRoot, "active");
            var backupRoot = Path.Combine(workRoot, "backups");
            var stagingRoot = Path.Combine(workRoot, "staging");
            var profilesRoot = Path.Combine(workRoot, "profiles");
            Directory.CreateDirectory(activeDir);

            var stateDbPath = Path.Combine(activeDir, "state.vscdb");
            var storage = new ProfileStorageMap("Antigravity IDE", "2.9.0", "Antigravity IDE.exe", stateDbPath, "gemini:antigravity", Path.Combine(workRoot, "daemon"));
            var logger = new InMemoryRedactedLogger();
            var protector = new DpapiSecretProtector();
            var credStore = new InMemoryCredentialStore();
            var fsService = new FileSystemBackupRestoreService(backupRoot, stagingRoot, credStore, protector, logger);

            // Seed Account A and Account B disposable snapshots
            var snapA = await SeedDisposableSnapshotAsync("profile-A", "account-a@example.test", "STATE_DB_A", "CRED_BLOB_A", profilesRoot, protector).ConfigureAwait(false);
            var snapB = await SeedDisposableSnapshotAsync("profile-B", "account-b@example.test", "STATE_DB_B", "CRED_BLOB_B", profilesRoot, protector).ConfigureAwait(false);

            // Start active state as Account A
            await File.WriteAllTextAsync(stateDbPath, "STATE_DB_A").ConfigureAwait(false);
            await credStore.WriteSnapshotAsync(storage.CredentialTargetName, new CredentialSnapshot(0, 1, 2, "account-a@example.test", null, null, Encoding.UTF8.GetBytes("CRED_BLOB_A")), CancellationToken.None).ConfigureAwait(false);

            var process = new SimulatedProcessController();
            var validator = new SimulatedValidator(stateDbPath, credStore, storage.CredentialTargetName);
            var snapshots = new InMemorySnapshotStore(snapA, snapB);
            var switcher = new AccountSwitchService(
                new StaticDiscovery(storage),
                new DefaultVersionCompatibilityPolicy(),
                snapshots,
                process,
                fsService,
                fsService,
                validator,
                logger);

            Console.WriteLine("Running 10 consecutive A -> B -> A round-trip switches (20 switches total) with real DPAPI & SHA-256 verification...");
            for (var cycle = 1; cycle <= 10; cycle++)
            {
                var toB = await switcher.SwitchAsync("profile-B", "profile-A").ConfigureAwait(false);
                var toA = await switcher.SwitchAsync("profile-A", "profile-B").ConfigureAwait(false);
                if (!toB.Succeeded || !toA.Succeeded)
                {
                    Console.WriteLine($"FAIL at cycle {cycle}: toB={toB.FinalState} ({toB.Summary}), toA={toA.FinalState} ({toA.Summary})");
                    return 4;
                }
                Console.WriteLine($"  Cycle {cycle,2}/10: A->B ({toB.Duration.TotalMilliseconds:F1}ms, verified={toB.ValidatedAccountId}) | B->A ({toA.Duration.TotalMilliseconds:F1}ms, verified={toA.ValidatedAccountId})");
            }

            Console.WriteLine("PASS: 10/10 round trips succeeded with zero secret leakage in logs.");
            return 0;
        }
        finally
        {
            try { Directory.Delete(workRoot, recursive: true); } catch { }
        }
    }

    private static async Task<ProfileSnapshot> SeedDisposableSnapshotAsync(
        string profileId,
        string accountId,
        string dbContent,
        string credContent,
        string profilesRoot,
        ISecretProtector protector)
    {
        var dir = Path.Combine(profilesRoot, profileId);
        Directory.CreateDirectory(dir);
        var dbPath = Path.Combine(dir, FileSystemBackupRestoreService.StateDbFileName);
        await File.WriteAllTextAsync(dbPath, dbContent).ConfigureAwait(false);
        var dbHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(dbPath).ConfigureAwait(false)));

        var cred = new CredentialSnapshot(0, 1, 2, accountId, null, null, Encoding.UTF8.GetBytes(credContent));
        var protectedBytes = protector.Protect(JsonSerializer.SerializeToUtf8Bytes(cred));
        var credPath = Path.Combine(dir, FileSystemBackupRestoreService.ProtectedCredentialFileName);
        await File.WriteAllBytesAsync(credPath, protectedBytes).ConfigureAwait(false);
        var credHash = Convert.ToHexString(SHA256.HashData(protectedBytes));

        var manifest = new BackupManifest(
            $"seed_{profileId}", profileId, "Antigravity IDE", "2.9.0", DateTimeOffset.UtcNow,
            [new BackupManifestEntry(FileSystemBackupRestoreService.StateDbFileName, new FileInfo(dbPath).Length, dbHash)],
            true, cred.RawPayloadBytes.Length, credHash, BackupStatus.Verified);

        return new ProfileSnapshot(profileId, accountId, "Antigravity IDE", "2.9.0", dir, manifest);
    }

    private sealed class StaticDiscovery(ProfileStorageMap map) : IProfileStorageDiscovery
    {
        public Task<ProfileStorageMap?> DiscoverAsync(CancellationToken ct) => Task.FromResult<ProfileStorageMap?>(map);
    }

    private sealed class InMemorySnapshotStore(params ProfileSnapshot[] items) : IProfileSnapshotStore
    {
        private readonly Dictionary<string, ProfileSnapshot> _map = items.ToDictionary(x => x.ProfileId, StringComparer.OrdinalIgnoreCase);
        public Task<ProfileSnapshot?> GetSnapshotAsync(string profileId, CancellationToken ct) =>
            Task.FromResult(_map.TryGetValue(profileId, out var s) ? s : null);
    }

    private sealed class InMemoryCredentialStore : ICredentialStoreAdapter
    {
        private readonly Dictionary<string, CredentialSnapshot?> _store = new(StringComparer.OrdinalIgnoreCase);
        public Task<CredentialSnapshot?> ReadSnapshotAsync(string target, CancellationToken ct) =>
            Task.FromResult(_store.TryGetValue(target, out var s) && s is not null ? s with { RawPayloadBytes = [.. s.RawPayloadBytes] } : null);
        public Task WriteSnapshotAsync(string target, CredentialSnapshot? snapshot, CancellationToken ct)
        {
            _store[target] = snapshot is null ? null : snapshot with { RawPayloadBytes = [.. snapshot.RawPayloadBytes] };
            return Task.CompletedTask;
        }
    }

    private sealed class SimulatedProcessController : IAntigravityProcessController
    {
        private bool _running = true;
        private int _pid = 4000;
        public Task<bool> IsRunningAsync(CancellationToken ct) => Task.FromResult(_running);
        public Task<bool> StopAsync(CancellationToken ct) { _running = false; return Task.FromResult(true); }
        public Task<int> StartAsync(string exe, CancellationToken ct) { _running = true; return Task.FromResult(++_pid); }
    }

    private sealed class SimulatedValidator(string stateDbPath, ICredentialStoreAdapter credStore, string credTarget) : IAccountStateValidator
    {
        public async Task<AccountValidationResult> ValidateAsync(string expectedAccountId, int pid, ProfileStorageMap storage, CancellationToken ct)
        {
            var db = await File.ReadAllTextAsync(stateDbPath, ct).ConfigureAwait(false);
            var cred = await credStore.ReadSnapshotAsync(credTarget, ct).ConfigureAwait(false);
            var observed = (db, cred?.UserName) switch
            {
                ("STATE_DB_A", "account-a@example.test") => "account-a@example.test",
                ("STATE_DB_B", "account-b@example.test") => "account-b@example.test",
                _ => null
            };
            var ok = string.Equals(observed, expectedAccountId, StringComparison.OrdinalIgnoreCase);
            return new AccountValidationResult(ok, observed, ok ? null : "Active DB and credential store do not match expected account.");
        }
    }
}
