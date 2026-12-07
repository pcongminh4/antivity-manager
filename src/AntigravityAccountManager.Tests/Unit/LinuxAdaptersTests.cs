using System.Security.Cryptography;
using System.Text;
using AntigravityAccountManager.Infrastructure.Linux;
using Xunit;

namespace AntigravityAccountManager.Tests.Unit;

public sealed class LinuxAdaptersTests : IDisposable
{
    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), $"agy-lin-{Guid.NewGuid():N}"[..22]);

    public LinuxAdaptersTests()
    {
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_rootDir, recursive: true); } catch { }
    }

    [Fact]
    public void LinuxAesGcmSecretProtector_RoundTrip_AndDetectsTampering()
    {
        var protector = new LinuxAesGcmSecretProtector(_rootDir);
        var plaintext = Encoding.UTF8.GetBytes("synthetic-linux-credential-payload-123");

        var protectedBytes = protector.Protect(plaintext);
        Assert.NotEqual(plaintext, protectedBytes);

        var restored = protector.Unprotect(protectedBytes);
        Assert.Equal(plaintext, restored);

        // Flip a byte in ciphertext -> GCM authentication tag must reject tampering
        protectedBytes[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(protectedBytes));
    }

    [Fact]
    public void LinuxSecretToolCredentialStore_SplitsServiceAndAccountCorrectly()
    {
        var (service, account) = LinuxSecretToolCredentialStore.SplitTarget("gemini:antigravity");
        Assert.Equal("gemini", service);
        Assert.Equal("antigravity", account);
    }

    [Fact]
    public void LinuxStorageDiscovery_ReadsVersionFromPackageJson()
    {
        var appDir = Path.Combine(_rootDir, "opt", "Antigravity");
        var resDir = Path.Combine(appDir, "resources", "app");
        Directory.CreateDirectory(resDir);
        var fakeExe = Path.Combine(appDir, "antigravity");
        File.WriteAllText(fakeExe, "");
        File.WriteAllText(Path.Combine(resDir, "package.json"), """{"name":"antigravity","version":"2.38.0"}""");

        var version = LinuxAntigravityStorageDiscovery.DetectLinuxPackageVersion(fakeExe);
        Assert.Equal("2.38.0", version);
    }
}
