using System.Diagnostics;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;

namespace AntigravityAccountManager.Core.Switching;

/// <summary>
/// Deterministic transactional account-switching state machine.
/// Never reports Completed until post-start account validation independently confirms the expected account.
/// </summary>
public sealed class AccountSwitchService : IAccountSwitchService
{
    private readonly IProfileStorageDiscovery _storageDiscovery;
    private readonly IVersionCompatibilityPolicy _compatibilityPolicy;
    private readonly IProfileSnapshotStore _snapshotStore;
    private readonly IAntigravityProcessController _processController;
    private readonly IProfileBackupService _backupService;
    private readonly IProfileRestoreService _restoreService;
    private readonly IAccountStateValidator _validator;
    private readonly IRedactedLogger _logger;
    private readonly SemaphoreSlim _switchLock = new(1, 1);

    public AccountSwitchService(
        IProfileStorageDiscovery storageDiscovery,
        IVersionCompatibilityPolicy compatibilityPolicy,
        IProfileSnapshotStore snapshotStore,
        IAntigravityProcessController processController,
        IProfileBackupService backupService,
        IProfileRestoreService restoreService,
        IAccountStateValidator validator,
        IRedactedLogger logger)
    {
        _storageDiscovery = storageDiscovery;
        _compatibilityPolicy = compatibilityPolicy;
        _snapshotStore = snapshotStore;
        _processController = processController;
        _backupService = backupService;
        _restoreService = restoreService;
        _validator = validator;
        _logger = logger;
    }

