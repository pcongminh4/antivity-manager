using AntigravityAccountManager.Core.Profiles;

namespace AntigravityAccountManager.Core.Switching;

public interface IAntigravityProcessController
{
    Task<bool> IsRunningAsync(CancellationToken cancellationToken);
    Task<bool> StopAsync(CancellationToken cancellationToken);
    Task<int> StartAsync(string executablePath, CancellationToken cancellationToken);
}

public interface IProfileStorageDiscovery
{
    Task<ProfileStorageMap?> DiscoverAsync(CancellationToken cancellationToken);
}

public interface IVersionCompatibilityPolicy
{
    VersionCompatibilityResult Evaluate(string clientName, string version);
}

public interface IProfileSnapshotStore
{
    Task<ProfileSnapshot?> GetSnapshotAsync(string profileId, CancellationToken cancellationToken);
}

public interface IProfileBackupService
{
    Task<BackupResult> CreateBackupAsync(
        ProfileStorageMap storage,
        string sourceProfileId,
        CancellationToken cancellationToken);

    Task<BackupVerificationResult> VerifyBackupAsync(
        string backupDirectory,
        BackupManifest manifest,
        CancellationToken cancellationToken);
}

public interface IProfileRestoreService
{
    Task<StageResult> StageAsync(
        ProfileSnapshot snapshot,
        CancellationToken cancellationToken);

    Task<RestoreResult> ActivateStagedAsync(
        StagedRestore staged,
        ProfileStorageMap targetStorage,
        CancellationToken cancellationToken);

    Task<RestoreResult> RestoreBackupAsync(
        string backupDirectory,
        BackupManifest backupManifest,
        ProfileStorageMap targetStorage,
        CancellationToken cancellationToken);

    Task CleanupStagingAsync(
        StagedRestore staged,
        CancellationToken cancellationToken);
}

public interface IAccountStateValidator
{
    Task<AccountValidationResult> ValidateAsync(
        string expectedAccountId,
        int launchedProcessId,
        ProfileStorageMap storage,
        CancellationToken cancellationToken);
}

public interface ICredentialStoreAdapter
{
    Task<CredentialSnapshot?> ReadSnapshotAsync(string targetName, CancellationToken cancellationToken);
    Task WriteSnapshotAsync(string targetName, CredentialSnapshot? snapshot, CancellationToken cancellationToken);
}

public interface ISecretProtector
{
    byte[] Protect(byte[] plaintext);
    byte[] Unprotect(byte[] protectedBytes);
}

public interface IAccountSwitchService
{
    Task<SwitchResult> SwitchAsync(
        string targetProfileId,
        string? currentProfileId = null,
        CancellationToken cancellationToken = default,
        string? expectedPreviousAccountId = null);
}
