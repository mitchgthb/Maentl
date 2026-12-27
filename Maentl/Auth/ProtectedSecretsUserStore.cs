using System.Security.Cryptography;
using System.Text;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace Maentl.Auth
{
    /// <summary>
    /// The standard Identity user store keeps the second factors in plain text. This one does not, so a
    /// database leak does not hand out working ones:
    /// - Recovery codes: only SHA-256 hashes. Codes stored in plain text by the standard store keep
    ///   working once and are re-saved as hashes on first use.
    /// - Authenticator secrets: encrypted (KeyProtection), each for one person, so a value copied to
    ///   someone else's row does not open. One that does not open is an error, never "no authenticator".
    /// </summary>
    public sealed class ProtectedSecretsUserStore(MaentlDbContext context, IDataProtectionProvider protection, IdentityErrorDescriber? describer = null)
        : UserStore<AppUser, IdentityRole<Guid>, MaentlDbContext, Guid>(context, describer)
    {
        // The same token row the standard store uses.
        private const string Provider = "[AspNetUserStore]";
        private const string TokenName = "RecoveryCodes";

        private IDataProtector ProtectorFor(AppUser user) =>
            protection.CreateProtector("Maentl.AuthenticatorSecret", user.Id.ToString());

        public override Task SetAuthenticatorKeyAsync(AppUser user, string key, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(user);
            return base.SetAuthenticatorKeyAsync(user, ProtectorFor(user).Protect(key), cancellationToken);
        }

        public override async Task<string?> GetAuthenticatorKeyAsync(AppUser user, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(user);
            return await base.GetAuthenticatorKeyAsync(user, cancellationToken) is { } stored ? ProtectorFor(user).Unprotect(stored) : null;
        }

        public override Task ReplaceCodesAsync(AppUser user, IEnumerable<string> recoveryCodes, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(user);
            ArgumentNullException.ThrowIfNull(recoveryCodes);
            return SetTokenAsync(user, Provider, TokenName, string.Join(";", recoveryCodes.Select(Hash)), cancellationToken);
        }

        public override async Task<bool> RedeemCodeAsync(AppUser user, string code, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(user);
            ArgumentNullException.ThrowIfNull(code);

            var stored = await StoredAsync(user, cancellationToken);
            var hash = Hash(code);

            // Compare every entry in constant time; plain-text entries are hashed first.
            var match = -1;
            for (var i = 0; i < stored.Count; i++)
            {
                var entryHash = IsHash(stored[i]) ? stored[i] : Hash(stored[i]);
                if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(entryHash), Encoding.ASCII.GetBytes(hash)))
                    match = i;
            }
            if (match < 0) return false;

            stored.RemoveAt(match);
            await SetTokenAsync(user, Provider, TokenName,
                string.Join(";", stored.Select(s => IsHash(s) ? s : Hash(s))), cancellationToken);
            return true;
        }

        public override async Task<int> CountCodesAsync(AppUser user, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(user);
            return (await StoredAsync(user, cancellationToken)).Count;
        }

        private async Task<List<string>> StoredAsync(AppUser user, CancellationToken cancellationToken) =>
            ((await GetTokenAsync(user, Provider, TokenName, cancellationToken)) ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();

        private static bool IsHash(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

        private static string Hash(string code) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant())));
    }
}
