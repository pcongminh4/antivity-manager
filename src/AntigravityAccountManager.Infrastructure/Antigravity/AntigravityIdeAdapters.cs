using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;

namespace AntigravityAccountManager.Infrastructure.Antigravity;

public sealed class ClientTargetContext
{
    public const string IdeClientName = "Antigravity IDE";
    public const string DesktopClientName = "Antigravity";

    public static IReadOnlyList<string> AvailableClients { get; } = [IdeClientName, DesktopClientName];

    public string SelectedClientName { get; set; } = IdeClientName;
}

public sealed class DefaultVersionCompatibilityPolicy : IVersionCompatibilityPolicy
{
    private readonly CompatibilityRegistry _registry = new();

    public VersionCompatibilityResult Evaluate(string clientName, string version) =>
        _registry.Evaluate(clientName, version);
}

public sealed class AntigravityIdeStorageDiscovery : IProfileStorageDiscovery
{
    public const string ClientName = ClientTargetContext.IdeClientName;
    public const string DefaultCredentialTarget = "gemini:antigravity";

    private readonly ClientTargetContext _targetContext;

    public AntigravityIdeStorageDiscovery(ClientTargetContext? targetContext = null)
    {
        _targetContext = targetContext ?? new ClientTargetContext();
    }

    public Task<ProfileStorageMap?> DiscoverAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var hubDir = Path.Combine(userProfile, ".gemini", "antigravity", "daemon");

        var isDesktop = string.Equals(_targetContext.SelectedClientName, ClientTargetContext.DesktopClientName, StringComparison.OrdinalIgnoreCase);

        string[] exeCandidates = isDesktop
            ? [
                Path.Combine(localAppData, "Programs", "Antigravity", "Antigravity.exe"),
                Path.Combine(programFiles, "Antigravity", "Antigravity.exe")
              ]
            : [
                Path.Combine(localAppData, "Programs", "Antigravity IDE", "Antigravity IDE.exe"),
                Path.Combine(programFiles, "Antigravity IDE", "Antigravity IDE.exe")
              ];

        var exePath = exeCandidates.FirstOrDefault(File.Exists);
        if (exePath is null)
        {
            return Task.FromResult<ProfileStorageMap?>(null);
        }

        var versionInfo = FileVersionInfo.GetVersionInfo(exePath);
        var rawVersion = (versionInfo.ProductVersion ?? versionInfo.FileVersion ?? string.Empty).Split('+')[0].Trim();
        var version = NormalizeVersion(rawVersion);

        var primaryStatePath = isDesktop
            ? Path.Combine(appData, "Antigravity", "app_storage.json")
            : Path.Combine(appData, "Antigravity IDE", "User", "globalStorage", "state.vscdb");

        var resolvedClientName = isDesktop ? ClientTargetContext.DesktopClientName : ClientTargetContext.IdeClientName;

        return Task.FromResult<ProfileStorageMap?>(new ProfileStorageMap(
            resolvedClientName,
            version,
            exePath,
            primaryStatePath,
            DefaultCredentialTarget,
            hubDir));
    }

    internal static string NormalizeVersion(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }
        var parts = raw.Split('.');
        if (parts.Length == 4 && parts[3] == "0")
        {
            return $"{parts[0]}.{parts[1]}.{parts[2]}";
        }
        return raw;
    }
}

public sealed class AntigravityProcessController : IAntigravityProcessController
{
    private readonly ClientTargetContext _targetContext;
    private readonly TimeSpan _gracefulTimeout;
    private readonly IRedactedLogger _logger;

    public AntigravityProcessController(IRedactedLogger logger, ClientTargetContext? targetContext = null, TimeSpan? gracefulTimeout = null)
    {
        _logger = logger;
        _targetContext = targetContext ?? new ClientTargetContext();
        _gracefulTimeout = gracefulTimeout ?? TimeSpan.FromSeconds(15);
    }

    private string CurrentProcessName =>
        string.Equals(_targetContext.SelectedClientName, ClientTargetContext.DesktopClientName, StringComparison.OrdinalIgnoreCase)
            ? "Antigravity"
            : "Antigravity IDE";

