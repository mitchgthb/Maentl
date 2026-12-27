using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Maentl.Tests.Integration;

/// <summary>A new self-signed certificate in a temporary .pfx file.</summary>
public sealed class CertificateFile : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"midiora-test-{Guid.NewGuid():N}.pfx");
    public string Password { get; } = Guid.NewGuid().ToString("N");

    public CertificateFile(bool rsa = true)
    {
        using var rsaKey = RSA.Create(2048);
        using var ecKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = rsa
            ? new CertificateRequest("CN=midiora-test", rsaKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : new CertificateRequest("CN=midiora-test", ecKey, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllBytes(Path, certificate.Export(X509ContentType.Pkcs12, Password));
    }

    public void Dispose() => File.Delete(Path);
}
