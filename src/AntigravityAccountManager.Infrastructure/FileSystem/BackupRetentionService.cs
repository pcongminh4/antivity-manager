using System.Text.Json;
using AntigravityAccountManager.Core.Backups;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;

namespace AntigravityAccountManager.Infrastructure.FileSystem;

/// <summary>
/// Enforces bounded backup retention while guaranteeing the last known-good verified backup is NEVER auto-deleted.
/// </summary>
public sealed class BackupRetentionService : IBackupRetentionService
{
    private readonly IRedactedLogger _logger;

    public BackupRetentionService(IRedactedLogger logger)
    {
        _logger = logger;
    }

    public async Task<BackupRetentionResult> ApplyRetentionAsync(
        string backupRootDirectory,
        BackupRetentionPolicy policy,
        string? lastKnownGoodBackupId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(backupRootDirectory))
        {
            return new BackupRetentionResult(0, 0, lastKnownGoodBackupId, []);
        }

        var entries = new List<(string DirPath, BackupManifest Manifest)>();
        foreach (var dir in Directory.EnumerateDirectories(backupRootDirectory))
        {
            var dirName = Path.GetFileName(dir);
            if (dirName.StartsWith(".tmp_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var manifestPath = Path.Combine(dir, FileSystemBackupRestoreService.ManifestFileName);
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            try
            {
                var json = await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);
                var manifest = JsonSerializer.Deserialize<BackupManifest>(json);
                if (manifest is not null)
                {
                    entries.Add((dir, manifest));
                }
            }
            catch
            {
                // Do not auto-delete unreadable backup folders without explicit user confirmation.
                _logger.Warn($"Skipping backup folder '{dirName}' during retention: manifest unreadable.");
            }
        }

        var ordered = entries
            .OrderByDescending(e => e.Manifest.CreatedUtc)
            .ToList();

        // Always identify a protected last known-good verified backup
        var protectedId = lastKnownGoodBackupId;
        if (string.IsNullOrWhiteSpace(protectedId) ||
            !ordered.Any(e => string.Equals(e.Manifest.BackupId, protectedId, StringComparison.OrdinalIgnoreCase)))
        {
            protectedId = ordered
                .FirstOrDefault(e => e.Manifest.Status == BackupStatus.Verified)
                .Manifest?.BackupId;
        }

        var maxKeep = policy.EffectiveMaxToKeep;
        var retained = new List<(string DirPath, BackupManifest Manifest)>();
        var toDelete = new List<(string DirPath, BackupManifest Manifest)>();

        foreach (var item in ordered)
        {
            var isProtected = !string.IsNullOrWhiteSpace(protectedId) &&
                              string.Equals(item.Manifest.BackupId, protectedId, StringComparison.OrdinalIgnoreCase);

            if (isProtected || retained.Count < maxKeep)
            {
                retained.Add(item);
            }
            else
            {
                toDelete.Add(item);
            }
        }

        var deletedIds = new List<string>();
        foreach (var item in toDelete)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                Directory.Delete(item.DirPath, recursive: true);
                deletedIds.Add(item.Manifest.BackupId);
                _logger.Info($"Retention pruned old backup '{item.Manifest.BackupId}'.");
            }
            catch (Exception ex)
            {
                _logger.Warn($"Failed to prune backup '{item.Manifest.BackupId}': {ex.Message}");
            }
        }

        return new BackupRetentionResult(
            RetainedCount: retained.Count,
            DeletedCount: deletedIds.Count,
            ProtectedLastKnownGoodBackupId: protectedId,
            DeletedBackupIds: deletedIds);
    }
}
