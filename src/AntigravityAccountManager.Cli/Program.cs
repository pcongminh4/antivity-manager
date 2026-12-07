using System.Security.Cryptography;
using System.Text.Json;
using AntigravityAccountManager.Core.Accounts;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Antigravity;
using AntigravityAccountManager.Infrastructure.FileSystem;
using AntigravityAccountManager.Infrastructure.Persistence;
using AntigravityAccountManager.Infrastructure.Platform;
using AntigravityAccountManager.Infrastructure.Security;

namespace AntigravityAccountManager.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        var command = args[0].Trim().ToLowerInvariant();
        var clientName = ReadFlag(args, "--client") ?? ClientTargetContext.IdeClientName;

        var appRoot = PlatformAdapterFactory.GetDefaultAppDataRoot();
        var backupRoot = Path.Combine(appRoot, "backups");
        var stagingRoot = Path.Combine(appRoot, "staging");
        var logsRoot = Path.Combine(appRoot, "logs");
        var dbPath = Path.Combine(appRoot, "metadata.db");

        WindowsDirectoryAcl.EnsureRestrictedDirectory(appRoot);
        WindowsDirectoryAcl.EnsureRestrictedDirectory(backupRoot);
        WindowsDirectoryAcl.EnsureRestrictedDirectory(stagingRoot);
        WindowsDirectoryAcl.EnsureRestrictedDirectory(logsRoot);

        var clientContext = new ClientTargetContext { SelectedClientName = clientName };
        var logger = new RedactedFileLogger(logsRoot);
        var metadata = new SqliteMetadataRepository(dbPath);
        await metadata.InitializeAsync(CancellationToken.None).ConfigureAwait(false);

        var discovery = PlatformAdapterFactory.CreateStorageDiscovery(clientContext);
        var compatibility = new CompatibilityRegistry();
        var processController = PlatformAdapterFactory.CreateProcessController(logger, clientContext);
        var credentialStore = PlatformAdapterFactory.CreateCredentialStore();
        var protector = PlatformAdapterFactory.CreateSecretProtector(appRoot);
        var backupRestore = new FileSystemBackupRestoreService(backupRoot, stagingRoot, credentialStore, protector, logger);
        var validator = new LoopbackHubAccountValidator();
        var switcher = new AccountSwitchService(discovery, compatibility, metadata, processController, backupRestore, backupRestore, validator, logger);

        return command switch
        {
            "preflight" => await RunPreflightAsync(discovery, compatibility, processController).ConfigureAwait(false),
            "list" => await RunListAsync(metadata).ConfigureAwait(false),
            "capture" => await RunCaptureAsync(args, discovery, compatibility, processController, backupRestore, metadata).ConfigureAwait(false),
            "switch" => await RunSwitchAsync(args, metadata, switcher).ConfigureAwait(false),
            "next" => await RunNextAsync(metadata, switcher).ConfigureAwait(false),
            "backups" => await RunBackupsAsync(metadata).ConfigureAwait(false),
            "activity" => await RunActivityAsync(metadata).ConfigureAwait(false),
            _ => UnknownCommand(command)
        };
    }

    private static async Task<int> RunPreflightAsync(
        IProfileStorageDiscovery discovery,
        IVersionCompatibilityPolicy compatibility,
        IAntigravityProcessController process)
    {
        var map = await discovery.DiscoverAsync(CancellationToken.None).ConfigureAwait(false);
        if (map is null)
        {
            Console.WriteLine("Preflight: Antigravity installation/storage not found.");
            return 2;
        }

        var compat = compatibility.Evaluate(map.ClientName, map.AntigravityVersion);
        var running = await process.IsRunningAsync(CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine($"OS:         {(OperatingSystem.IsLinux() ? "Linux" : OperatingSystem.IsWindows() ? "Windows" : "Other")}");
        Console.WriteLine($"Client:     {map.ClientName}");
        Console.WriteLine($"Version:    {map.AntigravityVersion}");
        Console.WriteLine($"Compatible: {(compat.IsSupported ? "Yes" : "No")} ({compat.Reason})");
        Console.WriteLine($"Running:    {(running ? "Yes" : "No")}");
        Console.WriteLine($"StateFile:  {map.StateDbPath}");
        return compat.IsSupported ? 0 : 3;
    }

    private static async Task<int> RunListAsync(IMetadataRepository metadata)
    {
        var accounts = await metadata.ListAccountsAsync(CancellationToken.None).ConfigureAwait(false);
        if (accounts.Count == 0)
        {
            Console.WriteLine("No saved accounts yet. Close Antigravity and run: agym capture --label <name> --email <email>");
            return 0;
        }

        Console.WriteLine("  #  Active  Label            Expected Account                 Note");
        Console.WriteLine("--------------------------------------------------------------------------");
        foreach (var a in accounts)
        {
            var mark = a.IsActive ? "  *   " : "      ";
            Console.WriteLine($" {a.SortOrder,2}  {mark}  {a.DisplayName,-15}  {a.ExpectedAccountId,-31}  {a.Note}");
        }
        return 0;
    }

    private static async Task<int> RunCaptureAsync(
        string[] args,
        IProfileStorageDiscovery discovery,
        IVersionCompatibilityPolicy compatibility,
        IAntigravityProcessController process,
        FileSystemBackupRestoreService backupRestore,
        IMetadataRepository metadata)
    {
        var label = ReadFlag(args, "--label");
        var email = ReadFlag(args, "--email");
        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(email))
        {
            Console.Error.WriteLine("Usage: agym capture --label <name> --email <google-email> [--client \"Antigravity IDE\"|\"Antigravity\"]");
            return 1;
        }

        var map = await discovery.DiscoverAsync(CancellationToken.None).ConfigureAwait(false);
        if (map is null)
        {
            Console.Error.WriteLine("Capture failed: Antigravity installation/storage not found.");
            return 2;
        }

        var compat = compatibility.Evaluate(map.ClientName, map.AntigravityVersion);
        if (!compat.IsSupported)
        {
            Console.Error.WriteLine($"Capture blocked: {compat.Reason}");
            return 3;
        }

        if (await process.IsRunningAsync(CancellationToken.None).ConfigureAwait(false))
        {
            Console.Error.WriteLine("Close Antigravity gracefully before capturing a profile snapshot.");
            return 4;
        }

        var accountId = $"acc_{Guid.NewGuid():N}"[..16];
        var profileId = $"prof_{Guid.NewGuid():N}"[..16];
        var backup = await backupRestore.CreateBackupAsync(map, profileId, CancellationToken.None).ConfigureAwait(false);
        if (!backup.Succeeded || backup.Manifest is null || string.IsNullOrEmpty(backup.BackupDirectory))
        {
            Console.Error.WriteLine($"Capture failed: {backup.ErrorMessage}");
            return 5;
        }

        var verify = await backupRestore.VerifyBackupAsync(backup.BackupDirectory, backup.Manifest, CancellationToken.None).ConfigureAwait(false);
        if (!verify.IsValid)
        {
            Console.Error.WriteLine($"Capture verification failed: {verify.ErrorMessage}");
            return 6;
        }

        var now = DateTimeOffset.UtcNow;
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(backup.Manifest)));
        await metadata.UpsertAccountAsync(new AccountRecord(accountId, label.Trim(), email.Trim(), true, now, now), CancellationToken.None).ConfigureAwait(false);
        await metadata.SetActiveAccountAsync(accountId, CancellationToken.None).ConfigureAwait(false);
        await metadata.UpsertProfileAsync(new ProfileRecord(profileId, accountId, map.ClientName, map.AntigravityVersion, backup.BackupDirectory, hash, now), CancellationToken.None).ConfigureAwait(false);
        await metadata.RecordBackupAsync(new BackupRecord(backup.Manifest.BackupId, profileId, backup.BackupDirectory, hash, map.ClientName, map.AntigravityVersion, now, BackupStatus.Verified, true), CancellationToken.None).ConfigureAwait(false);

        Console.WriteLine($"Captured '{label.Trim()}' ({email.Trim()}) -> backup {backup.Manifest.BackupId} (SHA-256 verified).");
        return 0;
    }

    private static async Task<int> RunSwitchAsync(string[] args, IMetadataRepository metadata, IAccountSwitchService switcher)
    {
        if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Usage: agym switch <label-or-id> [--client \"Antigravity IDE\"|\"Antigravity\"]");
            return 1;
        }

        var accounts = await metadata.ListAccountsAsync(CancellationToken.None).ConfigureAwait(false);
        var query = args[1].Trim();
        var target = accounts.FirstOrDefault(a =>
            string.Equals(a.DisplayName, query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a.Id, query, StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            Console.Error.WriteLine($"Account '{query}' not found. Run 'agym list' to view saved accounts.");
            return 2;
        }

        return await ExecuteSwitchAsync(target, accounts.FirstOrDefault(a => a.IsActive), metadata, switcher).ConfigureAwait(false);
    }

    private static async Task<int> RunNextAsync(IMetadataRepository metadata, IAccountSwitchService switcher)
    {
        var accounts = await metadata.ListAccountsAsync(CancellationToken.None).ConfigureAwait(false);
        if (accounts.Count < 2)
        {
            Console.Error.WriteLine("At least two saved accounts are required for 'agym next'.");
            return 2;
        }

        var activeIndex = -1;
        for (var i = 0; i < accounts.Count; i++)
        {
            if (accounts[i].IsActive) { activeIndex = i; break; }
        }

        var next = accounts[(activeIndex + 1) % accounts.Count];
        return await ExecuteSwitchAsync(next, activeIndex >= 0 ? accounts[activeIndex] : null, metadata, switcher).ConfigureAwait(false);
    }

    private static async Task<int> ExecuteSwitchAsync(
        AccountRecord target,
        AccountRecord? currentActive,
        IMetadataRepository metadata,
        IAccountSwitchService switcher)
    {
        Console.WriteLine($"Switching to #{target.SortOrder} '{target.DisplayName}' ({target.ExpectedAccountId})...");
        var started = DateTimeOffset.UtcNow;
        var result = await switcher.SwitchAsync(target.Id, currentActive?.Id, CancellationToken.None, currentActive?.ExpectedAccountId).ConfigureAwait(false);
        var ended = DateTimeOffset.UtcNow;

        await metadata.RecordSwitchOperationAsync(new SwitchOperationRecord(
            $"sw_{Guid.NewGuid():N}"[..16], currentActive?.Id, target.Id, started, ended,
            result.FinalState, result.FailureCategory, result.Summary, result.PreSwitchBackupId), CancellationToken.None).ConfigureAwait(false);

        if (result.Succeeded)
        {
            await metadata.SetActiveAccountAsync(target.Id, CancellationToken.None).ConfigureAwait(false);
        }

        Console.WriteLine($"[{result.FinalState}] {result.Summary} ({result.Duration.TotalMilliseconds:F0}ms)");
        if (result.ManualRecoverySteps.Count > 0)
        {
            Console.WriteLine("\nManual Recovery Steps:");
            foreach (var step in result.ManualRecoverySteps)
            {
                Console.WriteLine($"  {step}");
            }
        }
        return result.Succeeded ? 0 : 10;
    }

    private static async Task<int> RunBackupsAsync(IMetadataRepository metadata)
    {
        var backups = await metadata.ListBackupsAsync(CancellationToken.None).ConfigureAwait(false);
        foreach (var b in backups)
        {
            var lkg = b.IsLastKnownGood ? " [LKG]" : "";
            Console.WriteLine($"{b.Id}  {b.ClientName,-15}  {b.AntigravityVersion,-7}  {b.Status,-8}  {b.CreatedUtc:u}{lkg}");
        }
        return 0;
    }

    private static async Task<int> RunActivityAsync(IMetadataRepository metadata)
    {
        var ops = await metadata.ListSwitchOperationsAsync(25, CancellationToken.None).ConfigureAwait(false);
        foreach (var o in ops)
        {
            Console.WriteLine($"{o.StartedUtc:u}  {o.FinalState,-16}  {o.FailureCategory,-20}  {o.RedactedSummary}");
        }
        return 0;
    }

    private static int UnknownCommand(string cmd)
    {
        Console.Error.WriteLine($"Unknown command '{cmd}'. Run 'agym --help'.");
        return 1;
    }

    private static string? ReadFlag(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Antigravity Account Manager CLI (agym) — Cross-platform (Linux & Windows)");
        Console.WriteLine();
        Console.WriteLine("Commands:");
        Console.WriteLine("  agym preflight [--client \"Antigravity IDE\"|\"Antigravity\"]");
        Console.WriteLine("  agym list");
        Console.WriteLine("  agym capture --label <name> --email <email> [--client ...]");
        Console.WriteLine("  agym switch <label-or-id> [--client ...]");
        Console.WriteLine("  agym next [--client ...]");
        Console.WriteLine("  agym backups");
        Console.WriteLine("  agym activity");
    }
}
