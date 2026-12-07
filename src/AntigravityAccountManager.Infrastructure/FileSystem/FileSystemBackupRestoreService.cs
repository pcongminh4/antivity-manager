using System.Security.Cryptography;
using System.Text.Json;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Security;

namespace AntigravityAccountManager.Infrastructure.FileSystem;

/// <summary>
/// Handles atomic, manifest-verified backup, staging, activation, and rollback of Antigravity profile state.
/// Never logs or persists raw credential bytes unencrypted; uses ISecretProtector (DPAPI CurrentUser) for credentials.
/// </summary>
public sealed class FileSystemBackupRestoreService : IProfileBackupService, IProfileRestoreService
{
    public const string StateDbFileName = "state.vscdb";
    public const string ManifestFileName = "manifest.json";
    public const string ProtectedCredentialFileName = "credential.dpapi";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _backupRootDirectory;
    private readonly string _stagingRootDirectory;
    private readonly ICredentialStoreAdapter _credentialStore;
    private readonly ISecretProtector _secretProtector;
    private readonly IRedactedLogger _logger;

    public FileSystemBackupRestoreService(
        string backupRootDirectory,
        string stagingRootDirectory,
        ICredentialStoreAdapter credentialStore,
        ISecretProtector secretProtector,
        IRedactedLogger logger)
    {
        _backupRootDirectory = backupRootDirectory;
        _stagingRootDirectory = stagingRootDirectory;
        _credentialStore = credentialStore;
        _secretProtector = secretProtector;
        _logger = logger;
    }

    public async Task<BackupResult> CreateBackupAsync(
        ProfileStorageMap storage,
        string sourceProfileId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            if (!File.Exists(storage.StateDbPath))
            {
                return new BackupResult(false, null, null, SwitchFailureCategory.StorageNotFound, $"State database not found at '{storage.StateDbPath}'.");
            }

            if (HasUncheckpointedWal(storage.StateDbPath))
            {
                return new BackupResult(false, null, null, SwitchFailureCategory.BackupFailed, "SQLite WAL/SHM files are still present. Close Antigravity gracefully before backing up.");
            }

            WindowsDirectoryAcl.EnsureRestrictedDirectory(_backupRootDirectory);

            var backupId = $"bkp_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}"[..32];
            var tempDir = Path.Combine(_backupRootDirectory, $".tmp_{backupId}");
            var finalDir = Path.Combine(_backupRootDirectory, backupId);
            Directory.CreateDirectory(tempDir);

            try
            {
                // 1. Copy primary state file (state.vscdb for IDE, app_storage.json for Desktop) and compute SHA-256
                var primaryFileName = Path.GetFileName(storage.StateDbPath);
                var destDb = Path.Combine(tempDir, primaryFileName);
                await CopyFileAsync(storage.StateDbPath, destDb, cancellationToken).ConfigureAwait(false);
                var dbHash = await ComputeSha256HexAsync(destDb, cancellationToken).ConfigureAwait(false);
                var dbSize = new FileInfo(destDb).Length;

                // 2. Capture Windows Credential Manager snapshot (encrypted via DPAPI at rest)
                var credSnapshot = await _credentialStore.ReadSnapshotAsync(storage.CredentialTargetName, cancellationToken).ConfigureAwait(false);
                var hasCred = false;
                var credSize = 0;
                string? credSha256 = null;

                if (credSnapshot is not null)
                {
                    hasCred = true;
                    credSize = credSnapshot.RawPayloadBytes.Length;
                    var serialized = JsonSerializer.SerializeToUtf8Bytes(credSnapshot);
                    byte[] protectedBytes;
                    try
                    {
                        protectedBytes = _secretProtector.Protect(serialized);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(serialized);
                        CryptographicOperations.ZeroMemory(credSnapshot.RawPayloadBytes);
                    }

                    var credPath = Path.Combine(tempDir, ProtectedCredentialFileName);
                    await File.WriteAllBytesAsync(credPath, protectedBytes, cancellationToken).ConfigureAwait(false);
                    credSha256 = Convert.ToHexString(SHA256.HashData(protectedBytes));
                }

                var manifest = new BackupManifest(
                    BackupId: backupId,
                    SourceProfileId: sourceProfileId,
                    ClientName: storage.ClientName,
                    AntigravityVersion: storage.AntigravityVersion,
                    CreatedUtc: DateTimeOffset.UtcNow,
                    Files: [new BackupManifestEntry(primaryFileName, dbSize, dbHash)],
                    HasCredentialSnapshot: hasCred,
                    CredentialBlobSizeBytes: credSize,
                    CredentialSha256Hex: credSha256,
                    Status: BackupStatus.Verified);

                var manifestPath = Path.Combine(tempDir, ManifestFileName);
                await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions), cancellationToken).ConfigureAwait(false);

