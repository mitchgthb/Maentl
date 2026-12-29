using System.Net;
using System.Net.Sockets;

namespace Maentl.Auth
{
    /// <summary>
    /// How often a password or code may be tried. A try is counted before it is looked at, so guesses
    /// sent at the same moment count one by one; Identity's own counter misses those. Wrong passwords
    /// count per place first: a stranger who keeps typing them locks themselves out, not the person.
    /// Kept in memory, only for people who exist, and per API instance.
    /// </summary>
    public sealed class GuessLimit(TimeProvider time)
    {
        public const int PasswordsPerPlace = 5;
        /// <summary>From everywhere together: guessing one password from many places ends here.</summary>
        public const int PasswordsPerPerson = 30;
        public const int CodesPerPerson = 5;

        /// <summary>After the last try that counted.</summary>
        public static readonly TimeSpan Wait = TimeSpan.FromMinutes(15);

        private readonly Dictionary<string, (int Used, DateTimeOffset Until)> _tries = [];
        private DateTimeOffset _cleaned;

        public bool TryPassword(Guid user, IPAddress? from) => Take(($"p:{user}:{ClientNetwork.Of(from)}", PasswordsPerPlace), ($"p:{user}", PasswordsPerPerson));

        public void PasswordWasRight(Guid user, IPAddress? from) => Forget($"p:{user}:{ClientNetwork.Of(from)}", $"p:{user}");

        /// <summary>Codes count for the person wherever they are typed: whoever gets this far has the password or a session.</summary>
        public bool TryCode(Guid user) => Take(($"c:{user}", CodesPerPerson));

        public void CodeWasRight(Guid user) => Forget($"c:{user}");

        /// <summary>All of them or none: a try that is refused in one place does not use up the other.</summary>
        private bool Take(params ReadOnlySpan<(string Key, int Limit)> counters)
        {
            var now = time.GetUtcNow();
            lock (_tries)
            {
                if (now - _cleaned > TimeSpan.FromMinutes(1))
                {
                    foreach (var old in _tries.Where(t => t.Value.Until <= now).Select(t => t.Key).ToList()) _tries.Remove(old);
                    _cleaned = now;
                }
                foreach (var (key, limit) in counters)
                    if (_tries.TryGetValue(key, out var t) && t.Until > now && t.Used >= limit) return false;
                foreach (var (key, _) in counters)
                    _tries[key] = (_tries.TryGetValue(key, out var t) && t.Until > now ? t.Used + 1 : 1, now + Wait);
                return true;
            }
        }

        private void Forget(params ReadOnlySpan<string> keys)
        {
            lock (_tries)
                foreach (var key in keys) _tries.Remove(key);
        }
    }

    /// <summary>
    /// Which connection a request comes from. An IPv4 address stands for itself, also when written as IPv6.
    /// Of an IPv6 address only the first 56 bits count: whoever has one has at least 2^72 of them.
    /// </summary>
    public static class ClientNetwork
    {
        public static string Of(IPAddress? address)
        {
            if (address is null) return "unknown";
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            return address.AddressFamily == AddressFamily.InterNetworkV6
                ? Convert.ToHexStringLower(address.GetAddressBytes().AsSpan(0, 7)) + "/56"
                : address.ToString();
        }
    }
}
