using System.Text.RegularExpressions;

namespace AntigravityAccountManager.Core.Common;

public interface IRedactedLogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}

public static partial class SecretRedactor
{
    private const string RedactedMarker = "[REDACTED]";

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.Compiled)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9._~+/=-]{8,}", RegexOptions.Compiled)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"(?i)(ya29\.|1//)[A-Za-z0-9._~+/-]{10,}", RegexOptions.Compiled)]
    private static partial Regex GoogleTokenRegex();

    [GeneratedRegex(@"(?i)((?:access_token|refresh_token|id_token|csrf_token|cookie|password|secret)\s*[=:]\s*[""']?)([^""'\s,;}\]]+)", RegexOptions.Compiled)]
    private static partial Regex KeyValueSecretRegex();

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var result = JwtRegex().Replace(input, RedactedMarker);
        result = BearerRegex().Replace(result, $"$1{RedactedMarker}");
        result = GoogleTokenRegex().Replace(result, RedactedMarker);
        result = KeyValueSecretRegex().Replace(result, $"$1{RedactedMarker}");
        return result;
    }
}

public sealed class InMemoryRedactedLogger : IRedactedLogger
{
    private readonly List<string> _entries = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public void Info(string message) => Append("INFO", message);
    public void Warn(string message) => Append("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        var detail = exception is null ? message : $"{message} ({exception.GetType().Name}: {exception.Message})";
        Append("ERROR", detail);
    }

    private void Append(string level, string message)
    {
        lock (_gate)
        {
            _entries.Add($"[{DateTimeOffset.UtcNow:O}] [{level}] {SecretRedactor.Redact(message)}");
        }
    }
}
