using AntigravityAccountManager.Core.Backups;

namespace AntigravityAccountManager.Core.Switching;

public sealed record VersionCompatibilityRecord(
    string ClientName,
    string Version,
    CompatibilityClassification Classification,
    string StorageAdapterKey,
    string Notes);

public sealed class CompatibilityRegistry : IVersionCompatibilityPolicy
{
    private static readonly Version MinIdeVersion = new(2, 6, 0);
    private static readonly Version MinDesktopVersion = new(2, 36, 0);
    private static readonly Version MaxExclusiveVersion = new(3, 0, 0);

    private readonly Dictionary<(string Client, string Version), VersionCompatibilityRecord> _records = new();

    public CompatibilityRegistry(IEnumerable<VersionCompatibilityRecord>? records = null)
    {
        if (records is null)
        {
            Register(new VersionCompatibilityRecord(
                "Antigravity IDE",
                "2.9.0",
                CompatibilityClassification.Supported,
                "ide-v2.6+-dual-store",
                "Verified baseline in ADR-0001 (Windows Credential Manager gemini:antigravity + state.vscdb)."));
            Register(new VersionCompatibilityRecord(
                "Antigravity",
                "2.36.0",
                CompatibilityClassification.Supported,
                "desktop-v2.36+-cred-and-app-storage",
                "Verified baseline in ADR-0002 (Windows Credential Manager gemini:antigravity + app_storage.json)."));
            Register(new VersionCompatibilityRecord(
                "Antigravity",
                "2.38.0",
                CompatibilityClassification.Supported,
                "desktop-v2.36+-cred-and-app-storage",
                "Verified update in 2.x Desktop family (gemini:antigravity + app_storage.json)."));
            return;
        }

        foreach (var r in records)
        {
            Register(r);
        }
    }

    public void Register(VersionCompatibilityRecord record)
    {
        _records[(record.ClientName.Trim().ToLowerInvariant(), record.Version.Trim().ToLowerInvariant())] = record;
    }

    public IReadOnlyList<VersionCompatibilityRecord> ListAll() => [.. _records.Values];

    public VersionCompatibilityRecord? Find(string clientName, string version)
    {
        var key = (clientName.Trim().ToLowerInvariant(), version.Trim().ToLowerInvariant());
        return _records.TryGetValue(key, out var rec) ? rec : null;
    }

    public VersionCompatibilityResult Evaluate(string clientName, string version)
    {
        if (string.IsNullOrWhiteSpace(clientName) || string.IsNullOrWhiteSpace(version))
        {
            return new VersionCompatibilityResult(false, "Client name or version could not be detected; switching is disabled by default.");
        }

        // 1. Exact record match takes precedence (allows explicitly blocking a known-bad version)
        var record = Find(clientName, version);
        if (record is not null)
        {
            if (record.Classification != CompatibilityClassification.Supported)
            {
                return new VersionCompatibilityResult(
                    false,
                    $"Version '{clientName} {version}' is marked {record.Classification}: {record.Notes}");
            }

            return new VersionCompatibilityResult(true, $"Verified ({record.ClientName} {record.Version}, adapter={record.StorageAdapterKey}).");
        }

        // 2. Safe 2.x range fallback for minor auto-updates (major 3.0+ and legacy versions remain blocked)
        if (!TryParseSemVer(version, out var parsed))
        {
            return new VersionCompatibilityResult(false, $"Unparseable version '{version}'; switching is refused by default.");
        }

        if (string.Equals(clientName.Trim(), "Antigravity IDE", StringComparison.OrdinalIgnoreCase) &&
            parsed >= MinIdeVersion && parsed < MaxExclusiveVersion)
        {
            return new VersionCompatibilityResult(true, $"Supported 2.x range (Antigravity IDE {version}, adapter=ide-v2.6+-dual-store).");
        }

        if (string.Equals(clientName.Trim(), "Antigravity", StringComparison.OrdinalIgnoreCase) &&
            parsed >= MinDesktopVersion && parsed < MaxExclusiveVersion)
        {
            return new VersionCompatibilityResult(true, $"Supported 2.x range (Antigravity {version}, adapter=desktop-v2.36+-cred-and-app-storage).");
        }

        return new VersionCompatibilityResult(
            false,
            $"Version '{clientName} {version}' is outside the supported 2.x compatibility range and has not been verified.");
    }

    public static bool TryParseSemVer(string raw, out Version version)
    {
        var cleaned = raw.Trim().Split('-', '+')[0];
        return Version.TryParse(cleaned, out version!);
    }
}
