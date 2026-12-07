using System.ComponentModel;
using System.Runtime.InteropServices;
using AntigravityAccountManager.Core.Switching;
#if WINDOWS
using System.Security.AccessControl;
using System.Security.Principal;
#endif

namespace AntigravityAccountManager.Infrastructure.Security;

/// <summary>
/// Windows DPAPI protector (CurrentUser scope) backed by Crypt32.dll CryptProtectData/CryptUnprotectData.
/// Protects serialized credential snapshots at rest under the current Windows user context.
/// </summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (plaintext.Length == 0)
        {
            return [];
        }

        var inBlob = new DATA_BLOB { cbData = plaintext.Length, pbData = Marshal.AllocHGlobal(plaintext.Length) };
        DATA_BLOB outBlob = default;
        try
        {
            Marshal.Copy(plaintext, 0, inBlob.pbData, plaintext.Length);
            if (!CryptProtectData(ref inBlob, "AntigravityAccountManager", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI CryptProtectData failed.");
            }

            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero)
            {
                ZeroAndFreeHGlobal(inBlob.pbData, inBlob.cbData);
            }
            if (outBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outBlob.pbData);
            }
        }
    }

    public byte[] Unprotect(byte[] protectedBytes)
    {
        ArgumentNullException.ThrowIfNull(protectedBytes);
        if (protectedBytes.Length == 0)
        {
            return [];
        }

        var inBlob = new DATA_BLOB { cbData = protectedBytes.Length, pbData = Marshal.AllocHGlobal(protectedBytes.Length) };
        DATA_BLOB outBlob = default;
        try
        {
            Marshal.Copy(protectedBytes, 0, inBlob.pbData, protectedBytes.Length);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI CryptUnprotectData failed.");
            }

            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(inBlob.pbData);
            }
            if (outBlob.pbData != IntPtr.Zero)
            {
                ZeroMemoryPtr(outBlob.pbData, outBlob.cbData);
                LocalFree(outBlob.pbData);
            }
        }
    }

    private static void ZeroAndFreeHGlobal(IntPtr ptr, int length)
    {
        ZeroMemoryPtr(ptr, length);
        Marshal.FreeHGlobal(ptr);
    }

    private static void ZeroMemoryPtr(IntPtr ptr, int length)
    {
        for (var i = 0; i < length; i++)
        {
            Marshal.WriteByte(ptr, i, 0);
        }
    }
}

public static class WindowsDirectoryAcl
{
    /// <summary>
    /// Creates the directory if needed and restricts permissions to the current user
    /// (NTFS ACL on Windows, POSIX 0700 on Linux/macOS).
    /// </summary>
    public static void EnsureRestrictedDirectory(string directoryPath)
    {
        var dirInfo = Directory.CreateDirectory(directoryPath);
        try
        {
#if WINDOWS
            var identity = WindowsIdentity.GetCurrent().User;
            if (identity is null)
            {
                return;
            }

            var security = dirInfo.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                security.RemoveAccessRule(rule);
            }

            security.AddAccessRule(new FileSystemAccessRule(
                identity,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            dirInfo.SetAccessControl(security);
#else
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                File.SetUnixFileMode(
                    dirInfo.FullName,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
#endif
        }
        catch (UnauthorizedAccessException)
        {
            // In restricted sandboxes ACL updates may be denied; directory still exists.
        }
    }
}
