using AntigravityAccountManager.Core.Profiles;

namespace AntigravityAccountManager.Core.Switching;

public enum SwitchState
{
    Idle,
    Preflight,
    StopApplication,
    BackupCurrentState,
    StageTargetState,
    ActivateTargetState,
    StartApplication,
    ValidateTargetAccount,
    Completed,
    Aborted,
    Cancelled,
    RollingBack,
    RolledBack,
    RecoveryRequired
}

public enum SwitchFailureCategory
{
    None,
    UnsupportedVersion,
    StorageNotFound,
    ProcessRefusedToStop,
    BackupFailed,
    BackupVerificationFailed,
    TargetSnapshotMissing,
    TargetSnapshotIncompatible,
    StageFailed,
    ActivationFailed,
    LaunchFailed,
    ValidationFailed,
    DiskFull,
    AccessDenied,
    Cancelled,
    RollbackFailed,
    SwitchAlreadyInProgress
}

public sealed record VersionCompatibilityResult(
    bool IsSupported,
    string Reason);

public sealed record BackupResult(
    bool Succeeded,
    string? BackupDirectory,
    BackupManifest? Manifest,
    SwitchFailureCategory FailureCategory = SwitchFailureCategory.None,
    string? ErrorMessage = null);

public sealed record BackupVerificationResult(
    bool IsValid,
    string? ErrorMessage = null);

public sealed record StagedRestore(
    string StageId,
    string StagingDirectory,
    ProfileSnapshot SourceSnapshot);

public sealed record StageResult(
    bool Succeeded,
    StagedRestore? Staged,
    SwitchFailureCategory FailureCategory = SwitchFailureCategory.None,
    string? ErrorMessage = null);

public sealed record RestoreResult(
    bool Succeeded,
    SwitchFailureCategory FailureCategory = SwitchFailureCategory.None,
    string? ErrorMessage = null);

public sealed record AccountValidationResult(
    bool IsValid,
    string? ObservedAccountId,
    string? ErrorMessage = null);

public sealed record SwitchResult(
    bool Succeeded,
    SwitchState FinalState,
    SwitchFailureCategory FailureCategory,
    string Summary,
    string? PreSwitchBackupId,
    string? PreSwitchBackupDirectory,
    string? ValidatedAccountId,
    IReadOnlyList<SwitchState> StateTrace,
    IReadOnlyList<string> ManualRecoverySteps,
    TimeSpan Duration);
