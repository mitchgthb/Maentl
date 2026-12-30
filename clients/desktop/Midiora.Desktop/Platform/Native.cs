using System.Runtime.InteropServices;

// Windows' own libraries from Windows' own folder, never one that lies next to the program or a document.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Midiora.Desktop.Platform
{
    /// <summary>
    /// The few Windows calls capture needs: which window is in front, its title, its process, and
    /// time since the last input. No hooks: nothing sees keystrokes, mouse positions or screen content.
    /// </summary>
    internal static unsafe partial class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct LastInputInfo
        {
            public uint Size;
            public uint Time;
        }

        private const uint ProcessQueryLimitedInformation = 0x1000;

        [LibraryImport("user32.dll")]
        private static partial nint GetForegroundWindow();

        [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
        private static partial int GetWindowTextLength(nint window);

        [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
        private static partial int GetWindowText(nint window, char* text, int max);

        [LibraryImport("user32.dll")]
        private static partial uint GetWindowThreadProcessId(nint window, out uint processId);

        [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial nint FindWindowEx(nint parent, nint after, string className, string? title);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetLastInputInfo(ref LastInputInfo info);

        [LibraryImport("kernel32.dll")]
        private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

        [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool QueryFullProcessImageName(nint process, uint flags, char* name, ref uint size);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CloseHandle(nint handle);

        [LibraryImport("kernel32.dll")]
        private static partial uint SetErrorMode(uint mode);

        /// <summary>No window and no report to Microsoft when this process, or one it starts, breaks down: both can hold what the user works on.</summary>
        public static void NoErrorReports() => SetErrorMode(0x0001 | 0x0002); // SEM_FAILCRITICALERRORS, SEM_NOGPFAULTERRORBOX

        /// <summary>The foreground window's title and process id, or nulls (e.g. on the lock screen).</summary>
        public static (string? Title, uint ProcessId) Foreground()
        {
            var window = GetForegroundWindow();
            if (window == 0) return (null, 0);
            GetWindowThreadProcessId(window, out var processId);
            // Many apps from the Microsoft Store sit in a frame of Windows itself (ApplicationFrameHost). The app
            // is the window inside it; without this they would all have the same name.
            if (FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null) is var inner and not 0)
                GetWindowThreadProcessId(inner, out processId);

            var length = Math.Min(GetWindowTextLength(window), 1024);
            if (length <= 0) return (null, processId);
            var buffer = stackalloc char[length + 1];
            var read = GetWindowText(window, buffer, length + 1);
            return (read > 0 ? new string(buffer, 0, read) : null, processId);
        }

        /// <summary>Executable name without .exe ("EXCEL"), or null when the process cannot be queried.</summary>
        public static string? ProcessName(uint processId)
        {
            if (processId == 0) return null;
            var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (process == 0) return null;
            try
            {
                var buffer = stackalloc char[1024];
                uint size = 1024;
                return QueryFullProcessImageName(process, 0, buffer, ref size)
                    ? Path.GetFileNameWithoutExtension(new string(buffer, 0, (int)size))
                    : null;
            }
            finally
            {
                CloseHandle(process);
            }
        }

        /// <summary>Time since the last keyboard or mouse input in this session.</summary>
        public static TimeSpan Idle()
        {
            var info = new LastInputInfo { Size = (uint)sizeof(LastInputInfo) };
            if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
            return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time));
        }
    }
}
