using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Midiora.Desktop.Core.Capture;
using Midiora.Desktop.Core.Sync;

namespace Midiora.Desktop.Platform
{
    /// <summary>Samples what is in front of the user, once per poll.</summary>
    public sealed class ForegroundSampler(PrivateWindows privateWindows)
    {
        private readonly uint _ownProcess = (uint)Environment.ProcessId;

        public ForegroundSample Sample()
        {
            var (title, processId, window) = Native.Foreground();
            // Midiora's own windows ("See my data") are not work.
            var app = processId == _ownProcess ? null : Native.ProcessName(processId);
            // The user chose not to have this window recorded: from here on it does not exist.
            if (app is not null && privateWindows.Seen(window, app, offer: !Native.IsShell(window))) (app, title) = (null, null);
            return new ForegroundSample(DateTime.UtcNow, app, title, Native.Idle());
        }
    }

    /// <summary>Windows DPAPI for the current user: only this Windows account on this machine can read the files.</summary>
    public sealed class DpapiProtector : IDataProtector
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Midiora.Desktop.v1");

        public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

        public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
    }

    /// <summary>"Start with Windows": a per-user Run entry (no admin rights needed).</summary>
    public static class Autostart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "Midiora";

        public static bool Enabled
        {
            get
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Name) is string;
            }
            set
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
                else key.DeleteValue(Name, throwOnMissingValue: false);
            }
        }
    }
}
