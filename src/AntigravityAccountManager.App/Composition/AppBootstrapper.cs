using System.IO;
using System.Windows;
using AntigravityAccountManager.App.ViewModels;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Antigravity;
using AntigravityAccountManager.Infrastructure.FileSystem;
using AntigravityAccountManager.Infrastructure.Persistence;
using AntigravityAccountManager.Infrastructure.Security;
using AntigravityAccountManager.Infrastructure.Windows;

namespace AntigravityAccountManager.App.Composition;

public static class AppBootstrapper
{
    public static MainWindowViewModel CreateMainViewModel()
    {
        var appRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AntigravityAccountManager");
        var backupRoot = Path.Combine(appRoot, "backups");
        var stagingRoot = Path.Combine(appRoot, "staging");
        var logsRoot = Path.Combine(appRoot, "logs");
        var dbPath = Path.Combine(appRoot, "metadata.db");

        WindowsDirectoryAcl.EnsureRestrictedDirectory(appRoot);
        WindowsDirectoryAcl.EnsureRestrictedDirectory(backupRoot);
        WindowsDirectoryAcl.EnsureRestrictedDirectory(stagingRoot);
        WindowsDirectoryAcl.EnsureRestrictedDirectory(logsRoot);

        var clientContext = new ClientTargetContext();
        var logger = new RedactedFileLogger(logsRoot);
        var metadata = new SqliteMetadataRepository(dbPath);
        var discovery = new AntigravityIdeStorageDiscovery(clientContext);
        var compatibility = new CompatibilityRegistry();
        var processController = new AntigravityProcessController(logger, clientContext);
        var credentialStore = new Win32CredentialStore();
        var protector = new DpapiSecretProtector();
        var backupRestore = new FileSystemBackupRestoreService(backupRoot, stagingRoot, credentialStore, protector, logger);
        var retention = new BackupRetentionService(logger);
        var validator = new LoopbackHubAccountValidator();

        var switchService = new AccountSwitchService(
            discovery,
            compatibility,
            metadata,
            processController,
            backupRestore,
            backupRestore,
            validator,
            logger);

        return new MainWindowViewModel(
            metadata,
            switchService,
            discovery,
            compatibility,
            backupRestore,
            backupRestore,
            retention,
            processController,
            logger,
            backupRoot,
            logsRoot,
            prompt => System.Windows.MessageBox.Show(prompt, "Confirm Action", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes,
            clientContext);
    }
}
