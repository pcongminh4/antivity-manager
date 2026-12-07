using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;

namespace AntigravityAccountManager.Core.Accounts;

public sealed record AccountRecord(
    string Id,
    string DisplayName,
    string ExpectedAccountId,
    bool IsActive,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Note = "",
    DateTimeOffset? CooldownUntilUtc = null,
    int SortOrder = 0)
{
    public bool IsOnCooldown => CooldownUntilUtc is not null && CooldownUntilUtc.Value > DateTimeOffset.UtcNow;

    public string AvailabilityDisplay
    {
        get
        {
            if (CooldownUntilUtc is null)
            {
                return "Ready";
            }

            var remaining = CooldownUntilUtc.Value - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                return "Ready";
            }

            if (remaining.TotalMinutes < 1)
            {
                return "Cooldown (< 1m)";
            }

            var hours = (int)remaining.TotalHours;
            var mins = remaining.Minutes;
            return hours > 0 ? $"Cooldown ({hours}h {mins}m)" : $"Cooldown ({mins}m)";
        }
    }
}

public sealed record ProfileRecord(
    string Id,
    string AccountId,
    string ClientName,
    string AntigravityVersion,
    string SnapshotDirectory,
    string ManifestSha256,
    DateTimeOffset CreatedUtc);

public sealed record BackupRecord(
    string Id,
    string? ProfileId,
    string BackupDirectory,
    string ManifestSha256,
    string ClientName,
    string AntigravityVersion,
    DateTimeOffset CreatedUtc,
    BackupStatus Status,
    bool IsLastKnownGood);

public sealed record SwitchOperationRecord(
    string Id,
    string? SourceProfileId,
    string TargetProfileId,
    DateTimeOffset StartedUtc,
    DateTimeOffset EndedUtc,
    SwitchState FinalState,
    SwitchFailureCategory FailureCategory,
    string RedactedSummary,
    string? BackupId);

public interface IMetadataRepository
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken);
    Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountRecord>> ListAccountsAsync(CancellationToken cancellationToken);
    Task UpsertAccountAsync(AccountRecord account, CancellationToken cancellationToken);
    Task RenameAccountAsync(string accountId, string newDisplayName, CancellationToken cancellationToken);
    Task UpdateAccountNoteAsync(string accountId, string note, CancellationToken cancellationToken);
    Task SetAccountCooldownAsync(string accountId, DateTimeOffset? cooldownUntilUtc, CancellationToken cancellationToken);
    Task ReorderAccountsAsync(IReadOnlyList<string> orderedAccountIds, CancellationToken cancellationToken);
    Task SetActiveAccountAsync(string? accountId, CancellationToken cancellationToken);
    Task DeleteAccountAsync(string accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProfileRecord>> ListProfilesAsync(CancellationToken cancellationToken);
    Task<ProfileRecord?> GetProfileByAccountIdAsync(string accountId, CancellationToken cancellationToken);
    Task UpsertProfileAsync(ProfileRecord profile, CancellationToken cancellationToken);

    Task<IReadOnlyList<BackupRecord>> ListBackupsAsync(CancellationToken cancellationToken);
    Task RecordBackupAsync(BackupRecord backup, CancellationToken cancellationToken);

    Task<IReadOnlyList<SwitchOperationRecord>> ListSwitchOperationsAsync(int limit = 100, CancellationToken cancellationToken = default);
    Task RecordSwitchOperationAsync(SwitchOperationRecord operation, CancellationToken cancellationToken);

    Task<string?> GetSettingAsync(string key, CancellationToken cancellationToken);
    Task SetSettingAsync(string key, string value, CancellationToken cancellationToken);
}
