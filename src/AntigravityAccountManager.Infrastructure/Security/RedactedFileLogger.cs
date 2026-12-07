using System.Text.Json;
using AntigravityAccountManager.Core.Common;

namespace AntigravityAccountManager.Infrastructure.Security;

/// <summary>
/// Writes structured JSONL diagnostic logs to an ACL-restricted local directory.
/// Every message and exception detail is passed through SecretRedactor before touching disk.
/// </summary>
public sealed class RedactedFileLogger : IRedactedLogger
{
    private readonly string _logDirectory;
    private readonly string _logFilePath;
    private readonly long _maxFileBytes;
    private readonly Lock _gate = new();

    public RedactedFileLogger(string logDirectory, string fileName = "diagnostics.jsonl", long maxFileBytes = 2 * 1024 * 1024)
    {
        _logDirectory = logDirectory;
        _maxFileBytes = Math.Max(16 * 1024, maxFileBytes);
        WindowsDirectoryAcl.EnsureRestrictedDirectory(_logDirectory);
        _logFilePath = Path.Combine(_logDirectory, fileName);
    }

    public string LogFilePath => _logFilePath;

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message) => Write("WARN", message, null);
    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        var entry = new
        {
            ts = DateTimeOffset.UtcNow.ToString("O"),
            level,
            message = SecretRedactor.Redact(message),
            exceptionType = exception?.GetType().Name,
            exceptionMessage = exception is null ? null : SecretRedactor.Redact(exception.Message)
        };

        var line = JsonSerializer.Serialize(entry) + Environment.NewLine;

        lock (_gate)
        {
            RotateIfNeeded();
            File.AppendAllText(_logFilePath, line);
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_logFilePath))
        {
            return;
        }

        var info = new FileInfo(_logFilePath);
        if (info.Length < _maxFileBytes)
        {
            return;
        }

        var archive = Path.Combine(_logDirectory, $"diagnostics.{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.jsonl");
        File.Move(_logFilePath, archive, overwrite: true);
    }
}
