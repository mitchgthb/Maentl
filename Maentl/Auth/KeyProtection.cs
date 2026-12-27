using System.Security.Cryptography.X509Certificates;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Maentl.Auth
{
    /// <summary>
    /// The keys behind the session cookie, invitations and authenticator secrets are kept in the database,
    /// shared by all instances, but encrypted with a certificate that is not in it
    /// (DataProtection:Certificate). A copy of the database alone opens none of them.
    /// </summary>
    public static class KeyProtection
    {
        public const string CertificateSection = "DataProtection:Certificate";

        /// <summary>Earlier certificates (0, 1, ...): they still open the keys made in their time, and encrypt nothing new.</summary>
        public const string PreviousSection = "DataProtection:PreviousCertificates";

        public static void AddKeyProtection(this IServiceCollection services, IWebHostEnvironment env, IConfiguration config)
        {
            var keys = services.AddDataProtection()
                .SetApplicationName("maentl")
                .PersistKeysToDbContext<MaentlDbContext>();

            // On a developer's machine the certificate is optional: that database holds made-up data only.
            if (OpenIddictSetup.IsLocal(env) && string.IsNullOrWhiteSpace(config[$"{CertificateSection}:Path"])) return;

            keys.ProtectKeysWithCertificate(Load(config, CertificateSection));
            var previous = config.GetSection(PreviousSection).GetChildren().Select(c => Load(config, c.Path)).ToArray();
            if (previous.Length > 0) keys.UnprotectKeysWithAnyCertificate(previous);
        }

        /// <summary>Outside development: does not start on a database that holds a readable key.</summary>
        public static async Task RequireEncryptedKeysAsync(MaentlDbContext db, CancellationToken ct = default)
        {
            var readable = await db.DataProtectionKeys.AsNoTracking()
                .Where(k => k.Xml != null && k.Xml.Contains("<key ") && !k.Xml.Contains("<encryptedSecret"))
                .Select(k => k.Id).ToListAsync(ct);
            if (readable.Count > 0)
                throw new InvalidOperationException(
                    $"DataProtectionKeys holds keys that are not encrypted (rows {string.Join(", ", readable)}). They may have been read: treat them as leaked and remove them. " +
                    "Everyone signs in again, and authenticator apps set up with those keys must be set up again.");
        }

        private static X509Certificate2 Load(IConfiguration config, string section)
        {
            var certificate = OpenIddictSetup.LoadCertificate(config, section);
            using var key = certificate.GetRSAPrivateKey();
            return key is not null ? certificate
                : throw new InvalidOperationException($"{section}: the certificate needs an RSA private key (a .pfx file that holds both).");
        }
    }
}
