using System.Text;
using AntigravityAccountManager.App.ViewModels;
using AntigravityAccountManager.Core.Accounts;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.FileSystem;
using AntigravityAccountManager.Infrastructure.Persistence;
using AntigravityAccountManager.Infrastructure.Security;
using Xunit;

namespace AntigravityAccountManager.Tests.Integration;

public sealed class SqliteAndViewModelTests : IDisposable
{
    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), $"agy-mvp-{Guid.NewGuid():N}"[..22]);

    public SqliteAndViewModelTests()
    {
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_rootDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task SqliteMetadataRepository_MigrationsIntegrityCascadeAndRedaction()
    {
        var dbPath = Path.Combine(_rootDir, "metadata.db");
        var repo = new SqliteMetadataRepository(dbPath);

        // Fresh creation + idempotent second call
        await repo.InitializeAsync(CancellationToken.None);
        await repo.InitializeAsync(CancellationToken.None);

        Assert.Equal(3, await repo.GetSchemaVersionAsync(CancellationToken.None));
        Assert.True(await repo.CheckIntegrityAsync(CancellationToken.None));

        var now = DateTimeOffset.UtcNow;
        await repo.UpsertAccountAsync(new AccountRecord("acc1", "Work", "work@example.test", true, now, now), CancellationToken.None);
        await repo.UpdateAccountNoteAsync("acc1", "Pro plan", CancellationToken.None);
        await repo.SetAccountCooldownAsync("acc1", now.AddHours(5), CancellationToken.None);
        var loadedAcc = (await repo.ListAccountsAsync(CancellationToken.None)).Single();
        Assert.Equal("Pro plan", loadedAcc.Note);
        Assert.True(loadedAcc.IsOnCooldown);
        Assert.Contains("Cooldown", loadedAcc.AvailabilityDisplay);
        await repo.UpsertProfileAsync(new ProfileRecord("prof1", "acc1", "Antigravity IDE", "2.9.0", @"C:\snap\1", "HASH1", now), CancellationToken.None);

        // Record switch operation with a secret in summary -> must be redacted in SQLite!
        await repo.RecordSwitchOperationAsync(new SwitchOperationRecord(
            "sw1", null, "prof1", now, now.AddSeconds(1), SwitchState.Completed, SwitchFailureCategory.None,
            "Switched with Bearer SECRET_TOKEN_SHOULD_NEVER_BE_IN_SQLITE", "bkp1"), CancellationToken.None);

        var ops = await repo.ListSwitchOperationsAsync(10, CancellationToken.None);
        Assert.Single(ops);
        Assert.DoesNotContain("SECRET_TOKEN_SHOULD_NEVER_BE_IN_SQLITE", ops[0].RedactedSummary);
        Assert.Contains("[REDACTED]", ops[0].RedactedSummary);

        // Settings round-trip
        await repo.SetSettingAsync("backup_retention_count", "7", CancellationToken.None);
        Assert.Equal("7", await repo.GetSettingAsync("backup_retention_count", CancellationToken.None));

        // Foreign key ON DELETE CASCADE: deleting account removes its profile
        await repo.DeleteAccountAsync("acc1", CancellationToken.None);
        Assert.Empty(await repo.ListAccountsAsync(CancellationToken.None));
        Assert.Empty(await repo.ListProfilesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task SqliteMetadataRepository_DetectsCorruptedDatabaseFile()
    {
        var corruptPath = Path.Combine(_rootDir, "corrupt.db");
        await File.WriteAllTextAsync(corruptPath, "THIS IS NOT A VALID SQLITE DATABASE FILE!!!");

        var repo = new SqliteMetadataRepository(corruptPath);
        Assert.False(await repo.CheckIntegrityAsync(CancellationToken.None));
    }

    [Fact]
    public async Task MainWindowViewModel_EndToEndUserJourneys_CaptureRenameSwitchRemoveAndSettings()
    {
        var activeDir = Path.Combine(_rootDir, "vm-active");
        var backupRoot = Path.Combine(_rootDir, "vm-backups");
        var stagingRoot = Path.Combine(_rootDir, "vm-staging");
        var logsRoot = Path.Combine(_rootDir, "vm-logs");
        Directory.CreateDirectory(activeDir);

        var dbFile = Path.Combine(activeDir, "state.vscdb");
        await File.WriteAllTextAsync(dbFile, "STATE_ACCOUNT_A");

        var storage = new ProfileStorageMap("Antigravity IDE", "2.9.0", "Antigravity IDE.exe", dbFile, "gemini:antigravity", Path.Combine(_rootDir, "daemon"));
        var repo = new SqliteMetadataRepository(Path.Combine(_rootDir, "vm-meta.db"));
        var logger = new InMemoryRedactedLogger();
        var credStore = new MemoryCredStore();
        await credStore.WriteSnapshotAsync(storage.CredentialTargetName,
            new CredentialSnapshot(0, 1, 2, "a@example.test", null, null, Encoding.UTF8.GetBytes("CRED_A")), CancellationToken.None);

        var fs = new FileSystemBackupRestoreService(backupRoot, stagingRoot, credStore, new DpapiSecretProtector(), logger);
        var process = new FakeProcess();
        var validator = new FakeDiskValidator(dbFile, credStore, storage.CredentialTargetName);
        var compat = new CompatibilityRegistry();
        var switcher = new AccountSwitchService(new StaticDiscovery(storage), compat, repo, process, fs, fs, validator, logger);

        var confirmResult = true;
        var vm = new MainWindowViewModel(
            repo, switcher, new StaticDiscovery(storage), compat, fs, fs,
            new BackupRetentionService(logger), process, logger,
            backupRoot, logsRoot, _ => confirmResult);

        await vm.InitializeAsync();
        Assert.Contains("2.9.0", vm.PreflightSummary);

        // 1. Capture Account A
        vm.NewAccountLabel = "Personal";
        vm.NewAccountEmail = "a@example.test";
        await vm.CaptureActiveAccountAsync();
        Assert.Single(vm.Accounts);
        Assert.Single(vm.Backups);

        // 2. Rename Account A
        vm.SelectedAccount = vm.Accounts[0];
        vm.RenameLabel = "Personal Primary";
        await vm.RenameSelectedAccountAsync();
        Assert.Equal("Personal Primary", vm.Accounts[0].DisplayName);

        // 3. Simulate Account B active on disk and capture Account B
        await File.WriteAllTextAsync(dbFile, "STATE_ACCOUNT_B");
        await credStore.WriteSnapshotAsync(storage.CredentialTargetName,
            new CredentialSnapshot(0, 1, 2, "b@example.test", null, null, Encoding.UTF8.GetBytes("CRED_B")), CancellationToken.None);
        vm.NewAccountLabel = "Work";
        vm.NewAccountEmail = "b@example.test";
        await vm.CaptureActiveAccountAsync();
        Assert.Equal(2, vm.Accounts.Count);

        // Reorder: move Work (#2) up to #1 -> Work becomes #1, Personal Primary becomes #2
        vm.SelectedAccount = vm.Accounts.First(a => a.ExpectedAccountId == "b@example.test");
        await vm.MoveSelectedAccountUpAsync();
        Assert.Equal("b@example.test", vm.Accounts[0].ExpectedAccountId);
        Assert.Equal(1, vm.Accounts[0].SortOrder);
        Assert.Equal(2, vm.Accounts[1].SortOrder);

        // 4. Switch from B (#1, active) -> A (#2, next) via 1-click SwitchToNextAccount
        await vm.SwitchToNextAccountAsync();
        Assert.Contains("[Completed]", vm.SwitchOutcomeSummary);
        Assert.Equal("STATE_ACCOUNT_A", await File.ReadAllTextAsync(dbFile));
        Assert.Single(vm.Activity);
        Assert.Equal(SwitchState.Completed, vm.Activity[0].FinalState);

        // Save note on B
        vm.SelectedAccount = vm.Accounts.First(a => a.ExpectedAccountId == "b@example.test");
        vm.SelectedAccountNote = "Backup free account";
        await vm.SaveSelectedAccountNoteAsync();
        Assert.Equal("Backup free account", vm.Accounts.First(a => a.ExpectedAccountId == "b@example.test").Note);

        // 5. Save settings & toggle EN/VI language persistence
        vm.RetentionCount = 3;
        await vm.SaveSettingsAsync();
        Assert.Equal("3", await repo.GetSettingAsync("backup_retention_count", CancellationToken.None));

        Assert.False(vm.Strings.IsVietnamese);
        await vm.ToggleLanguageAsync();
        Assert.True(vm.Strings.IsVietnamese);
        Assert.Equal("vi", await repo.GetSettingAsync("ui_language", CancellationToken.None));

        // 6. Cancel remove -> account stays; confirm remove -> account removed
        vm.SelectedAccount = vm.Accounts.First(a => a.ExpectedAccountId == "b@example.test");
        confirmResult = false;
        await vm.RemoveSelectedAccountAsync();
        Assert.Equal(2, vm.Accounts.Count);

        confirmResult = true;
        await vm.RemoveSelectedAccountAsync();
        Assert.Single(vm.Accounts);
    }

    private sealed class StaticDiscovery(ProfileStorageMap map) : IProfileStorageDiscovery
    {
        public Task<ProfileStorageMap?> DiscoverAsync(CancellationToken ct) => Task.FromResult<ProfileStorageMap?>(map);
    }

    private sealed class MemoryCredStore : ICredentialStoreAdapter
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

    private sealed class FakeProcess : IAntigravityProcessController
    {
        private bool _running;
        private int _pid = 7000;
        public Task<bool> IsRunningAsync(CancellationToken ct) => Task.FromResult(_running);
        public Task<bool> StopAsync(CancellationToken ct) { _running = false; return Task.FromResult(true); }
        public Task<int> StartAsync(string exe, CancellationToken ct) { _running = true; return Task.FromResult(++_pid); }
    }

    private sealed class FakeDiskValidator(string dbPath, ICredentialStoreAdapter credStore, string credTarget) : IAccountStateValidator
    {
        public async Task<AccountValidationResult> ValidateAsync(string expected, int pid, ProfileStorageMap s, CancellationToken ct)
        {
            var db = await File.ReadAllTextAsync(dbPath, ct);
            var cred = await credStore.ReadSnapshotAsync(credTarget, ct);
            var observed = (db, cred?.UserName) switch
            {
                ("STATE_ACCOUNT_A", "a@example.test") => "a@example.test",
                ("STATE_ACCOUNT_B", "b@example.test") => "b@example.test",
                _ => null
            };
            return new AccountValidationResult(string.Equals(observed, expected, StringComparison.OrdinalIgnoreCase), observed);
        }
    }
}
