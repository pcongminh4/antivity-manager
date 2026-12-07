using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using AntigravityAccountManager.App.Localization;
using AntigravityAccountManager.Core.Accounts;
using AntigravityAccountManager.Core.Backups;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Antigravity;
using AntigravityAccountManager.Infrastructure.FileSystem;

namespace AntigravityAccountManager.App.ViewModels;

/// <summary>
/// Presentation ViewModel for the 5 MVP screens: Accounts, Switch, Backups, Settings, Activity.
/// Fully testable without launching WPF.
/// </summary>
public sealed class MainWindowViewModel : ObservableObject
{
    private readonly IMetadataRepository _metadata;
    private readonly IAccountSwitchService _switchService;
    private readonly IProfileStorageDiscovery _discovery;
    private readonly IVersionCompatibilityPolicy _compatibility;
    private readonly IProfileBackupService _backupService;
    private readonly IProfileRestoreService _restoreService;
    private readonly IBackupRetentionService _retentionService;
    private readonly IAntigravityProcessController _processController;
    private readonly IRedactedLogger _logger;
    private readonly ClientTargetContext _clientTargetContext;
    private readonly Func<string, bool> _confirmAction;

    private AccountRecord? _selectedAccount;
    private BackupRecord? _selectedBackup;
    private string _selectedClientName = ClientTargetContext.IdeClientName;
    private string _newAccountLabel = string.Empty;
    private string _newAccountEmail = string.Empty;
    private string _renameLabel = string.Empty;
    private string _selectedAccountNote = string.Empty;
    private string _statusMessage = "Ready.";
    private string _preflightSummary = "Click 'Run Preflight' to check Antigravity installation and compatibility.";
    private string _preflightBadgeText = "Not Checked";
    private bool _isClientCompatible;
    private string _switchOutcomeSummary = "No switch executed yet.";
    private string _detectedClient = "Not checked";
    private string _detectedVersion = "Not checked";
    private string _detectedExecutable = string.Empty;
    private string _backupRootDirectory;
    private string _diagnosticsDirectory;
    private int _retentionCount = 5;
    private bool _isBusy;
    private CancellationTokenSource? _activeSwitchCts;

