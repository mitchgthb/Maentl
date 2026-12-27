using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Maentl.Auth
{
    /// <summary>
    /// Authenticator codes that work once (RFC 6238, section 5.2). Identity accepts a code for as long as
    /// it is valid, a few minutes, so whoever saw it typed could use it again. Identity still decides
    /// whether a code is right; this finds the half minute it belongs to and accepts only a later one
    /// than last time. Covers sign-in, MFA setup and step-up: they all ask this provider.
    /// </summary>
    public sealed class SingleUseAuthenticatorProvider(MaentlDbContext db, ILogger<SingleUseAuthenticatorProvider> log) : AuthenticatorTokenProvider<AppUser>
    {
        // One more than the two either way Identity allows, in case the half minute changes in between.
        private const int Steps = 3;

        /// <summary>
        /// Whether the person has an authenticator. A secret that does not open (wrong certificate, damaged
        /// row) counts as having one: the second factor stays required, and a recovery code can give it.
        /// </summary>
        public override async Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<AppUser> manager, AppUser user)
        {
            try
            {
                return await base.CanGenerateTwoFactorTokenAsync(manager, user);
            }
            catch (CryptographicException)
            {
                return true;
            }
        }

        public override async Task<bool> ValidateAsync(string purpose, string token, UserManager<AppUser> manager, AppUser user)
        {
            try
            {
                return await ValidateOnceAsync(purpose, token, manager, user);
            }
            catch (CryptographicException e)
            {
                log.LogError(e, "The authenticator secret of user {UserId} does not open; is the right DataProtection:Certificate configured?", user.Id);
                return false;
            }
        }

        private async Task<bool> ValidateOnceAsync(string purpose, string token, UserManager<AppUser> manager, AppUser user)
        {
            if (!await base.ValidateAsync(purpose, token, manager, user)) return false;
            if (await manager.GetAuthenticatorKeyAsync(user) is not { } key || StepOf(key, token) is not { } step) return false;

            // One statement, so of two requests with the same code only one gets through.
            return await db.Users.Where(u => u.Id == user.Id && (u.LastCodeStep == null || u.LastCodeStep < step))
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastCodeStep, step)) == 1;
        }

        /// <summary>The latest half minute this code belongs to.</summary>
        private static long? StepOf(string key, string token)
        {
            if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var code)) return null;
            var secret = FromBase32(key);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
            Span<byte> counter = stackalloc byte[8], hash = stackalloc byte[20];
            for (var step = now + Steps; step >= now - Steps; step--)
            {
                BinaryPrimitives.WriteInt64BigEndian(counter, step);
                HMACSHA1.HashData(secret, counter, hash); // what authenticator apps use
                var value = BinaryPrimitives.ReadInt32BigEndian(hash[(hash[19] & 0x0F)..]) & 0x7FFFFFFF;
                if (value % 1_000_000 == code) return step;
            }
            return null;
        }

        private static byte[] FromBase32(string key)
        {
            var bytes = new List<byte>(20);
            int bits = 0, value = 0;
            foreach (var c in key.TrimEnd('='))
            {
                value = ((value << 5) | "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(char.ToUpperInvariant(c))) & 0xFFF;
                if ((bits += 5) < 8) continue;
                bits -= 8;
                bytes.Add((byte)(value >> bits));
            }
            return [.. bytes];
        }
    }
}
