using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AntigravityAccountManager.Core.Profiles;
using AntigravityAccountManager.Core.Switching;

namespace AntigravityAccountManager.Infrastructure.Windows;

/// <summary>
/// Clean-room Win32 Credential Manager adapter (Advapi32.dll) with readback verification and memory zeroing.
/// Operates on CRED_TYPE_GENERIC targets such as 'gemini:antigravity'.
/// </summary>
public sealed class Win32CredentialStore : ICredentialStoreAdapter
{
    private const uint CRED_TYPE_GENERIC = 1;
    private const int ERROR_NOT_FOUND = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string? TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredWriteW(ref CREDENTIAL userCredential, uint flags);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);

    public Task<CredentialSnapshot?> ReadSnapshotAsync(string targetName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ReadSnapshot(targetName));
    }

    public Task WriteSnapshotAsync(string targetName, CredentialSnapshot? snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WriteSnapshot(targetName, snapshot);
        return Task.CompletedTask;
    }

    private static CredentialSnapshot? ReadSnapshot(string targetName)
    {
        if (!CredReadW(targetName, CRED_TYPE_GENERIC, 0, out var credPtr))
        {
            var err = Marshal.GetLastWin32Error();
            if (err == ERROR_NOT_FOUND)
            {
                return null;
            }
            throw new Win32Exception(err, $"CredReadW failed for target '{targetName}'.");
        }

        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);
            var blob = new byte[cred.CredentialBlobSize];
            if (cred.CredentialBlobSize > 0 && cred.CredentialBlob != IntPtr.Zero)
            {
                Marshal.Copy(cred.CredentialBlob, blob, 0, (int)cred.CredentialBlobSize);
            }

            return new CredentialSnapshot(
                cred.Flags,
                cred.Type,
                cred.Persist,
                cred.UserName,
                cred.Comment,
                cred.TargetAlias,
                blob);
        }
        finally
        {
            CredFree(credPtr);
        }
    }

    private static void WriteSnapshot(string targetName, CredentialSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            if (!CredDeleteW(targetName, CRED_TYPE_GENERIC, 0))
            {
                var err = Marshal.GetLastWin32Error();
                if (err != ERROR_NOT_FOUND)
                {
                    throw new Win32Exception(err, $"CredDeleteW failed for target '{targetName}'.");
                }
            }
            return;
        }

        var blobPtr = snapshot.RawPayloadBytes.Length > 0
            ? Marshal.AllocHGlobal(snapshot.RawPayloadBytes.Length)
            : IntPtr.Zero;

        try
        {
            if (blobPtr != IntPtr.Zero)
            {
                Marshal.Copy(snapshot.RawPayloadBytes, 0, blobPtr, snapshot.RawPayloadBytes.Length);
            }

            var cred = new CREDENTIAL
            {
                Flags = snapshot.Flags,
                Type = CRED_TYPE_GENERIC,
                TargetName = targetName,
                Comment = snapshot.Comment,
                CredentialBlobSize = (uint)snapshot.RawPayloadBytes.Length,
                CredentialBlob = blobPtr,
                Persist = snapshot.Persist == 0 ? 2u : snapshot.Persist,
                AttributeCount = 0,
                Attributes = IntPtr.Zero,
                TargetAlias = snapshot.TargetAlias,
                UserName = snapshot.UserName
            };

            if (!CredWriteW(ref cred, 0))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"CredWriteW failed for target '{targetName}'.");
            }
        }
        finally
        {
            if (blobPtr != IntPtr.Zero)
            {
                for (var i = 0; i < snapshot.RawPayloadBytes.Length; i++)
                {
                    Marshal.WriteByte(blobPtr, i, 0);
                }
                Marshal.FreeHGlobal(blobPtr);
            }
        }

        // Readback verification without logging secrets
        var verify = ReadSnapshot(targetName);
        try
        {
            if (verify is null ||
                !CryptographicOperations.FixedTimeEquals(verify.RawPayloadBytes, snapshot.RawPayloadBytes))
            {
                throw new InvalidOperationException($"Credential Manager readback verification failed for '{targetName}'.");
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
}
