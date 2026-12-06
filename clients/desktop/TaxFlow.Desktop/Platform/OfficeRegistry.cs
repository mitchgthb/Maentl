using Microsoft.Win32;

namespace TaxFlow.Desktop.Platform
{
    /// <summary>
    /// Reads Office's lists of recently opened files from the user's registry (read only):
    /// HKCU\Software\Microsoft\Office\&lt;version&gt;\&lt;Word|Excel|PowerPoint&gt;\[User MRU\&lt;account&gt;\]File MRU.
    /// </summary>
    internal static class OfficeRegistry
    {
        private static readonly string[] Versions = ["16.0", "15.0"];
        private static readonly string[] Apps = ["Word", "Excel", "PowerPoint"];

        public static IEnumerable<string> RecentFileEntries()
        {
            var entries = new List<string>();
            foreach (var version in Versions)
                foreach (var app in Apps)
                {
                    using var appKey = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Office\{version}\{app}");
                    if (appKey is null) continue;

                    // Microsoft 365: one list per signed-in account under "User MRU"; older Office: "File MRU" directly.
                    using (var direct = appKey.OpenSubKey("File MRU")) Collect(direct, entries);
                    using var accounts = appKey.OpenSubKey("User MRU");
                    foreach (var account in accounts?.GetSubKeyNames() ?? [])
                    {
                        using var list = accounts!.OpenSubKey($@"{account}\File MRU");
                        Collect(list, entries);
                    }
                }
            return entries;
        }

        private static void Collect(RegistryKey? list, List<string> entries)
        {
            if (list is null) return;
            foreach (var name in list.GetValueNames())
                if (name.StartsWith("Item ", StringComparison.Ordinal) && list.GetValue(name) is string value)
                    entries.Add(value);
        }
    }
}
