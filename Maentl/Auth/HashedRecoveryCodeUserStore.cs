using System.Security.Cryptography;
using System.Text;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace Maentl.Auth
{
    /// <summary>
    /// The standard Identity user store keeps MFA recovery codes in plain text. This one keeps only
    /// SHA-256 hashes, so a database leak does not hand out working second factors. Codes stored in
    /// plain text by the standard store keep working once and are re-saved as hashes on first use.
    /// </summary>
    public sealed class HashedRecoveryCodeUserStore(MaentlDbContext context, IdentityErrorDescriber? describer = null)
        : UserStore<AppUser, IdentityRole<Guid>, MaentlDbContext, Guid>(context, describer)
    {
        // The same token row the standard store uses.
        private const string Provider = "[AspNetUserStore]";
        private const string TokenName = "RecoveryCodes";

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