                Directory.Move(tempDir, finalDir);
                _logger.Info($"Created backup '{backupId}' (files={manifest.Files.Count}, hasCred={hasCred}).");
                return new BackupResult(true, finalDir, manifest);
            }
            catch
            {
                TryDeleteDirectory(tempDir);
                throw;
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            return new BackupResult(false, null, null, SwitchFailureCategory.AccessDenied, ex.Message);
        }
        catch (IOException ex)
        {
            return new BackupResult(false, null, null, SwitchFailureCategory.BackupFailed, ex.Message);
        }
    }

    public async Task<BackupVerificationResult> VerifyBackupAsync(
        string backupDirectory,
        BackupManifest manifest,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(backupDirectory))
        {
            return new BackupVerificationResult(false, $"Backup directory '{backupDirectory}' does not exist.");
        }

        foreach (var entry in manifest.Files)
        {
            var filePath = Path.Combine(backupDirectory, entry.RelativePath);
            if (!File.Exists(filePath))
            {
                return new BackupVerificationResult(false, $"Backup file '{entry.RelativePath}' is missing.");
            }

            var actualSize = new FileInfo(filePath).Length;
            if (actualSize != entry.SizeBytes)
            {
                return new BackupVerificationResult(false, $"Backup file '{entry.RelativePath}' size mismatch (expected {entry.SizeBytes}, got {actualSize}).");
            }

            var actualHash = await ComputeSha256HexAsync(filePath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actualHash, entry.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                return new BackupVerificationResult(false, $"Backup file '{entry.RelativePath}' SHA-256 hash mismatch.");
            }
        }

        if (manifest.HasCredentialSnapshot)
        {
            var credPath = Path.Combine(backupDirectory, ProtectedCredentialFileName);
            if (!File.Exists(credPath))
            {
                return new BackupVerificationResult(false, "Protected credential snapshot file is missing.");
            }

            var actualHash = await ComputeSha256HexAsync(credPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actualHash, manifest.CredentialSha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                return new BackupVerificationResult(false, "Protected credential snapshot SHA-256 hash mismatch.");
            }
        }

        return new BackupVerificationResult(true);
    }

    public async Task<StageResult> StageAsync(ProfileSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var verifySource = await VerifyBackupAsync(snapshot.SnapshotDirectory, snapshot.Manifest, cancellationToken).ConfigureAwait(false);
        if (!verifySource.IsValid)
        {
            return new StageResult(false, null, SwitchFailureCategory.StageFailed, $"Source snapshot verification failed: {verifySource.ErrorMessage}");
        }

        WindowsDirectoryAcl.EnsureRestrictedDirectory(_stagingRootDirectory);
        var stageId = $"stg_{Guid.NewGuid():N}"[..16];
        var stageDir = Path.Combine(_stagingRootDirectory, stageId);
        Directory.CreateDirectory(stageDir);

        try
        {
            foreach (var entry in snapshot.Manifest.Files)
            {
                var src = Path.Combine(snapshot.SnapshotDirectory, entry.RelativePath);
                var dst = Path.Combine(stageDir, entry.RelativePath);
                await CopyFileAsync(src, dst, cancellationToken).ConfigureAwait(false);
            }

            if (snapshot.Manifest.HasCredentialSnapshot)
            {
                var srcCred = Path.Combine(snapshot.SnapshotDirectory, ProtectedCredentialFileName);
                var dstCred = Path.Combine(stageDir, ProtectedCredentialFileName);
                await CopyFileAsync(srcCred, dstCred, cancellationToken).ConfigureAwait(false);
            }

            var verifyStage = await VerifyBackupAsync(stageDir, snapshot.Manifest, cancellationToken).ConfigureAwait(false);
            if (!verifyStage.IsValid)
            {
                TryDeleteDirectory(stageDir);
                return new StageResult(false, null, SwitchFailureCategory.StageFailed, $"Staged snapshot verification failed: {verifyStage.ErrorMessage}");
            }

            return new StageResult(true, new StagedRestore(stageId, stageDir, snapshot));
        }
        catch (Exception ex)
        {
            TryDeleteDirectory(stageDir);
            return new StageResult(false, null, SwitchFailureCategory.StageFailed, ex.Message);
        }
    }

    public Task<RestoreResult> ActivateStagedAsync(
        StagedRestore staged,
        ProfileStorageMap targetStorage,
        CancellationToken cancellationToken)
    {
        return ApplyVerifiedDirectoryAsync(staged.StagingDirectory, staged.SourceSnapshot.Manifest, targetStorage, cancellationToken);
    }

    public Task<RestoreResult> RestoreBackupAsync(
        string backupDirectory,
        BackupManifest backupManifest,
        ProfileStorageMap targetStorage,
        CancellationToken cancellationToken)
    {
        return ApplyVerifiedDirectoryAsync(backupDirectory, backupManifest, targetStorage, cancellationToken);
    }

    public Task CleanupStagingAsync(StagedRestore staged, CancellationToken cancellationToken)
    {
        TryDeleteDirectory(staged.StagingDirectory);
        return Task.CompletedTask;
    }

    private async Task<RestoreResult> ApplyVerifiedDirectoryAsync(
        string sourceDir,
        BackupManifest manifest,
        ProfileStorageMap targetStorage,
        CancellationToken cancellationToken)
    {
        var verify = await VerifyBackupAsync(sourceDir, manifest, cancellationToken).ConfigureAwait(false);
        if (!verify.IsValid)
        {
            return new RestoreResult(false, SwitchFailureCategory.BackupVerificationFailed, verify.ErrorMessage);
        }

        if (HasUncheckpointedWal(targetStorage.StateDbPath))
        {
            return new RestoreResult(false, SwitchFailureCategory.ActivationFailed, "SQLite WAL/SHM files are present; refusing to overwrite active state.vscdb.");
        }

        try
        {
            // 1. Atomically replace primary state file via temp file in destination directory
            var primaryFileName = manifest.Files.Count > 0 ? manifest.Files[0].RelativePath : StateDbFileName;
            var srcDb = Path.Combine(sourceDir, primaryFileName);
            var targetDir = Path.GetDirectoryName(targetStorage.StateDbPath)!;
            Directory.CreateDirectory(targetDir);
            var tmpDb = $"{targetStorage.StateDbPath}.switch.tmp";
            await CopyFileAsync(srcDb, tmpDb, cancellationToken).ConfigureAwait(false);
            File.Move(tmpDb, targetStorage.StateDbPath, overwrite: true);

            // 2. Restore Windows Credential Manager snapshot (or clear if absent in snapshot)
            if (manifest.HasCredentialSnapshot)
            {
                var protectedBytes = await File.ReadAllBytesAsync(Path.Combine(sourceDir, ProtectedCredentialFileName), cancellationToken).ConfigureAwait(false);
                var plaintext = _secretProtector.Unprotect(protectedBytes);
                CredentialSnapshot? cred = null;
                try
                {
                    cred = JsonSerializer.Deserialize<CredentialSnapshot>(plaintext);
                    await _credentialStore.WriteSnapshotAsync(targetStorage.CredentialTargetName, cred, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plaintext);
                    if (cred is not null)
                    {
                        CryptographicOperations.ZeroMemory(cred.RawPayloadBytes);
                    }
                }
            }
            else
            {
                await _credentialStore.WriteSnapshotAsync(targetStorage.CredentialTargetName, null, cancellationToken).ConfigureAwait(false);
            }

            return new RestoreResult(true);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new RestoreResult(false, SwitchFailureCategory.AccessDenied, ex.Message);
        }
        catch (Exception ex)
        {
            return new RestoreResult(false, SwitchFailureCategory.ActivationFailed, ex.Message);
        }
    }

    private static bool HasUncheckpointedWal(string stateDbPath)
    {
        return File.Exists($"{stateDbPath}-wal") || File.Exists($"{stateDbPath}-shm");
    }

    private static async Task CopyFileAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using var dest = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await source.CopyToAsync(dest, cancellationToken).ConfigureAwait(false);
        await dest.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ComputeSha256HexAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of temp/staging dirs
        }
    }
}
