using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Antigravity;
using AntigravityAccountManager.Infrastructure.Linux;
using AntigravityAccountManager.Infrastructure.Security;
using AntigravityAccountManager.Infrastructure.Windows;

namespace AntigravityAccountManager.Infrastructure.Platform;

public static class PlatformAdapterFactory
{
    public static string GetDefaultAppDataRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AntigravityAccountManager");
        }

        var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(xdgData))
        {
            xdgData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "share");
        }

        return Path.Combine(xdgData, "AntigravityAccountManager");
    }

    public static IProfileStorageDiscovery CreateStorageDiscovery(ClientTargetContext context) =>
        OperatingSystem.IsLinux()
            ? new LinuxAntigravityStorageDiscovery(context)
            : new AntigravityIdeStorageDiscovery(context);

    public static IAntigravityProcessController CreateProcessController(IRedactedLogger logger, ClientTargetContext context) =>
        OperatingSystem.IsLinux()
            ? new LinuxAntigravityProcessController(logger, context)
            : new AntigravityProcessController(logger, context);

    public static ICredentialStoreAdapter CreateCredentialStore() =>
        OperatingSystem.IsLinux()
            ? new LinuxSecretToolCredentialStore()
            : new Win32CredentialStore();

    public static ISecretProtector CreateSecretProtector(string appDataRoot) =>
        OperatingSystem.IsWindows()
            ? new DpapiSecretProtector()
            : new LinuxAesGcmSecretProtector(appDataRoot);
}
