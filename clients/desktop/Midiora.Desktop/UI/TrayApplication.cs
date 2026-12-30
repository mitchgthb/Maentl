using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using Microsoft.Extensions.DependencyInjection;
using Midiora.Desktop.Core;
using Midiora.Desktop.Platform;
using Midiora.Desktop.Services;

namespace Midiora.Desktop.UI
{
    /// <summary>
    /// The tray icon and its menu. Always shows what Midiora is doing (tracking, paused, offline,
    /// not paired) and gives the user pause, "See my data" and unpair at any time.
    /// </summary>
    public sealed class TrayApplication : ApplicationContext
    {
        private readonly IServiceProvider _services;
        private readonly AgentState _state;
        private readonly SyncService _sync;
        private readonly NotifyIcon _icon;
        private readonly Control _ui = new();
        private readonly ToolStripMenuItem _header = new() { Enabled = false };
        private readonly ToolStripMenuItem _detail = new() { Enabled = false };
        private readonly ToolStripMenuItem _pause = new("Pause");
        private readonly ToolStripMenuItem _resume = new("Resume tracking");
        private readonly ToolStripMenuItem _myData = new("See my data…");
        private readonly ToolStripMenuItem _open = new("Open Midiora");
        private readonly ToolStripMenuItem _pair = new("Pair this computer…");
        private readonly ToolStripMenuItem _unpair = new("Unpair this computer…");
        private readonly ToolStripMenuItem _autostart = new("Start with Windows") { CheckOnClick = true };
        private Icon? _currentIcon;
        private AgentStatus? _lastStatus;

        public TrayApplication(IServiceProvider services, AgentState state, SyncService sync)
        {
            _services = services;
            _state = state;
            _sync = sync;
            _ui.CreateControl(); // a handle to marshal background events onto the UI thread

            _pause.DropDownItems.Add("15 minutes", null, (_, _) => _state.Pause(TimeSpan.FromMinutes(15)));
            _pause.DropDownItems.Add("1 hour", null, (_, _) => _state.Pause(TimeSpan.FromHours(1)));
            _pause.DropDownItems.Add("Until I resume", null, (_, _) => _state.Pause(null));
            _resume.Click += (_, _) => _state.Resume();
            _myData.Click += (_, _) => ShowMyData();
            _open.Click += (_, _) => OpenWebApp();
            _pair.Click += (_, _) => ShowPairing();
            _unpair.Click += (_, _) => Unpair();
            _autostart.Checked = SafeAutostart();
            _autostart.CheckedChanged += (_, _) => Autostart.Enabled = _autostart.Checked;

            var menu = new ContextMenuStrip();
            menu.Items.AddRange([
                _header, _detail, new ToolStripSeparator(),
                _pause, _resume, _myData, _open, new ToolStripSeparator(),
                _pair, _unpair, _autostart, new ToolStripSeparator(),
                new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()),
            ]);
            menu.Opening += (_, _) => Refresh();

            _icon = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
            _icon.DoubleClick += (_, _) => { if (_state.Device is null) ShowPairing(); else ShowMyData(); };

            _state.Changed += () => _ui.BeginInvoke(Refresh);
            Refresh();

            if (_state.Device is null)
                _ui.BeginInvoke(ShowPairing);
        }

        private void Refresh()
        {
            var status = _state.Status;
            var device = _state.Device;

            _header.Text = device is null ? "Midiora: not paired" : $"Midiora: {device.UserEmail}";
            _detail.Text = status switch
            {
                AgentStatus.NotPaired => "Pair this computer to start",
                AgentStatus.Paused => (_state.IsPausedInWeb ? "Paused in Midiora (My data)" : "Paused") + (_state.PausedUntil is { } until ? $" until {until:HH:mm}" : ""),
                AgentStatus.Offline => $"Offline · {_state.Pending} waiting",
                _ => _state.LastSync is { } at ? $"Tracking · sent {at:HH:mm} · {_state.Pending} waiting" : $"Tracking · {_state.Pending} waiting",
            };
            _pause.Visible = status is AgentStatus.Tracking or AgentStatus.Offline;
            _resume.Visible = status == AgentStatus.Paused && !_state.IsPausedInWeb;
            _myData.Enabled = device is not null;
            _open.Enabled = device is not null;
            _pair.Visible = device is null;
            _unpair.Visible = device is not null;

            // Tooltips are limited to 63 characters.
            var tip = $"Midiora · {_detail.Text}";
            _icon.Text = tip.Length <= 63 ? tip : tip[..63];

            if (status != _lastStatus)
            {
                _lastStatus = status;
                var old = _currentIcon;
                _currentIcon = DrawIcon(status);
                _icon.Icon = _currentIcon;
                old?.Dispose();
            }

            if (_state.LastMessage is { } message && device is null)
                _icon.ShowBalloonTip(10_000, "Midiora", message, ToolTipIcon.Warning);
        }

        private void ShowPairing()
        {
            if (_state.Device is not null) return;
            using var form = _services.GetRequiredService<PairForm>();
            if (form.ShowDialog() == DialogResult.OK && _state.Device is { } device)
            {
                _icon.ShowBalloonTip(5_000, "Midiora", $"Paired as {device.UserEmail}. Tracking has started.", ToolTipIcon.Info);
                _sync.SyncNow();
            }
        }

        private void ShowMyData()
        {
            if (_state.Device is null) return;
            using var form = _services.GetRequiredService<MyDataForm>();
            form.ShowDialog();
        }

        private void Unpair()
        {
            var answer = MessageBox.Show(
                "Unpair this computer? Midiora stops tracking and removes everything it kept on this computer, including activity not sent yet.",
                "Midiora", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.OK) _state.Unpaired(null);
        }

        private void OpenWebApp()
        {
            if (_state.Device is { } device)
                Process.Start(new ProcessStartInfo(device.Server.ToString()) { UseShellExecute = true });
        }

        private static bool SafeAutostart()
        {
            try { return Autostart.Enabled; } catch { return false; }
        }

        // A small round icon whose colour tells the status at a glance.
        private static Icon DrawIcon(AgentStatus status)
        {
            var color = status switch
            {
                AgentStatus.Tracking => Color.FromArgb(22, 163, 74),
                AgentStatus.Paused => Color.FromArgb(234, 179, 8),
                AgentStatus.Offline => Color.FromArgb(100, 116, 139),
                _ => Color.FromArgb(220, 38, 38),
            };
            using var bitmap = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var fill = new SolidBrush(color);
                g.FillEllipse(fill, 1, 1, 30, 30);
                using var font = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
                TextRenderer.DrawText(g, "T", font, new Rectangle(0, 0, 32, 32), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            var handle = bitmap.GetHicon();
            try { return (Icon)Icon.FromHandle(handle).Clone(); }
            finally { DestroyIcon(handle); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool DestroyIcon(nint handle);

        protected override void ExitThreadCore()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _currentIcon?.Dispose();
            _ui.Dispose();
            base.ExitThreadCore();
        }
    }
}