    public MainWindowViewModel(
        IMetadataRepository metadata,
        IAccountSwitchService switchService,
        IProfileStorageDiscovery discovery,
        IVersionCompatibilityPolicy compatibility,
        IProfileBackupService backupService,
        IProfileRestoreService restoreService,
        IBackupRetentionService retentionService,
        IAntigravityProcessController processController,
        IRedactedLogger logger,
        string backupRootDirectory,
        string diagnosticsDirectory,
        Func<string, bool> confirmAction,
        ClientTargetContext? clientTargetContext = null)
    {
        _metadata = metadata;
        _switchService = switchService;
        _discovery = discovery;
        _compatibility = compatibility;
        _backupService = backupService;
        _restoreService = restoreService;
        _retentionService = retentionService;
        _processController = processController;
        _logger = logger;
        _clientTargetContext = clientTargetContext ?? new ClientTargetContext();
        _selectedClientName = _clientTargetContext.SelectedClientName;
        _backupRootDirectory = backupRootDirectory;
        _diagnosticsDirectory = diagnosticsDirectory;
        _confirmAction = confirmAction;

        RefreshAllCommand = new AsyncRelayCommand(RefreshAllAsync, () => !IsBusy);
        CaptureActiveAccountCommand = new AsyncRelayCommand(CaptureActiveAccountAsync, () => !IsBusy);
        RenameAccountCommand = new AsyncRelayCommand(RenameSelectedAccountAsync, () => !IsBusy && SelectedAccount is not null);
        RemoveAccountCommand = new AsyncRelayCommand(RemoveSelectedAccountAsync, () => !IsBusy && SelectedAccount is not null);
        RunPreflightCommand = new AsyncRelayCommand(RunPreflightAsync, () => !IsBusy);
        SwitchAccountCommand = new AsyncRelayCommand(SwitchToSelectedAccountAsync, () => !IsBusy && SelectedAccount is not null);
        SwitchToNextAccountCommand = new AsyncRelayCommand(SwitchToNextAccountAsync, () => !IsBusy && Accounts.Count > 1);
        MoveAccountUpCommand = new AsyncRelayCommand(MoveSelectedAccountUpAsync, () => !IsBusy && CanMoveSelectedUp());
        MoveAccountDownCommand = new AsyncRelayCommand(MoveSelectedAccountDownAsync, () => !IsBusy && CanMoveSelectedDown());
        SaveNoteCommand = new AsyncRelayCommand(SaveSelectedAccountNoteAsync, () => !IsBusy && SelectedAccount is not null);
        CancelSwitchCommand = new AsyncRelayCommand(CancelActiveSwitchAsync, () => IsBusy);
        VerifyBackupCommand = new AsyncRelayCommand(VerifySelectedBackupAsync, () => !IsBusy && SelectedBackup is not null);
        RestoreBackupCommand = new AsyncRelayCommand(RestoreSelectedBackupAsync, () => !IsBusy && SelectedBackup is not null);
        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync, () => !IsBusy);
        ApplyRetentionCommand = new AsyncRelayCommand(ApplyRetentionAsync, () => !IsBusy);
        OpenBackupFolderCommand = new AsyncRelayCommand(() => OpenFolderAsync(BackupRootDirectory));
        OpenLogsFolderCommand = new AsyncRelayCommand(() => OpenFolderAsync(DiagnosticsDirectory));
        ToggleLanguageCommand = new AsyncRelayCommand(ToggleLanguageAsync);
    }

    public AppStrings Strings { get; } = new();
    public AsyncRelayCommand ToggleLanguageCommand { get; }
    public event EventHandler? LanguageChanged;

    public IReadOnlyList<string> AvailableClients => ClientTargetContext.AvailableClients;

    public string SelectedClientName
    {
        get => _selectedClientName;
        set
        {
            if (SetProperty(ref _selectedClientName, value))
            {
                _clientTargetContext.SelectedClientName = value;
                _ = OnClientSelectionChangedAsync();
            }
        }
    }

    public string PreflightBadgeText { get => _preflightBadgeText; set => SetProperty(ref _preflightBadgeText, value); }
    public bool IsClientCompatible { get => _isClientCompatible; set => SetProperty(ref _isClientCompatible, value); }
    public AsyncRelayCommand OpenBackupFolderCommand { get; }
    public AsyncRelayCommand OpenLogsFolderCommand { get; }

    public ObservableCollection<AccountRecord> Accounts { get; } = [];
    public ObservableCollection<BackupRecord> Backups { get; } = [];
    public ObservableCollection<SwitchOperationRecord> Activity { get; } = [];
    public ObservableCollection<string> ManualRecoverySteps { get; } = [];

    public AccountRecord? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (SetProperty(ref _selectedAccount, value))
            {
                RenameLabel = value?.DisplayName ?? string.Empty;
                SelectedAccountNote = value?.Note ?? string.Empty;
                RaiseAllCommands();
            }
        }
    }

    public BackupRecord? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (SetProperty(ref _selectedBackup, value))
            {
                RaiseAllCommands();
            }
        }
    }

    public string NewAccountLabel { get => _newAccountLabel; set => SetProperty(ref _newAccountLabel, value); }
    public string NewAccountEmail { get => _newAccountEmail; set => SetProperty(ref _newAccountEmail, value); }
    public string RenameLabel { get => _renameLabel; set => SetProperty(ref _renameLabel, value); }
    public string SelectedAccountNote { get => _selectedAccountNote; set => SetProperty(ref _selectedAccountNote, value); }
    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }
    public string PreflightSummary { get => _preflightSummary; set => SetProperty(ref _preflightSummary, value); }
    public string SwitchOutcomeSummary { get => _switchOutcomeSummary; set => SetProperty(ref _switchOutcomeSummary, value); }
    public string DetectedClient { get => _detectedClient; set => SetProperty(ref _detectedClient, value); }
    public string DetectedVersion { get => _detectedVersion; set => SetProperty(ref _detectedVersion, value); }
    public string DetectedExecutable { get => _detectedExecutable; set => SetProperty(ref _detectedExecutable, value); }
    public string BackupRootDirectory { get => _backupRootDirectory; set => SetProperty(ref _backupRootDirectory, value); }
    public string DiagnosticsDirectory { get => _diagnosticsDirectory; set => SetProperty(ref _diagnosticsDirectory, value); }
    public int RetentionCount { get => _retentionCount; set => SetProperty(ref _retentionCount, Math.Max(1, value)); }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseAllCommands();
            }
        }
    }

    public AsyncRelayCommand RefreshAllCommand { get; }
    public AsyncRelayCommand CaptureActiveAccountCommand { get; }
    public AsyncRelayCommand RenameAccountCommand { get; }
    public AsyncRelayCommand RemoveAccountCommand { get; }
    public AsyncRelayCommand RunPreflightCommand { get; }
    public AsyncRelayCommand SwitchAccountCommand { get; }
    public AsyncRelayCommand SwitchToNextAccountCommand { get; }
    public AsyncRelayCommand MoveAccountUpCommand { get; }
    public AsyncRelayCommand MoveAccountDownCommand { get; }
    public AsyncRelayCommand SaveNoteCommand { get; }
    public AsyncRelayCommand CancelSwitchCommand { get; }
    public AsyncRelayCommand VerifyBackupCommand { get; }
    public AsyncRelayCommand RestoreBackupCommand { get; }
    public AsyncRelayCommand SaveSettingsCommand { get; }
    public AsyncRelayCommand ApplyRetentionCommand { get; }

    public async Task InitializeAsync()
    {
        await _metadata.InitializeAsync(CancellationToken.None);
        var savedRetention = await _metadata.GetSettingAsync("backup_retention_count", CancellationToken.None);
        if (int.TryParse(savedRetention, out var count) && count >= 1)
        {
            RetentionCount = count;
        }
        var savedClient = await _metadata.GetSettingAsync("selected_client_name", CancellationToken.None);
        if (!string.IsNullOrWhiteSpace(savedClient) && ClientTargetContext.AvailableClients.Contains(savedClient))
        {
            _selectedClientName = savedClient;
            _clientTargetContext.SelectedClientName = savedClient;
            OnPropertyChanged(nameof(SelectedClientName));
        }
        var savedLang = await _metadata.GetSettingAsync("ui_language", CancellationToken.None);
        if (!string.IsNullOrWhiteSpace(savedLang))
        {
            Strings.SetLanguage(savedLang);
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
        await RefreshAllAsync();
        await RunPreflightAsync();
    }

    public async Task ToggleLanguageAsync()
    {
        Strings.Toggle();
        await _metadata.SetSettingAsync("ui_language", Strings.LanguageCode, CancellationToken.None);
        LanguageChanged?.Invoke(this, EventArgs.Empty);
        StatusMessage = Strings.IsVietnamese ? "Đã chuyển sang Tiếng Việt." : "Switched language to English.";
    }

    private async Task OnClientSelectionChangedAsync()
    {
        try
        {
            await _metadata.SetSettingAsync("selected_client_name", _selectedClientName, CancellationToken.None);
            await RunPreflightAsync();
        }
        catch
        {
            // Ignore transient UI switch error
        }
    }

    private Task OpenFolderAsync(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not open folder: {ex.Message}";
        }
        return Task.CompletedTask;
    }

    public async Task RefreshAllAsync()
    {
        var accounts = await _metadata.ListAccountsAsync(CancellationToken.None);
        Accounts.Clear();
        foreach (var a in accounts)
        {
            Accounts.Add(a);
        }

        var backups = await _metadata.ListBackupsAsync(CancellationToken.None);
        Backups.Clear();
        foreach (var b in backups)
        {
            Backups.Add(b);
        }

        var ops = await _metadata.ListSwitchOperationsAsync(100, CancellationToken.None);
        Activity.Clear();
        foreach (var o in ops)
        {
            Activity.Add(o);
        }
        RaiseAllCommands();
    }

    public async Task RunPreflightAsync()
    {
        IsBusy = true;
        try
        {
            var checkedAt = DateTime.Now.ToString("HH:mm:ss");
            var storage = await _discovery.DiscoverAsync(CancellationToken.None);
            if (storage is null)
            {
                DetectedClient = SelectedClientName;
                DetectedVersion = "Not installed";
                DetectedExecutable = string.Empty;
                IsClientCompatible = false;
                PreflightBadgeText = "Not Found";
                PreflightSummary = $"[{checkedAt}] {SelectedClientName} installation was not found.";
                StatusMessage = $"Preflight checked at {checkedAt}: {SelectedClientName} not found.";
                return;
            }

            DetectedClient = storage.ClientName;
            DetectedVersion = storage.AntigravityVersion;
            DetectedExecutable = storage.ExecutablePath;

            var compat = _compatibility.Evaluate(storage.ClientName, storage.AntigravityVersion);
            var running = await _processController.IsRunningAsync(CancellationToken.None);
            IsClientCompatible = compat.IsSupported;
            PreflightBadgeText = compat.IsSupported
                ? (running ? $"v{storage.AntigravityVersion} • Running" : $"v{storage.AntigravityVersion} • Ready")
                : $"v{storage.AntigravityVersion} • Unsupported";
            PreflightSummary = $"[{checkedAt}] {storage.ClientName} {storage.AntigravityVersion} | Compatible: {(compat.IsSupported ? "Yes" : "No")} | Process: {(running ? "Running" : "Stopped")}";
            StatusMessage = $"Preflight checked at {checkedAt}.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task CaptureActiveAccountAsync()
    {
        if (string.IsNullOrWhiteSpace(NewAccountLabel) || string.IsNullOrWhiteSpace(NewAccountEmail))
        {
            StatusMessage = "Enter both a display label and the expected Google account email before capturing.";
            return;
        }

        IsBusy = true;
        try
        {
            var storage = await _discovery.DiscoverAsync(CancellationToken.None);
            if (storage is null)
            {
                StatusMessage = "Cannot capture profile: Antigravity IDE installation not found.";
                return;
            }

            var compat = _compatibility.Evaluate(storage.ClientName, storage.AntigravityVersion);
            if (!compat.IsSupported)
            {
                StatusMessage = $"Capture blocked: {compat.Reason}";
                return;
            }

            if (await _processController.IsRunningAsync(CancellationToken.None))
            {
                StatusMessage = "Please close Antigravity IDE gracefully before capturing a clean profile snapshot.";
                return;
            }

            var accountId = $"acc_{Guid.NewGuid():N}"[..16];
            var profileId = $"prof_{Guid.NewGuid():N}"[..16];

            var backup = await _backupService.CreateBackupAsync(storage, profileId, CancellationToken.None);
            if (!backup.Succeeded || backup.Manifest is null || string.IsNullOrEmpty(backup.BackupDirectory))
            {
                StatusMessage = $"Capture failed: {backup.ErrorMessage}";
                return;
            }

            var verify = await _backupService.VerifyBackupAsync(backup.BackupDirectory, backup.Manifest, CancellationToken.None);
            if (!verify.IsValid)
            {
                StatusMessage = $"Capture verification failed: {verify.ErrorMessage}";
                return;
            }

            var now = DateTimeOffset.UtcNow;
            var manifestHash = ComputeManifestHash(backup.Manifest);

            await _metadata.UpsertAccountAsync(new AccountRecord(
                accountId, NewAccountLabel.Trim(), NewAccountEmail.Trim(), true, now, now), CancellationToken.None);
            await _metadata.SetActiveAccountAsync(accountId, CancellationToken.None);
            await _metadata.UpsertProfileAsync(new ProfileRecord(
                profileId, accountId, storage.ClientName, storage.AntigravityVersion, backup.BackupDirectory, manifestHash, now), CancellationToken.None);
            await _metadata.RecordBackupAsync(new BackupRecord(
                backup.Manifest.BackupId, profileId, backup.BackupDirectory, manifestHash,
                storage.ClientName, storage.AntigravityVersion, now, BackupStatus.Verified, IsLastKnownGood: true), CancellationToken.None);

            NewAccountLabel = string.Empty;
            NewAccountEmail = string.Empty;
            await RefreshAllAsync();
            StatusMessage = $"Captured and verified profile snapshot '{backup.Manifest.BackupId}'.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RenameSelectedAccountAsync()
    {
        if (SelectedAccount is null || string.IsNullOrWhiteSpace(RenameLabel))
        {
            StatusMessage = "Select an account and enter a non-empty new label.";
            return;
        }

        await _metadata.RenameAccountAsync(SelectedAccount.Id, RenameLabel.Trim(), CancellationToken.None);
        await RefreshAllAsync();
        StatusMessage = $"Renamed account to '{RenameLabel.Trim()}'.";
    }

    public async Task SaveSelectedAccountNoteAsync()
    {
        if (SelectedAccount is null)
        {
            return;
        }

        var id = SelectedAccount.Id;
        await _metadata.UpdateAccountNoteAsync(id, SelectedAccountNote ?? string.Empty, CancellationToken.None);
        await RefreshAllAsync();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == id);
        StatusMessage = "Saved account note.";
    }

    private bool CanMoveSelectedUp()
    {
        if (SelectedAccount is null || Accounts.Count < 2) return false;
        return Accounts.IndexOf(SelectedAccount) > 0;
    }

    private bool CanMoveSelectedDown()
    {
        if (SelectedAccount is null || Accounts.Count < 2) return false;
        var idx = Accounts.IndexOf(SelectedAccount);
        return idx >= 0 && idx < Accounts.Count - 1;
    }

    public Task MoveSelectedAccountUpAsync() => MoveSelectedAccountByAsync(-1);
    public Task MoveSelectedAccountDownAsync() => MoveSelectedAccountByAsync(1);

    private async Task MoveSelectedAccountByAsync(int delta)
    {
        if (SelectedAccount is null)
        {
            return;
        }

        var id = SelectedAccount.Id;
        var ids = Accounts.Select(a => a.Id).ToList();
        var index = ids.IndexOf(id);
        var newIndex = index + delta;
        if (index < 0 || newIndex < 0 || newIndex >= ids.Count)
        {
            return;
        }

        (ids[index], ids[newIndex]) = (ids[newIndex], ids[index]);
        await _metadata.ReorderAccountsAsync(ids, CancellationToken.None);
        await RefreshAllAsync();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == id);
        StatusMessage = $"Updated account order (#{newIndex + 1}: '{SelectedAccount?.DisplayName}').";
    }

    public AccountRecord? FindNextAccount()
    {
        if (Accounts.Count < 2)
        {
            return null;
        }

        var activeIndex = -1;
        for (var i = 0; i < Accounts.Count; i++)
        {
            if (Accounts[i].IsActive)
            {
                activeIndex = i;
                break;
            }
        }

        return Accounts[(activeIndex + 1) % Accounts.Count];
    }

    public async Task SwitchToNextAccountAsync()
    {
        var next = FindNextAccount();
        if (next is null)
        {
            StatusMessage = "Add at least two accounts in the Accounts tab to use Switch to Next Account.";
            SwitchOutcomeSummary = StatusMessage;
            return;
        }

        SelectedAccount = next;
        await SwitchToSelectedAccountAsync();
    }

    public async Task RemoveSelectedAccountAsync()
    {
        if (SelectedAccount is null)
        {
            return;
        }

        if (!_confirmAction($"Remove saved profile '{SelectedAccount.DisplayName}' from metadata? Existing backup folders on disk will remain untouched."))
        {
            StatusMessage = "Profile removal cancelled.";
            return;
        }

        var name = SelectedAccount.DisplayName;
        await _metadata.DeleteAccountAsync(SelectedAccount.Id, CancellationToken.None);
        SelectedAccount = null;
        await RefreshAllAsync();
        StatusMessage = $"Removed profile '{name}' from metadata.";
    }

    public async Task SwitchToSelectedAccountAsync()
    {
        if (SelectedAccount is null)
        {
            StatusMessage = "Select a target account first.";
            return;
        }

        var target = SelectedAccount;
        var currentActive = Accounts.FirstOrDefault(a => a.IsActive);

        if (!_confirmAction($"Switch Antigravity IDE to '{target.DisplayName}' ({target.ExpectedAccountId})?\n\nAntigravity IDE will be closed gracefully and a verified backup will be created before switching."))
        {
            StatusMessage = "Switch cancelled by user.";
            return;
        }

        IsBusy = true;
        ManualRecoverySteps.Clear();
        _activeSwitchCts = new CancellationTokenSource();
        var started = DateTimeOffset.UtcNow;

        try
        {
            StatusMessage = $"Switching to '{target.DisplayName}'...";
            var result = await _switchService.SwitchAsync(
                target.Id,
                currentActive?.Id,
                _activeSwitchCts.Token,
                currentActive?.ExpectedAccountId);

            var ended = DateTimeOffset.UtcNow;
            await _metadata.RecordSwitchOperationAsync(new SwitchOperationRecord(
                $"sw_{Guid.NewGuid():N}"[..16],
                currentActive?.Id,
                target.Id,
                started,
                ended,
                result.FinalState,
                result.FailureCategory,
                result.Summary,
                result.PreSwitchBackupId), CancellationToken.None);

            if (!string.IsNullOrWhiteSpace(result.PreSwitchBackupId) && !string.IsNullOrWhiteSpace(result.PreSwitchBackupDirectory))
            {
                await _metadata.RecordBackupAsync(new BackupRecord(
                    result.PreSwitchBackupId,
                    currentActive?.Id,
                    result.PreSwitchBackupDirectory,
                    "pre-switch-verified",
                    DetectedClient,
                    DetectedVersion,
                    started,
                    BackupStatus.Verified,
                    IsLastKnownGood: result.Succeeded), CancellationToken.None);
            }

            if (result.Succeeded)
            {
                await _metadata.SetActiveAccountAsync(target.Id, CancellationToken.None);
            }

            foreach (var step in result.ManualRecoverySteps)
            {
                ManualRecoverySteps.Add(step);
            }

            SwitchOutcomeSummary = $"[{result.FinalState}] {result.Summary} (Duration: {result.Duration.TotalMilliseconds:F0}ms)";
            StatusMessage = SwitchOutcomeSummary;
            await RefreshAllAsync();
        }
        finally
        {
            _activeSwitchCts?.Dispose();
            _activeSwitchCts = null;
            IsBusy = false;
        }
    }

    public Task CancelActiveSwitchAsync()
    {
        _activeSwitchCts?.Cancel();
        StatusMessage = "Cancellation requested...";
        return Task.CompletedTask;
    }

    public async Task VerifySelectedBackupAsync()
    {
        if (SelectedBackup is null)
        {
            return;
        }

        var manifestPath = Path.Combine(SelectedBackup.BackupDirectory, FileSystemBackupRestoreService.ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            StatusMessage = "Backup manifest file is missing on disk.";
            return;
        }

        var json = await File.ReadAllTextAsync(manifestPath);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(json);
        if (manifest is null)
        {
            StatusMessage = "Backup manifest is malformed.";
            return;
        }

        var result = await _backupService.VerifyBackupAsync(SelectedBackup.BackupDirectory, manifest, CancellationToken.None);
        StatusMessage = result.IsValid
            ? $"Backup '{SelectedBackup.Id}' passed SHA-256 verification."
            : $"Backup '{SelectedBackup.Id}' FAILED verification: {result.ErrorMessage}";
    }

    public async Task RestoreSelectedBackupAsync()
    {
        if (SelectedBackup is null)
        {
            return;
        }

        if (!_confirmAction($"Restore backup '{SelectedBackup.Id}' ({SelectedBackup.CreatedUtc:u})?\n\nEnsure Antigravity IDE is closed first."))
        {
            StatusMessage = "Backup restore cancelled.";
            return;
        }

        IsBusy = true;
        try
        {
            var storage = await _discovery.DiscoverAsync(CancellationToken.None);
            if (storage is null)
            {
                StatusMessage = "Antigravity IDE installation not found.";
                return;
            }

            if (await _processController.IsRunningAsync(CancellationToken.None))
            {
                StatusMessage = "Close Antigravity IDE gracefully before restoring a backup.";
                return;
            }

            var manifestPath = Path.Combine(SelectedBackup.BackupDirectory, FileSystemBackupRestoreService.ManifestFileName);
            var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath));
            if (manifest is null)
            {
                StatusMessage = "Backup manifest is unreadable; restore aborted.";
                return;
            }

            var restore = await _restoreService.RestoreBackupAsync(SelectedBackup.BackupDirectory, manifest, storage, CancellationToken.None);
            StatusMessage = restore.Succeeded
                ? $"Backup '{SelectedBackup.Id}' restored cleanly. Relaunch Antigravity IDE to verify."
                : $"Restore failed ({restore.FailureCategory}): {restore.ErrorMessage}";
            _logger.Info(StatusMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SaveSettingsAsync()
    {
        await _metadata.SetSettingAsync("backup_retention_count", RetentionCount.ToString(), CancellationToken.None);
        StatusMessage = $"Settings saved (retention={RetentionCount} backups; last known-good always protected).";
    }

    public async Task ApplyRetentionAsync()
    {
        var lkg = Backups.FirstOrDefault(b => b.IsLastKnownGood)?.Id;
        var res = await _retentionService.ApplyRetentionAsync(BackupRootDirectory, new BackupRetentionPolicy(RetentionCount), lkg, CancellationToken.None);
        StatusMessage = $"Retention complete: kept {res.RetainedCount}, pruned {res.DeletedCount} (protected last known-good: {res.ProtectedLastKnownGoodBackupId ?? "none"}).";
    }

    private void RaiseAllCommands()
    {
        RefreshAllCommand.RaiseCanExecuteChanged();
        CaptureActiveAccountCommand.RaiseCanExecuteChanged();
        RenameAccountCommand.RaiseCanExecuteChanged();
        RemoveAccountCommand.RaiseCanExecuteChanged();
        RunPreflightCommand.RaiseCanExecuteChanged();
        SwitchAccountCommand.RaiseCanExecuteChanged();
        SwitchToNextAccountCommand.RaiseCanExecuteChanged();
        MoveAccountUpCommand.RaiseCanExecuteChanged();
        MoveAccountDownCommand.RaiseCanExecuteChanged();
        SaveNoteCommand.RaiseCanExecuteChanged();
        CancelSwitchCommand.RaiseCanExecuteChanged();
        VerifyBackupCommand.RaiseCanExecuteChanged();
        RestoreBackupCommand.RaiseCanExecuteChanged();
        SaveSettingsCommand.RaiseCanExecuteChanged();
        ApplyRetentionCommand.RaiseCanExecuteChanged();
    }

    private static string ComputeManifestHash(BackupManifest manifest)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
