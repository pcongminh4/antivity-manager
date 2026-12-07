using System.Diagnostics;
using System.Text.Json;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Antigravity;

namespace AntigravityAccountManager.Infrastructure.Linux;

public sealed class LinuxAntigravityStorageDiscovery : IProfileStorageDiscovery
{
    private readonly ClientTargetContext _targetContext;

    public LinuxAntigravityStorageDiscovery(ClientTargetContext? targetContext = null)
    {
        _targetContext = targetContext ?? new ClientTargetContext();
    }

    public Task<ProfileStorageMap?> DiscoverAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(xdgConfig))
        {
            xdgConfig = Path.Combine(home, ".config");
        }

        var isDesktop = string.Equals(_targetContext.SelectedClientName, ClientTargetContext.DesktopClientName, StringComparison.OrdinalIgnoreCase);

        string[] exeCandidates = isDesktop
            ? [
                "/usr/bin/antigravity",
                "/opt/Antigravity/antigravity",
                "/usr/share/antigravity/antigravity",
                Path.Combine(home, ".local", "bin", "antigravity")
              ]
            : [
                "/usr/bin/antigravity-ide",
                "/opt/Antigravity IDE/antigravity-ide",
                "/usr/share/antigravity-ide/antigravity-ide",
                Path.Combine(home, ".local", "bin", "antigravity-ide")
              ];

        var exePath = exeCandidates.FirstOrDefault(File.Exists);
        var primaryStatePath = isDesktop
            ? Path.Combine(xdgConfig, "Antigravity", "app_storage.json")
            : Path.Combine(xdgConfig, "Antigravity IDE", "User", "globalStorage", "state.vscdb");

        if (exePath is null && !File.Exists(primaryStatePath))
        {
            return Task.FromResult<ProfileStorageMap?>(null);
        }

        var version = DetectLinuxPackageVersion(exePath) ?? string.Empty;
        var hubDir = Path.Combine(home, ".gemini", "antigravity", "daemon");
        var resolvedClient = isDesktop ? ClientTargetContext.DesktopClientName : ClientTargetContext.IdeClientName;

        return Task.FromResult<ProfileStorageMap?>(new ProfileStorageMap(
            resolvedClient,
            version,
            exePath ?? (isDesktop ? "antigravity" : "antigravity-ide"),
            primaryStatePath,
            AntigravityIdeStorageDiscovery.DefaultCredentialTarget,
            hubDir));
    }

    public static string? DetectLinuxPackageVersion(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        var dir = Path.GetDirectoryName(executablePath);
        if (string.IsNullOrEmpty(dir))
        {
            return null;
        }

        string[] pkgCandidates =
        [
            Path.Combine(dir, "resources", "app", "package.json"),
            Path.Combine(dir, "..", "share", "antigravity", "resources", "app", "package.json"),
            Path.Combine(dir, "..", "share", "antigravity-ide", "resources", "app", "package.json")
        ];

        foreach (var pkg in pkgCandidates)
        {
            if (!File.Exists(pkg)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(pkg));
                if (doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                {
                    return AntigravityIdeStorageDiscovery.NormalizeVersion(v.GetString() ?? string.Empty);
                }
            }
            catch
            {
                // Ignore malformed package.json
            }
        }

        return null;
    }
}

public sealed class LinuxAntigravityProcessController : IAntigravityProcessController
{
    private readonly ClientTargetContext _targetContext;
    private readonly TimeSpan _gracefulTimeout;
    private readonly IRedactedLogger _logger;

    public LinuxAntigravityProcessController(IRedactedLogger logger, ClientTargetContext? targetContext = null, TimeSpan? gracefulTimeout = null)
    {
        _logger = logger;
        _targetContext = targetContext ?? new ClientTargetContext();
        _gracefulTimeout = gracefulTimeout ?? TimeSpan.FromSeconds(15);
    }

    private string TargetProcessName =>
        string.Equals(_targetContext.SelectedClientName, ClientTargetContext.DesktopClientName, StringComparison.OrdinalIgnoreCase)
            ? "antigravity"
            : "antigravity-ide";

    public Task<bool> IsRunningAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var procs = Process.GetProcessesByName(TargetProcessName);
        var running = procs.Length > 0;
        foreach (var p in procs) p.Dispose();
        return Task.FromResult(running);
    }

    public async Task<bool> StopAsync(CancellationToken cancellationToken)
    {
        var procs = Process.GetProcessesByName(TargetProcessName);
        try
        {
            if (procs.Length == 0)
            {
                return true;
            }

            _logger.Info($"Sending graceful SIGTERM to {procs.Length} '{TargetProcessName}' process(es).");
            foreach (var p in procs)
            {
                try
                {
                    using var kill = Process.Start(new ProcessStartInfo
                    {
                        FileName = "kill",
                        ArgumentList = { "-TERM", p.Id.ToString() },
                        UseShellExecute = false
                    });
                    if (kill is not null)
                    {
                        await kill.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Process may have exited
                }
            }

            var deadline = DateTimeOffset.UtcNow + _gracefulTimeout;
            while (DateTimeOffset.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!await IsRunningAsync(cancellationToken).ConfigureAwait(false))
                {
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                    return true;
                }
                await Task.Delay(300, cancellationToken).ConfigureAwait(false);
            }

            _logger.Warn($"'{TargetProcessName}' did not exit gracefully after SIGTERM; refusing SIGKILL to avoid WAL corruption.");
            return false;
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
    }

    public Task<int> StartAsync(string executablePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var proc = Process.Start(new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false
        }) ?? throw new InvalidOperationException($"Failed to start '{executablePath}'.");
        return Task.FromResult(proc.Id);
    }
}
