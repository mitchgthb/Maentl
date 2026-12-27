using System.Security;
using Microsoft.Win32;

namespace Midiora.Desktop.Platform
{
    /// <summary>Where browsers put files by themselves: the user's download folder (also when it was moved) and the temporary folder.</summary>
    internal static class DownloadFolders
    {
        private const string ShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
        private const string Downloads = "{374DE290-123F-4565-9164-39C4925E467B}";

        public static IReadOnlyList<string> All()
        {
            var folders = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Path.GetFullPath(Path.GetTempPath()),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"),
            };
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ShellFolders);
                if (key?.GetValue(Downloads) is string moved) folders.Add(moved); // %USERPROFILE% is filled in by Windows
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
            {
                // The usual folder is still excluded.
            }
            return folders;
        }
    }
}
