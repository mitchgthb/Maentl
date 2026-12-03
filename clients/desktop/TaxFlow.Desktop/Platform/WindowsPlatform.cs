using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using TaxFlow.Desktop.Core.Capture;
using TaxFlow.Desktop.Core.Sync;

namespace TaxFlow.Desktop.Platform
{
    /// <summary>Samples what is in front of the user, once per poll.</summary>
    public sealed class ForegroundSampler
    {
        private readonly uint _ownProcess = (uint)Environment.ProcessId;

        public ForegroundSample Sample()
        {
            var (title, processId) = Native.Foreground();
            // TaxFlow's own windows ("See my data") are not work.
            var app = processId == _ownProcess ? null : Native.ProcessName(processId);
            return new ForegroundSample(DateTime.UtcNow, app, title, Native.Idle());
        }
    }

    /// <summary>Windows DPAPI for the current user: only this Windows account on this machine can read the files.</summary>
    public sealed class DpapiProtector : IDataProtector
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TaxFlow.Desktop.v1");

        public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

        public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
    }

    /// <summary>"Start with Windows": a per-user Run entry (no admin rights needed).</summary>
    public static class Autostart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "TaxFlow";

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
