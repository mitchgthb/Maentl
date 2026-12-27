using System.Security;
using Microsoft.Win32;

namespace Midiora.Desktop.Platform
{
    /// <summary>
    /// The browsers registered with Windows ("Default apps"), read only. They come on top of the
    /// built-in list, so a less known browser is recognised as one too.
    /// </summary>
    internal static class InstalledBrowsers
    {
        private const string Clients = @"Software\Clients\StartMenuInternet";

        public static IReadOnlyList<string> ProcessNames()
        {
            var names = new List<string>();
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    try
                    {
                        using var root = RegistryKey.OpenBaseKey(hive, view);
                        using var clients = root.OpenSubKey(Clients);
                        foreach (var client in clients?.GetSubKeyNames() ?? [])
                        {
                            using var command = clients!.OpenSubKey($@"{client}\shell\open\command");
                            if (ProcessName(command?.GetValue(null) as string) is { } name) names.Add(name);
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
                    {
                        // Not readable on this computer: the built-in list still applies.
                    }
            return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>"C:\Program Files\X\x.exe" (quoted or not, with or without arguments) → "x".</summary>
        private static string? ProcessName(string? command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            var end = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (end <= 0) return null;
            var name = Path.GetFileName(command[..end].Trim().Trim('"'));
            return name.Length == 0 ? null : name;
        }
    }
}
