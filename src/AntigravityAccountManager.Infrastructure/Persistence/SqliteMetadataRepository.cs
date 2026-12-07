using System.Text.Json;
using AntigravityAccountManager.Core.Accounts;
using AntigravityAccountManager.Core.Common;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.FileSystem;
using AntigravityAccountManager.Infrastructure.Security;
using Microsoft.Data.Sqlite;

namespace AntigravityAccountManager.Infrastructure.Persistence;

/// <summary>
/// Parameterized, migration-managed SQLite metadata store.
/// Strictly stores non-secret application metadata only (never tokens, cookies, passwords, or credential blobs).
/// </summary>
public sealed class SqliteMetadataRepository : IMetadataRepository, IProfileSnapshotStore
{
    private readonly string _databasePath;
    private readonly string _connectionString;

    public SqliteMetadataRepository(string databasePath)
    {
        _databasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir))
        {
            WindowsDirectoryAcl.EnsureRestrictedDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
    }

    public string DatabasePath => _databasePath;

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA synchronous = FULL;";
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return conn;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);

        await using (var init = conn.CreateCommand())
        {
            init.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version INTEGER PRIMARY KEY,
                    applied_utc TEXT NOT NULL,
                    description TEXT NOT NULL
                );
                """;
            await init.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var currentVersion = await GetCurrentVersionInternalAsync(conn, cancellationToken).ConfigureAwait(false);

        if (currentVersion < 1)
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    CREATE TABLE IF NOT EXISTS accounts (
                        id TEXT PRIMARY KEY,
                        display_name TEXT NOT NULL,
                        expected_account_id TEXT NOT NULL,
                        is_active INTEGER NOT NULL DEFAULT 0,
                        created_utc TEXT NOT NULL,
                        updated_utc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS profiles (
                        id TEXT PRIMARY KEY,
                        account_id TEXT NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
                        client_name TEXT NOT NULL,
                        antigravity_version TEXT NOT NULL,
                        snapshot_directory TEXT NOT NULL,
                        manifest_sha256 TEXT NOT NULL,
                        created_utc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS backups (
                        id TEXT PRIMARY KEY,
                        profile_id TEXT,
                        backup_directory TEXT NOT NULL,
                        manifest_sha256 TEXT NOT NULL,
                        client_name TEXT NOT NULL,
                        antigravity_version TEXT NOT NULL,
                        created_utc TEXT NOT NULL,
                        status TEXT NOT NULL,
                        is_last_known_good INTEGER NOT NULL DEFAULT 0
                    );

                    CREATE TABLE IF NOT EXISTS switch_operations (
                        id TEXT PRIMARY KEY,
                        source_profile_id TEXT,
                        target_profile_id TEXT NOT NULL,
                        started_utc TEXT NOT NULL,
                        ended_utc TEXT NOT NULL,
                        final_state TEXT NOT NULL,
                        failure_category TEXT NOT NULL,
                        summary TEXT NOT NULL,
                        backup_id TEXT
                    );

                    CREATE TABLE IF NOT EXISTS app_settings (
                        key TEXT PRIMARY KEY,
                        value TEXT NOT NULL,
                        updated_utc TEXT NOT NULL
                    );

                    INSERT INTO schema_migrations (version, applied_utc, description)
                    VALUES (1, $now, 'Initial non-secret metadata schema');
                    """;
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }

        if (currentVersion < 2)
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    ALTER TABLE accounts ADD COLUMN note TEXT NOT NULL DEFAULT '';
                    ALTER TABLE accounts ADD COLUMN cooldown_until_utc TEXT;
                    INSERT INTO schema_migrations (version, applied_utc, description)
                    VALUES (2, $now, 'Add account notes and local cooldown timer');
                    """;
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }

        if (currentVersion < 3)
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await using (var alter = conn.CreateCommand())
                {
                    alter.Transaction = tx;
                    alter.CommandText = "ALTER TABLE accounts ADD COLUMN sort_order INTEGER NOT NULL DEFAULT 0;";
                    await alter.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                // Backfill 1-based sort_order for existing accounts
                var existingIds = new List<string>();
                await using (var sel = conn.CreateCommand())
                {
                    sel.Transaction = tx;
                    sel.CommandText = "SELECT id FROM accounts ORDER BY display_name ASC;";
                    await using var reader = await sel.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        existingIds.Add(reader.GetString(0));
                    }
                }

                for (var i = 0; i < existingIds.Count; i++)
                {
                    await using var upd = conn.CreateCommand();
                    upd.Transaction = tx;
                    upd.CommandText = "UPDATE accounts SET sort_order = $ord WHERE id = $id;";
                    upd.Parameters.AddWithValue("$ord", i + 1);
                    upd.Parameters.AddWithValue("$id", existingIds[i]);
                    await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await using (var mig = conn.CreateCommand())
                {
                    mig.Transaction = tx;
                    mig.CommandText = "INSERT INTO schema_migrations (version, applied_utc, description) VALUES (3, $now, 'Add explicit account sort_order');";
                    mig.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                    await mig.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }
    }

    public async Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        return await GetCurrentVersionInternalAsync(conn, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check;";
            var result = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
            return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<AccountRecord>> ListAccountsAsync(CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, display_name, expected_account_id, is_active, created_utc, updated_utc, note, cooldown_until_utc, sort_order FROM accounts ORDER BY sort_order ASC, display_name ASC;";
        var list = new List<AccountRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AccountRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3) == 1,
                DateTimeOffset.Parse(reader.GetString(4)),
                DateTimeOffset.Parse(reader.GetString(5)),
                reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                reader.IsDBNull(7) ? null : DateTimeOffset.Parse(reader.GetString(7)),
                reader.GetInt32(8)));
        }
        return list;
    }

    public async Task UpsertAccountAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        var effectiveOrder = account.SortOrder;
        if (effectiveOrder <= 0)
        {
            await using var maxCmd = conn.CreateCommand();
            maxCmd.CommandText = "SELECT COALESCE(MAX(sort_order), 0) + 1 FROM accounts;";
            effectiveOrder = Convert.ToInt32(await maxCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO accounts (id, display_name, expected_account_id, is_active, created_utc, updated_utc, note, cooldown_until_utc, sort_order)
            VALUES ($id, $displayName, $expectedAccountId, $isActive, $createdUtc, $updatedUtc, $note, $cooldownUtc, $sortOrder)
            ON CONFLICT(id) DO UPDATE SET
                display_name = excluded.display_name,
                expected_account_id = excluded.expected_account_id,
                is_active = excluded.is_active,
                updated_utc = excluded.updated_utc,
                note = excluded.note,
                cooldown_until_utc = excluded.cooldown_until_utc,
                sort_order = CASE WHEN $explicitOrder > 0 THEN excluded.sort_order ELSE accounts.sort_order END;
            """;
        cmd.Parameters.AddWithValue("$id", account.Id);
        cmd.Parameters.AddWithValue("$displayName", account.DisplayName);
        cmd.Parameters.AddWithValue("$expectedAccountId", account.ExpectedAccountId);
        cmd.Parameters.AddWithValue("$isActive", account.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("$createdUtc", account.CreatedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$updatedUtc", account.UpdatedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$note", account.Note ?? string.Empty);
        cmd.Parameters.AddWithValue("$cooldownUtc", account.CooldownUntilUtc.HasValue ? account.CooldownUntilUtc.Value.ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$sortOrder", effectiveOrder);
        cmd.Parameters.AddWithValue("$explicitOrder", account.SortOrder);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReorderAccountsAsync(IReadOnlyList<string> orderedAccountIds, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var i = 0; i < orderedAccountIds.Count; i++)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE accounts SET sort_order = $ord, updated_utc = $now WHERE id = $id;";
                cmd.Parameters.AddWithValue("$ord", i + 1);
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                cmd.Parameters.AddWithValue("$id", orderedAccountIds[i]);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task RenameAccountAsync(string accountId, string newDisplayName, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE accounts SET display_name = $name, updated_utc = $now WHERE id = $id;";
        cmd.Parameters.AddWithValue("$name", newDisplayName.Trim());
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", accountId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAccountNoteAsync(string accountId, string note, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE accounts SET note = $note, updated_utc = $now WHERE id = $id;";
        cmd.Parameters.AddWithValue("$note", note.Trim());
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", accountId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetAccountCooldownAsync(string accountId, DateTimeOffset? cooldownUntilUtc, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE accounts SET cooldown_until_utc = $cooldown, updated_utc = $now WHERE id = $id;";
        cmd.Parameters.AddWithValue("$cooldown", cooldownUntilUtc.HasValue ? cooldownUntilUtc.Value.ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", accountId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetActiveAccountAsync(string? accountId, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using (var clear = conn.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "UPDATE accounts SET is_active = 0;";
                await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(accountId))
            {
                await using var set = conn.CreateCommand();
                set.Transaction = tx;
                set.CommandText = "UPDATE accounts SET is_active = 1, updated_utc = $now WHERE id = $id;";
                set.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                set.Parameters.AddWithValue("$id", accountId);
                await set.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task DeleteAccountAsync(string accountId, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM accounts WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", accountId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ProfileRecord>> ListProfilesAsync(CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, account_id, client_name, antigravity_version, snapshot_directory, manifest_sha256, created_utc FROM profiles ORDER BY created_utc DESC;";
        var list = new List<ProfileRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ProfileRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                DateTimeOffset.Parse(reader.GetString(6))));
        }
        return list;
    }

    public async Task<ProfileRecord?> GetProfileByAccountIdAsync(string accountId, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, account_id, client_name, antigravity_version, snapshot_directory, manifest_sha256, created_utc FROM profiles WHERE account_id = $aid ORDER BY created_utc DESC LIMIT 1;";
        cmd.Parameters.AddWithValue("$aid", accountId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new ProfileRecord(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            DateTimeOffset.Parse(reader.GetString(6)));
    }

    public async Task UpsertProfileAsync(ProfileRecord profile, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO profiles (id, account_id, client_name, antigravity_version, snapshot_directory, manifest_sha256, created_utc)
            VALUES ($id, $accountId, $clientName, $version, $snapshotDir, $manifestHash, $createdUtc)
            ON CONFLICT(id) DO UPDATE SET
                client_name = excluded.client_name,
                antigravity_version = excluded.antigravity_version,
                snapshot_directory = excluded.snapshot_directory,
                manifest_sha256 = excluded.manifest_sha256;
            """;
        cmd.Parameters.AddWithValue("$id", profile.Id);
        cmd.Parameters.AddWithValue("$accountId", profile.AccountId);
        cmd.Parameters.AddWithValue("$clientName", profile.ClientName);
        cmd.Parameters.AddWithValue("$version", profile.AntigravityVersion);
        cmd.Parameters.AddWithValue("$snapshotDir", profile.SnapshotDirectory);
        cmd.Parameters.AddWithValue("$manifestHash", profile.ManifestSha256);
        cmd.Parameters.AddWithValue("$createdUtc", profile.CreatedUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BackupRecord>> ListBackupsAsync(CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, profile_id, backup_directory, manifest_sha256, client_name, antigravity_version, created_utc, status, is_last_known_good FROM backups ORDER BY created_utc DESC;";
        var list = new List<BackupRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new BackupRecord(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                DateTimeOffset.Parse(reader.GetString(6)),
                Enum.TryParse<BackupStatus>(reader.GetString(7), out var st) ? st : BackupStatus.Failed,
                reader.GetInt32(8) == 1));
        }
        return list;
    }

    public async Task RecordBackupAsync(BackupRecord backup, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (backup.IsLastKnownGood)
            {
                await using var clear = conn.CreateCommand();
                clear.Transaction = tx;
                clear.CommandText = "UPDATE backups SET is_last_known_good = 0;";
                await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO backups (id, profile_id, backup_directory, manifest_sha256, client_name, antigravity_version, created_utc, status, is_last_known_good)
                VALUES ($id, $profileId, $dir, $hash, $client, $version, $createdUtc, $status, $lkg)
                ON CONFLICT(id) DO UPDATE SET
                    status = excluded.status,
                    is_last_known_good = excluded.is_last_known_good;
                """;
            cmd.Parameters.AddWithValue("$id", backup.Id);
            cmd.Parameters.AddWithValue("$profileId", (object?)backup.ProfileId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dir", backup.BackupDirectory);
            cmd.Parameters.AddWithValue("$hash", backup.ManifestSha256);
            cmd.Parameters.AddWithValue("$client", backup.ClientName);
            cmd.Parameters.AddWithValue("$version", backup.AntigravityVersion);
            cmd.Parameters.AddWithValue("$createdUtc", backup.CreatedUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$status", backup.Status.ToString());
            cmd.Parameters.AddWithValue("$lkg", backup.IsLastKnownGood ? 1 : 0);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<SwitchOperationRecord>> ListSwitchOperationsAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, source_profile_id, target_profile_id, started_utc, ended_utc, final_state, failure_category, summary, backup_id FROM switch_operations ORDER BY started_utc DESC LIMIT $limit;";
        cmd.Parameters.AddWithValue("$limit", Math.Max(1, limit));
        var list = new List<SwitchOperationRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new SwitchOperationRecord(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.GetString(2),
                DateTimeOffset.Parse(reader.GetString(3)),
                DateTimeOffset.Parse(reader.GetString(4)),
                Enum.TryParse<SwitchState>(reader.GetString(5), out var fs) ? fs : SwitchState.Aborted,
                Enum.TryParse<SwitchFailureCategory>(reader.GetString(6), out var fc) ? fc : SwitchFailureCategory.None,
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8)));
        }
        return list;
    }

    public async Task RecordSwitchOperationAsync(SwitchOperationRecord operation, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO switch_operations (id, source_profile_id, target_profile_id, started_utc, ended_utc, final_state, failure_category, summary, backup_id)
            VALUES ($id, $src, $dst, $start, $end, $state, $cat, $summary, $bkp);
            """;
        cmd.Parameters.AddWithValue("$id", operation.Id);
        cmd.Parameters.AddWithValue("$src", (object?)operation.SourceProfileId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$dst", operation.TargetProfileId);
        cmd.Parameters.AddWithValue("$start", operation.StartedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$end", operation.EndedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$state", operation.FinalState.ToString());
        cmd.Parameters.AddWithValue("$cat", operation.FailureCategory.ToString());
        cmd.Parameters.AddWithValue("$summary", SecretRedactor.Redact(operation.RedactedSummary));
        cmd.Parameters.AddWithValue("$bkp", (object?)operation.BackupId ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> GetSettingAsync(string key, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM app_settings WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", key);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    public async Task SetSettingAsync(string key, string value, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_settings (key, value, updated_utc)
            VALUES ($key, $value, $now)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProfileSnapshot?> GetSnapshotAsync(string profileId, CancellationToken cancellationToken)
    {
        await using var conn = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT p.id, a.expected_account_id, p.client_name, p.antigravity_version, p.snapshot_directory
            FROM profiles p
            INNER JOIN accounts a ON a.id = p.account_id
            WHERE p.id = $id OR p.account_id = $id
            ORDER BY p.created_utc DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", profileId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var id = reader.GetString(0);
        var expectedAccountId = reader.GetString(1);
        var clientName = reader.GetString(2);
        var version = reader.GetString(3);
        var dir = reader.GetString(4);

        var manifestPath = Path.Combine(dir, FileSystemBackupRestoreService.ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var json = await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(json);
        if (manifest is null)
        {
            return null;
        }

        return new ProfileSnapshot(id, expectedAccountId, clientName, version, dir, manifest);
    }

    private static async Task<int> GetCurrentVersionInternalAsync(SqliteConnection conn, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_migrations;";
        var result = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result);
    }
}