    public Task<bool> IsRunningAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var procs = Process.GetProcessesByName(CurrentProcessName);
        var running = procs.Length > 0;
        foreach (var p in procs)
        {
            p.Dispose();
        }
        return Task.FromResult(running);
    }

    public async Task<bool> StopAsync(CancellationToken cancellationToken)
    {
        var procName = CurrentProcessName;
        var procs = Process.GetProcessesByName(procName);
        try
        {
            if (procs.Length == 0)
            {
                return true;
            }

            _logger.Info($"Requesting graceful close for {procs.Length} '{procName}' process(es).");
            foreach (var proc in procs)
            {
                try
                {
                    proc.CloseMainWindow();
                }
                catch
                {
                    // Process may have exited already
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

            _logger.Warn($"'{procName}' did not exit gracefully within timeout; refusing force-kill to prevent state corruption.");
            return false;
        }
        finally
        {
            foreach (var p in procs)
            {
                p.Dispose();
            }
        }
    }

    public Task<int> StartAsync(string executablePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false
        };
        var proc = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executablePath}'.");
        return Task.FromResult(proc.Id);
    }
}

/// <summary>
/// Independent post-start validator querying local loopback Connect-RPC LanguageServerService
/// discovered via ~/.gemini/antigravity/daemon/hub_<port>.json. Never logs CSRF tokens.
/// </summary>
public sealed class LoopbackHubAccountValidator : IAccountStateValidator
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    private readonly TimeSpan _timeout;

    public LoopbackHubAccountValidator(TimeSpan? timeout = null)
    {
        _timeout = timeout ?? TimeSpan.FromSeconds(30);
    }

    public async Task<AccountValidationResult> ValidateAsync(
        string expectedAccountId,
        int launchedProcessId,
        ProfileStorageMap storage,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + _timeout;
        var expected = expectedAccountId.Trim();

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Directory.Exists(storage.HubDiscoveryDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(storage.HubDiscoveryDirectory, "hub_*.json")
                             .OrderByDescending(File.GetLastWriteTimeUtc))
                {
                    try
                    {
                        var text = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                        using var doc = JsonDocument.Parse(text);
                        if (!doc.RootElement.TryGetProperty("httpPort", out var portProp) ||
                            !doc.RootElement.TryGetProperty("csrfToken", out var csrfProp))
                        {
                            continue;
                        }

                        var port = portProp.GetInt32();
                        var csrf = csrfProp.GetString();
                        if (port <= 0 || port > 65535 || string.IsNullOrEmpty(csrf))
                        {
                            continue;
                        }

                        var authValid = await CheckHasValidAuthAsync(port, csrf, cancellationToken).ConfigureAwait(false);
                        if (!authValid)
                        {
                            continue;
                        }

                        var observedEmail = await ReadUserEmailAsync(port, csrf, cancellationToken).ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(observedEmail))
                        {
                            var matches = string.Equals(observedEmail.Trim(), expected, StringComparison.OrdinalIgnoreCase);
                            return new AccountValidationResult(
                                matches,
                                observedEmail.Trim(),
                                matches ? null : $"Observed active account '{observedEmail.Trim()}' does not match expected '{expected}'.");
                        }
                    }
                    catch
                    {
                        // Hub file may be stale or starting up; continue scanning
                    }
                }
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        return new AccountValidationResult(false, null, "Timed out waiting for Antigravity loopback hub to confirm active account.");
    }

    private static async Task<bool> CheckHasValidAuthAsync(int port, string csrf, CancellationToken ct)
    {
        using var doc = await PostHubRpcAsync(port, csrf, "GetAuthStatus", ct).ConfigureAwait(false);
        return doc is not null &&
               doc.RootElement.TryGetProperty("authResult", out var authResult) &&
               authResult.TryGetProperty("hasValidAuth", out var hasValid) &&
               hasValid.GetBoolean();
    }

    private static async Task<string?> ReadUserEmailAsync(int port, string csrf, CancellationToken ct)
    {
        using var doc = await PostHubRpcAsync(port, csrf, "GetUserStatus", ct).ConfigureAwait(false);
        if (doc is not null &&
            doc.RootElement.TryGetProperty("userStatus", out var userStatus) &&
            userStatus.TryGetProperty("email", out var emailProp))
        {
            return emailProp.GetString();
        }
        return null;
    }

    private static async Task<JsonDocument?> PostHubRpcAsync(int port, string csrf, string method, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/exa.language_server_pb.LanguageServerService/{method}");
        req.Headers.Add("x-codeium-csrf-token", csrf);
        req.Headers.Add("Connect-Protocol-Version", "1");
        req.Content = new StringContent("{}", Encoding.UTF8, new MediaTypeHeaderValue("application/json"));

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonDocument.Parse(body);
    }
}