    public async Task<SwitchResult> SwitchAsync(
        string targetProfileId,
        string? currentProfileId = null,
        CancellationToken cancellationToken = default,
        string? expectedPreviousAccountId = null)
    {
        var stopwatch = Stopwatch.StartNew();
        var trace = new List<SwitchState> { SwitchState.Idle };

        if (!_switchLock.Wait(0))
        {
            return Abort(
                SwitchFailureCategory.SwitchAlreadyInProgress,
                "Another account switch is already in progress. Wait for it to finish before starting a new switch.",
                null,
                null,
                trace,
                stopwatch);
        }

        StagedRestore? staged = null;

        void Transition(SwitchState state)
        {
            trace.Add(state);
            _logger.Info($"Switch state -> {state} (target={targetProfileId})");
        }

        try
        {
            // 1. Preflight
            Transition(SwitchState.Preflight);
            cancellationToken.ThrowIfCancellationRequested();

            var storage = await _storageDiscovery.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            if (storage is null)
            {
                return Abort(SwitchFailureCategory.StorageNotFound, "Antigravity installation or storage paths were not found.", null, null, trace, stopwatch);
            }

            var compatibility = _compatibilityPolicy.Evaluate(storage.ClientName, storage.AntigravityVersion);
            if (!compatibility.IsSupported)
            {
                return Abort(SwitchFailureCategory.UnsupportedVersion, compatibility.Reason, null, null, trace, stopwatch);
            }

            var targetSnapshot = await _snapshotStore.GetSnapshotAsync(targetProfileId, cancellationToken).ConfigureAwait(false);
            if (targetSnapshot is null)
            {
                return Abort(SwitchFailureCategory.TargetSnapshotMissing, $"Target profile snapshot '{targetProfileId}' was not found.", null, null, trace, stopwatch);
            }

            var snapshotCompat = _compatibilityPolicy.Evaluate(targetSnapshot.ClientName, targetSnapshot.AntigravityVersion);
            var sameClient = string.Equals(targetSnapshot.ClientName, storage.ClientName, StringComparison.OrdinalIgnoreCase);
            var sameMajor = CompatibilityRegistry.TryParseSemVer(targetSnapshot.AntigravityVersion, out var snapVer) &&
                            CompatibilityRegistry.TryParseSemVer(storage.AntigravityVersion, out var instVer) &&
                            snapVer.Major == instVer.Major;

            if (!snapshotCompat.IsSupported || !sameClient || !sameMajor)
            {
                return Abort(
                    SwitchFailureCategory.TargetSnapshotIncompatible,
                    $"Target snapshot version ({targetSnapshot.ClientName} {targetSnapshot.AntigravityVersion}) is incompatible with installed {storage.ClientName} {storage.AntigravityVersion}.",
                    null,
                    null,
                    trace,
                    stopwatch);
            }

            // 2. StopApplication
            Transition(SwitchState.StopApplication);
            cancellationToken.ThrowIfCancellationRequested();

            var wasRunning = await _processController.IsRunningAsync(cancellationToken).ConfigureAwait(false);
            if (wasRunning)
            {
                var stopped = await _processController.StopAsync(cancellationToken).ConfigureAwait(false);
                var stillRunning = await _processController.IsRunningAsync(cancellationToken).ConfigureAwait(false);
                if (!stopped || stillRunning)
                {
                    return Abort(
                        SwitchFailureCategory.ProcessRefusedToStop,
                        "Antigravity did not exit gracefully. Switch aborted without touching local state.",
                        null,
                        null,
                        trace,
                        stopwatch);
                }
            }

            // 3. BackupCurrentState
            Transition(SwitchState.BackupCurrentState);
            cancellationToken.ThrowIfCancellationRequested();

            var backup = await _backupService.CreateBackupAsync(
                storage,
                currentProfileId ?? "active-pre-switch",
                cancellationToken).ConfigureAwait(false);

            if (!backup.Succeeded || backup.Manifest is null || string.IsNullOrEmpty(backup.BackupDirectory))
            {
                var cat = backup.FailureCategory == SwitchFailureCategory.None
                    ? SwitchFailureCategory.BackupFailed
                    : backup.FailureCategory;
                return Abort(cat, backup.ErrorMessage ?? "Failed to create pre-switch backup.", null, null, trace, stopwatch);
            }

            var verify = await _backupService.VerifyBackupAsync(
                backup.BackupDirectory,
                backup.Manifest,
                cancellationToken).ConfigureAwait(false);

            if (!verify.IsValid)
            {
                return Abort(
                    SwitchFailureCategory.BackupVerificationFailed,
                    verify.ErrorMessage ?? "Pre-switch backup manifest verification failed.",
                    backup.Manifest.BackupId,
                    backup.BackupDirectory,
                    trace,
                    stopwatch);
            }

            // 4. StageTargetState
            Transition(SwitchState.StageTargetState);
            cancellationToken.ThrowIfCancellationRequested();

            var stageResult = await _restoreService.StageAsync(targetSnapshot, cancellationToken).ConfigureAwait(false);
            if (!stageResult.Succeeded || stageResult.Staged is null)
            {
                var cat = stageResult.FailureCategory == SwitchFailureCategory.None
                    ? SwitchFailureCategory.StageFailed
                    : stageResult.FailureCategory;
                return Abort(
                    cat,
                    stageResult.ErrorMessage ?? "Failed to stage target profile snapshot.",
                    backup.Manifest.BackupId,
                    backup.BackupDirectory,
                    trace,
                    stopwatch);
            }

            staged = stageResult.Staged;

            // Final cancellation check before mutating active state
            if (cancellationToken.IsCancellationRequested)
            {
                await SafeCleanupStagingAsync(staged).ConfigureAwait(false);
                trace.Add(SwitchState.Cancelled);
                return new SwitchResult(
                    Succeeded: false,
                    FinalState: SwitchState.Cancelled,
                    FailureCategory: SwitchFailureCategory.Cancelled,
                    Summary: "Switch cancelled by user before active state was modified.",
                    PreSwitchBackupId: backup.Manifest.BackupId,
                    PreSwitchBackupDirectory: backup.BackupDirectory,
                    ValidatedAccountId: null,
                    StateTrace: trace,
                    ManualRecoverySteps: [],
                    Duration: stopwatch.Elapsed);
            }

            // 5. ActivateTargetState (point of no return — failures from here trigger rollback)
            Transition(SwitchState.ActivateTargetState);
            RestoreResult activation;
            try
            {
                activation = await _restoreService.ActivateStagedAsync(staged, storage, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Error("Exception during ActivateTargetState", ex);
                activation = new RestoreResult(false, ClassifyException(ex, SwitchFailureCategory.ActivationFailed), ex.Message);
            }

            if (!activation.Succeeded)
            {
                return await ExecuteRollbackAsync(
                    activation.FailureCategory == SwitchFailureCategory.None ? SwitchFailureCategory.ActivationFailed : activation.FailureCategory,
                    activation.ErrorMessage ?? "Failed to activate target profile.",
                    backup.BackupDirectory,
                    backup.Manifest,
                    storage,
                    staged,
                    expectedPreviousAccountId,
                    trace,
                    stopwatch).ConfigureAwait(false);
            }

            // 6. StartApplication
            Transition(SwitchState.StartApplication);
            int launchedPid;
            try
            {
                launchedPid = await _processController.StartAsync(storage.ExecutablePath, CancellationToken.None).ConfigureAwait(false);
                if (launchedPid <= 0)
                {
                    throw new InvalidOperationException("Application launcher returned an invalid process ID.");
                }
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to launch Antigravity after activation", ex);
                return await ExecuteRollbackAsync(
                    SwitchFailureCategory.LaunchFailed,
                    $"Antigravity failed to launch: {ex.Message}",
                    backup.BackupDirectory,
                    backup.Manifest,
                    storage,
                    staged,
                    expectedPreviousAccountId,
                    trace,
                    stopwatch).ConfigureAwait(false);
            }

            // 7. ValidateTargetAccount
            Transition(SwitchState.ValidateTargetAccount);
            AccountValidationResult validation;
            try
            {
                validation = await _validator.ValidateAsync(
                    targetSnapshot.ExpectedAccountId,
                    launchedPid,
                    storage,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Error("Account validation threw an exception", ex);
                validation = new AccountValidationResult(false, null, ex.Message);
            }

            if (!validation.IsValid ||
                !string.Equals(validation.ObservedAccountId, targetSnapshot.ExpectedAccountId, StringComparison.OrdinalIgnoreCase))
            {
                var reason = validation.ErrorMessage
                    ?? $"Post-switch validation mismatch: expected '{targetSnapshot.ExpectedAccountId}', observed '{validation.ObservedAccountId ?? "unknown"}'.";
                return await ExecuteRollbackAsync(
                    SwitchFailureCategory.ValidationFailed,
                    reason,
                    backup.BackupDirectory,
                    backup.Manifest,
                    storage,
                    staged,
                    expectedPreviousAccountId,
                    trace,
                    stopwatch).ConfigureAwait(false);
            }

            // 8. Completed — clean up staging only after commit; preserve pre-switch backup
            await SafeCleanupStagingAsync(staged).ConfigureAwait(false);
            Transition(SwitchState.Completed);

            return new SwitchResult(
                Succeeded: true,
                FinalState: SwitchState.Completed,
                FailureCategory: SwitchFailureCategory.None,
                Summary: $"Switched to '{targetProfileId}' and independently verified active account.",
                PreSwitchBackupId: backup.Manifest.BackupId,
                PreSwitchBackupDirectory: backup.BackupDirectory,
                ValidatedAccountId: validation.ObservedAccountId,
                StateTrace: trace,
                ManualRecoverySteps: [],
                Duration: stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            if (staged is not null)
            {
                await SafeCleanupStagingAsync(staged).ConfigureAwait(false);
            }
            trace.Add(SwitchState.Cancelled);
            _logger.Warn("Switch operation cancelled before activation.");
            return new SwitchResult(
                Succeeded: false,
                FinalState: SwitchState.Cancelled,
                FailureCategory: SwitchFailureCategory.Cancelled,
                Summary: "Switch cancelled by user before active state was modified.",
                PreSwitchBackupId: null,
                PreSwitchBackupDirectory: null,
                ValidatedAccountId: null,
                StateTrace: trace,
                ManualRecoverySteps: [],
                Duration: stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            if (staged is not null)
            {
                await SafeCleanupStagingAsync(staged).ConfigureAwait(false);
            }
            _logger.Error("Unexpected pre-activation failure", ex);
            return Abort(ClassifyException(ex, SwitchFailureCategory.BackupFailed), ex.Message, null, null, trace, stopwatch);
        }
        finally
        {
            _switchLock.Release();
        }
    }

    private async Task<SwitchResult> ExecuteRollbackAsync(
        SwitchFailureCategory primaryFailure,
        string primaryReason,
        string backupDirectory,
        BackupManifest backupManifest,
        ProfileStorageMap storage,
        StagedRestore? staged,
        string? expectedPreviousAccountId,
        List<SwitchState> trace,
        Stopwatch stopwatch)
    {
        trace.Add(SwitchState.RollingBack);
        _logger.Warn($"Initiating rollback after {primaryFailure}: {primaryReason}");

        try
        {
            if (await _processController.IsRunningAsync(CancellationToken.None).ConfigureAwait(false))
            {
                var stopped = await _processController.StopAsync(CancellationToken.None).ConfigureAwait(false);
                if (!stopped || await _processController.IsRunningAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    throw new InvalidOperationException("Unable to stop Antigravity before rollback.");
                }
            }

            var restore = await _restoreService.RestoreBackupAsync(
                backupDirectory,
                backupManifest,
                storage,
                CancellationToken.None).ConfigureAwait(false);

            if (!restore.Succeeded)
            {
                throw new InvalidOperationException(restore.ErrorMessage ?? "Backup restoration returned failure.");
            }

            if (!string.IsNullOrWhiteSpace(expectedPreviousAccountId))
            {
                var rollbackPid = await _processController.StartAsync(storage.ExecutablePath, CancellationToken.None).ConfigureAwait(false);
                if (rollbackPid <= 0)
                {
                    throw new InvalidOperationException("Failed to relaunch Antigravity to verify rollback.");
                }

                var rollbackValidation = await _validator.ValidateAsync(
                    expectedPreviousAccountId,
                    rollbackPid,
                    storage,
                    CancellationToken.None).ConfigureAwait(false);

                if (!rollbackValidation.IsValid ||
                    !string.Equals(rollbackValidation.ObservedAccountId, expectedPreviousAccountId, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        rollbackValidation.ErrorMessage
                        ?? $"Rollback validation failed: expected '{expectedPreviousAccountId}', observed '{rollbackValidation.ObservedAccountId ?? "unknown"}'.");
                }
            }

            if (staged is not null)
            {
                await SafeCleanupStagingAsync(staged).ConfigureAwait(false);
            }

            trace.Add(SwitchState.RolledBack);
            _logger.Info($"Rollback succeeded using backup {backupManifest.BackupId}.");

            return new SwitchResult(
                Succeeded: false,
                FinalState: SwitchState.RolledBack,
                FailureCategory: primaryFailure,
                Summary: $"{primaryReason} Previous state was restored from backup '{backupManifest.BackupId}'.",
                PreSwitchBackupId: backupManifest.BackupId,
                PreSwitchBackupDirectory: backupDirectory,
                ValidatedAccountId: expectedPreviousAccountId,
                StateTrace: trace,
                ManualRecoverySteps: [],
                Duration: stopwatch.Elapsed);
        }
        catch (Exception rollbackEx)
        {
            _logger.Error("Rollback failed; entering RecoveryRequired state", rollbackEx);
            trace.Add(SwitchState.RecoveryRequired);

            var steps = BuildManualRecoverySteps(backupManifest.BackupId, backupDirectory, storage);
            return new SwitchResult(
                Succeeded: false,
                FinalState: SwitchState.RecoveryRequired,
                FailureCategory: SwitchFailureCategory.RollbackFailed,
                Summary: $"Switch failed ({primaryReason}) AND automatic rollback failed ({rollbackEx.Message}). Manual recovery is required.",
                PreSwitchBackupId: backupManifest.BackupId,
                PreSwitchBackupDirectory: backupDirectory,
                ValidatedAccountId: null,
                StateTrace: trace,
                ManualRecoverySteps: steps,
                Duration: stopwatch.Elapsed);
        }
    }

    private SwitchResult Abort(
        SwitchFailureCategory category,
        string reason,
        string? backupId,
        string? backupDirectory,
        List<SwitchState> trace,
        Stopwatch stopwatch)
    {
        trace.Add(SwitchState.Aborted);
        _logger.Warn($"Switch aborted ({category}): {reason}");
        return new SwitchResult(
            Succeeded: false,
            FinalState: SwitchState.Aborted,
            FailureCategory: category,
            Summary: reason,
            PreSwitchBackupId: backupId,
            PreSwitchBackupDirectory: backupDirectory,
            ValidatedAccountId: null,
            StateTrace: trace,
            ManualRecoverySteps: [],
            Duration: stopwatch.Elapsed);
    }

    private async Task SafeCleanupStagingAsync(StagedRestore staged)
    {
        try
        {
            await _restoreService.CleanupStagingAsync(staged, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to clean up staging directory '{staged.StageId}': {ex.Message}");
        }
    }

    private static SwitchFailureCategory ClassifyException(Exception ex, SwitchFailureCategory fallback)
    {
        if (ex is UnauthorizedAccessException)
        {
            return SwitchFailureCategory.AccessDenied;
        }
        if (ex is IOException io && IsDiskFullHResult(io.HResult))
        {
            return SwitchFailureCategory.DiskFull;
        }
        return fallback;
    }

    private static bool IsDiskFullHResult(int hResult)
    {
        const int ERROR_HANDLE_DISK_FULL = unchecked((int)0x80070027);
        const int ERROR_DISK_FULL = unchecked((int)0x80070070);
        return hResult == ERROR_HANDLE_DISK_FULL || hResult == ERROR_DISK_FULL;
    }

    private static IReadOnlyList<string> BuildManualRecoverySteps(
        string backupId,
        string backupDirectory,
        ProfileStorageMap storage)
    {
        return
        [
            "1. Close all Antigravity IDE windows cleanly and verify in Task Manager that no Antigravity IDE or agy.exe processes are running.",
            $"2. Confirm SQLite WAL files ({storage.StateDbPath}-wal and -shm) are no longer present.",
            $"3. Locate your verified pre-switch backup '{backupId}' at: {backupDirectory}",
            $"4. Restore 'state.vscdb' from the backup directory into: {storage.StateDbPath}",
            $"5. If needed, open Windows Credential Manager -> Windows Credentials -> Generic Credentials, remove '{storage.CredentialTargetName}', and sign in again through the official Antigravity IDE UI.",
            "6. Relaunch Antigravity IDE and confirm your expected account is active."
        ];
    }
}
