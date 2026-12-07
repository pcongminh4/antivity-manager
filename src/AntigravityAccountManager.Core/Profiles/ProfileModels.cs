using AntigravityAccountManager.Core.Backups;

namespace AntigravityAccountManager.Core.Profiles;

public sealed record ProfileStorageMap(
    string ClientName,
    string AntigravityVersion,
    string ExecutablePath,
    string StateDbPath,
    string CredentialTargetName,
    string HubDiscoveryDirectory);

public sealed record BackupManifestEntry(
    string RelativePath,
    long SizeBytes,
    string Sha256Hex);

public enum BackupStatus
{
    InProgress,
    Verified,
    Failed,
    Corrupted
}

/// <summary>
/// Redacted backup manifest containing only structural and cryptographic integrity metadata.
/// Never stores secret values, tokens, cookies, or raw credential blobs.
/// </summary>
public sealed record BackupManifest(
    string BackupId,
    string SourceProfileId,
    string ClientName,
    string AntigravityVersion,
    DateTimeOffset CreatedUtc,
    IReadOnlyList<BackupManifestEntry> Files,
    bool HasCredentialSnapshot,
    int CredentialBlobSizeBytes,
    string? CredentialSha256Hex,
    BackupStatus Status,
    CompatibilityClassification Compatibility = CompatibilityClassification.Supported,
    bool RestoreTested = false);

public sealed record ProfileSnapshot(
    string ProfileId,
    string ExpectedAccountId,
    string ClientName,
    string AntigravityVersion,
    string SnapshotDirectory,
    BackupManifest Manifest);

/// <summary>
/// Opaque Windows Credential Manager snapshot. Never log or serialize raw bytes unencrypted.
/// </summary>
public sealed record CredentialSnapshot(
    uint Flags,
    uint Type,
    uint Persist,
    string? UserName,
    string? Comment,
    string? TargetAlias,
    byte[] RawPayloadBytes);
