namespace AntigravityAccountManager.Core.Backups;

public enum CompatibilityClassification
{
    Unknown,
    Supported,
    Unsupported
}

public sealed record BackupRetentionPolicy(
    int MaxBackupsToKeep = 5)
{
    public int EffectiveMaxToKeep => Math.Max(1, MaxBackupsToKeep);
}

public sealed record BackupRetentionResult(
    int RetainedCount,
    int DeletedCount,
    string? ProtectedLastKnownGoodBackupId,
    IReadOnlyList<string> DeletedBackupIds);

public interface IBackupRetentionService
{
    Task<BackupRetentionResult> ApplyRetentionAsync(
        string backupRootDirectory,
        BackupRetentionPolicy policy,
        string? lastKnownGoodBackupId,
        CancellationToken cancellationToken);
}
