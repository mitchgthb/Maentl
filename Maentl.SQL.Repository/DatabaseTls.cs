using Npgsql;

namespace Maentl.SQL.Repository
{
    /// <summary>
    /// Connections to the database outside a developer's machine: encrypted, and only to the server whose
    /// certificate has the right name and issuer. Anything less stops the start, since Npgsql's default
    /// (Prefer) silently goes on without encryption.
    /// </summary>
    public static class DatabaseTls
    {
        public static string Require(string connectionString, string setting)
        {
            var parsed = new NpgsqlConnectionStringBuilder(connectionString);
            if (parsed.SslMode != SslMode.VerifyFull)
                throw new InvalidOperationException(
                    $"{setting} must have \"SSL Mode=VerifyFull\" (now {parsed.SslMode}), and \"Root Certificate=<file>\" when the host signs with its own authority.");
            // Tried before TLS when the machine has Kerberos, and would take its place without checking the certificate.
            parsed.GssEncryptionMode = GssEncryptionMode.Disable;
            return parsed.ConnectionString;
        }

        /// <summary>The same for command-line tools, which know no environment: only this machine is exempt.</summary>
        public static string RequireUnlessThisMachine(string connectionString, string setting) =>
            new NpgsqlConnectionStringBuilder(connectionString).Host is "localhost" or "127.0.0.1" or "::1"
                ? connectionString
                : Require(connectionString, setting);
    }
}
