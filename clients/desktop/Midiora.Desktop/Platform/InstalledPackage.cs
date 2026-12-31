using System.Runtime.InteropServices;

namespace Midiora.Desktop.Platform
{
    /// <summary>Whether this is the installed app (an MSIX package) or the program by itself, as while developing.</summary>
    internal static unsafe partial class InstalledPackage
    {
        /// <summary>Windows' name for the installed app, or null when it was not installed.</summary>
        public static string? FamilyName { get; } = Find();

        [LibraryImport("kernel32.dll")]
        private static partial int GetCurrentPackageFamilyName(ref uint length, char* name);

        private static string? Find()
        {
            uint length = 256;
            var name = stackalloc char[256];
            // Anything but 0 means: not installed (15700, APPMODEL_ERROR_NO_PACKAGE). The length includes the closing zero.
            return GetCurrentPackageFamilyName(ref length, name) == 0 && length > 1 ? new string(name, 0, (int)length - 1) : null;
        }
    }
}
