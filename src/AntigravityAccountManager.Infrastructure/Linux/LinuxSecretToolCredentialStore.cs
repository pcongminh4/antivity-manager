using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;

namespace AntigravityAccountManager.Infrastructure.Linux;

/// <summary>
/// Linux libsecret / GNOME Keyring adapter via 'secret-tool'.
/// Passes secret payloads strictly over stdin (never command-line args) to avoid /proc/&lt;pid&gt;/cmdline exposure.
/// </summary>
public sealed class LinuxSecretToolCredentialStore : ICredentialStoreAdapter
{
    public async Task<CredentialSnapshot?> ReadSnapshotAsync(string targetName, CancellationToken cancellationToken)
    {
        var (service, account) = SplitTarget(targetName);
        var psi = new ProcessStartInfo
        {
            FileName = "secret-tool",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("lookup");
        psi.ArgumentList.Add("service");
        psi.ArgumentList.Add(service);
        psi.ArgumentList.Add("account");
        psi.ArgumentList.Add(account);

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start 'secret-tool'. Install 'libsecret-tools' on Ubuntu/Debian or 'libsecret' on Fedora.");

        using var ms = new MemoryStream();
        await proc.StandardOutput.BaseStream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        if (proc.ExitCode != 0 || ms.Length == 0)
        {
            return null;
        }

        return new CredentialSnapshot(0, 1, 2, account, null, null, ms.ToArray());
    }

    public async Task WriteSnapshotAsync(string targetName, CredentialSnapshot? snapshot, CancellationToken cancellationToken)
    {
        var (service, account) = SplitTarget(targetName);

        if (snapshot is null)
        {
            var clearPsi = new ProcessStartInfo
            {
                FileName = "secret-tool",
                RedirectStandardError = true,
                UseShellExecute = false
            };
            clearPsi.ArgumentList.Add("clear");
            clearPsi.ArgumentList.Add("service");
            clearPsi.ArgumentList.Add(service);
            clearPsi.ArgumentList.Add("account");
            clearPsi.ArgumentList.Add(account);

            using var clearProc = Process.Start(clearPsi)
                ?? throw new InvalidOperationException("Failed to start 'secret-tool clear'.");
            await clearProc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var storePsi = new ProcessStartInfo
        {
            FileName = "secret-tool",
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        storePsi.ArgumentList.Add("store");
        storePsi.ArgumentList.Add($"--label={targetName}");
        storePsi.ArgumentList.Add("service");
        storePsi.ArgumentList.Add(service);
        storePsi.ArgumentList.Add("account");
        storePsi.ArgumentList.Add(account);

        using var storeProc = Process.Start(storePsi)
            ?? throw new InvalidOperationException("Failed to start 'secret-tool store'.");

        await storeProc.StandardInput.BaseStream.WriteAsync(snapshot.RawPayloadBytes, cancellationToken).ConfigureAwait(false);
        storeProc.StandardInput.Close();
        await storeProc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        if (storeProc.ExitCode != 0)
        {
            var err = await storeProc.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException($"secret-tool store failed (exit {storeProc.ExitCode}): {err.Trim()}");
        }

        // Readback verification without logging secret
        var verify = await ReadSnapshotAsync(targetName, cancellationToken).ConfigureAwait(false);
        try
        {
            if (verify is null || !CryptographicOperations.FixedTimeEquals(verify.RawPayloadBytes, snapshot.RawPayloadBytes))
            {
                throw new InvalidOperationException($"Linux keyring readback verification failed for '{targetName}'.");
            }
        }
        finally
        {
            if (verify is not null)
            {
                CryptographicOperations.ZeroMemory(verify.RawPayloadBytes);
            }
        }
    }

    public static (string Service, string Account) SplitTarget(string targetName)
    {
        var idx = targetName.IndexOf(':');
        return idx > 0 && idx < targetName.Length - 1
            ? (targetName[..idx], targetName[(idx + 1)..])
            : ("antigravity", targetName);
    }
}
