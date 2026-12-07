using System.Security.Cryptography;
using AntigravityAccountManager.Core.Switching;
using AntigravityAccountManager.Infrastructure.Security;

namespace AntigravityAccountManager.Infrastructure.Linux;

/// <summary>
/// Standard NIST AES-256-GCM protector for Linux (and non-Windows) backup credentials at rest.
/// Format: [1 byte version=1][12 bytes random nonce][16 bytes GCM tag][N bytes ciphertext].
/// Master key (32 bytes) is stored per-user with POSIX 0600 permissions inside a 0700 directory.
/// </summary>
public sealed class LinuxAesGcmSecretProtector : ISecretProtector
{
    private const byte FormatVersion = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;

    private readonly string _keyFilePath;

    public LinuxAesGcmSecretProtector(string keyDirectory)
    {
        WindowsDirectoryAcl.EnsureRestrictedDirectory(keyDirectory);
        _keyFilePath = Path.Combine(keyDirectory, ".master.key");
    }

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (plaintext.Length == 0)
        {
            return [];
        }

        var key = LoadOrCreateKey();
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[TagSize];

            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);

            var output = new byte[1 + NonceSize + TagSize + ciphertext.Length];
            output[0] = FormatVersion;
            Buffer.BlockCopy(nonce, 0, output, 1, NonceSize);
            Buffer.BlockCopy(tag, 0, output, 1 + NonceSize, TagSize);
            Buffer.BlockCopy(ciphertext, 0, output, 1 + NonceSize + TagSize, ciphertext.Length);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public byte[] Unprotect(byte[] protectedBytes)
    {
        ArgumentNullException.ThrowIfNull(protectedBytes);
        if (protectedBytes.Length == 0)
        {
            return [];
        }

        if (protectedBytes.Length < 1 + NonceSize + TagSize || protectedBytes[0] != FormatVersion)
        {
            throw new CryptographicException("Protected credential payload has an invalid format or version.");
        }

        var key = LoadOrCreateKey();
        try
        {
            var nonce = protectedBytes.AsSpan(1, NonceSize);
            var tag = protectedBytes.AsSpan(1 + NonceSize, TagSize);
            var ciphertext = protectedBytes.AsSpan(1 + NonceSize + TagSize);
            var plaintext = new byte[ciphertext.Length];

            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private byte[] LoadOrCreateKey()
    {
        if (File.Exists(_keyFilePath))
        {
            var existing = File.ReadAllBytes(_keyFilePath);
            if (existing.Length != KeySize)
            {
                throw new CryptographicException("Local master key file is corrupted.");
            }
            return existing;
        }

        var key = RandomNumberGenerator.GetBytes(KeySize);
        File.WriteAllBytes(_keyFilePath, key);
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            File.SetUnixFileMode(_keyFilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return key;
    }
}
