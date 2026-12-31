using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Capture;
using Midiora.Desktop.Platform;
using Midiora.Desktop.Services;
using static Midiora.Desktop.Core.Texts;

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
        private readonly PrivateWindows _windows;
        private readonly CaptureOptions _options;
        private readonly NotifyIcon _icon;
        private readonly Control _ui = new();
        private readonly ToolStripMenuItem _header = new() { Enabled = false };
        private readonly ToolStripMenuItem _detail = new() { Enabled = false };
        private readonly ToolStripMenuItem _pause = new(Tr("Pause"));
        private readonly ToolStripMenuItem _resume = new(Tr("Resume tracking"));
        private readonly ToolStripMenuItem _private = new(Tr("Don't record a window"));
        private readonly ToolStripMenuItem _myData = new(Tr("See my data…"));
        private readonly ToolStripMenuItem _open = new(Tr("Open Midiora"));
        private readonly ToolStripMenuItem _pair = new(Tr("Pair this computer…"));
        private readonly ToolStripMenuItem _unpair = new(Tr("Unpair this computer…"));
        private readonly ToolStripMenuItem _autostart = new(Tr("Start with Windows")) { CheckOnClick = true };
        private Icon? _currentIcon;
        private AgentStatus? _lastStatus;

        public TrayApplication(IServiceProvider services, AgentState state, SyncService sync, PrivateWindows windows, IOptions<CaptureOptions> options)
        {
            _services = services;
            _state = state;
            _sync = sync;
            _windows = windows;
            _options = options.Value;
            _ui.CreateControl(); // a handle to marshal background events onto the UI thread

            _pause.DropDownItems.Add(Tr("15 minutes"), null, (_, _) => _state.Pause(TimeSpan.FromMinutes(15)));
            _pause.DropDownItems.Add(Tr("1 hour"), null, (_, _) => _state.Pause(TimeSpan.FromHours(1)));
            _pause.DropDownItems.Add(Tr("Until I resume"), null, (_, _) => _state.Pause(null));
            _resume.Click += (_, _) => _state.Resume();
            _myData.Click += (_, _) => ShowMyData();
            _open.Click += (_, _) => OpenWebApp();
            _pair.Click += (_, _) => ShowPairing();
            _unpair.Click += (_, _) => Unpair();
            if (InstalledPackage.FamilyName is not null)
            {
                // Then Windows starts it (the installer's manifest), and the switch is in Windows' own settings.
                _autostart.Text = Tr("Start with Windows…");
                _autostart.CheckOnClick = false;
                _autostart.Click += (_, _) => Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
            }
            else
            {
                _autostart.Checked = SafeAutostart();
                _autostart.CheckedChanged += (_, _) => Autostart.Enabled = _autostart.Checked;
            }

            var menu = new ContextMenuStrip();
            menu.Items.AddRange([
                _header, _detail, new ToolStripSeparator(),
                _pause, _resume, _private, _myData, _open, new ToolStripSeparator(),
                _pair, _unpair, _autostart, new ToolStripSeparator(),
                new ToolStripMenuItem(Tr("Exit"), null, (_, _) => ExitThread()),
            ]);
            menu.Opening += (_, _) => { Refresh(); ListWindows(); };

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

            _header.Text = device is null ? Tr("Midiora: not paired") : $"Midiora: {device.UserEmail}";
            _detail.Text = status switch
            {
                AgentStatus.NotPaired => Tr("Pair this computer to start"),
                AgentStatus.Paused => (_state.IsPausedInWeb, _state.PausedUntil) switch
                {
                    (true, { } until) => Tr("Paused in Midiora (My data) until {0}", $"{until:HH:mm}"),
                    (true, null) => Tr("Paused in Midiora (My data)"),
                    (false, { } until) => Tr("Paused until {0}", $"{until:HH:mm}"),
                    _ => Tr("Paused"),
                },
                AgentStatus.Offline => Tr("Offline · {0} waiting", _state.Pending),
                _ => _state.LastSync is { } at ? Tr("Tracking · sent {0} · {1} waiting", $"{at:HH:mm}", _state.Pending) : Tr("Tracking · {0} waiting", _state.Pending),
            };
            if (device is not null && _windows.Count is > 0 and var hidden) _detail.Text += hidden == 1 ? Tr(" · 1 window not recorded") : Tr(" · {0} windows not recorded", hidden);
            _private.Visible = device is not null;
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
                _icon.ShowBalloonTip(10_000, "Midiora", Tr(message), ToolTipIcon.Warning);
        }

        /// <summary>The windows used last, by the title they have now. A tick: not recorded, until it is taken off or the window closes.</summary>
        private void ListWindows()
        {
            foreach (var old in _private.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose(); // also takes it out of the menu
            foreach (var (window, app, isPrivate) in _windows.List())
            {
                var title = Redactor.OneLine(Native.Title(window.Handle) ?? "", 60);
                var item = new ToolStripMenuItem((title.Length > 0 ? $"{title} ({app})" : app).Replace("&", "&&")) { Checked = isPrivate };
                item.Click += (_, _) => SetPrivate(window, app, !isPrivate);
                _private.DropDownItems.Add(item);
            }
            _private.DropDownItems.Add(new ToolStripMenuItem(_private.DropDownItems.Count == 0 ? Tr("No windows yet") : Tr("Ticked: not recorded until you close it")) { Enabled = false });
        }

        private void SetPrivate(WindowId window, string app, bool isPrivate)
        {
            _windows.Set(window, isPrivate);
            Refresh();
            if (isPrivate && _options.IsBrowser(app))
                _icon.ShowBalloonTip(10_000, "Midiora", Tr("This app no longer records that browser window. The Midiora browser extension still does. To stop both, open a private (incognito) window and tick that one here."), ToolTipIcon.Info);
        }

        private void ShowPairing()
        {
            if (_state.Device is not null) return;
            using var form = _services.GetRequiredService<PairForm>();
            if (form.ShowDialog() == DialogResult.OK && _state.Device is { } device)
            {
                _icon.ShowBalloonTip(5_000, "Midiora", Tr("Paired as {0}. Tracking has started.", device.UserEmail), ToolTipIcon.Info);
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
                Tr("Unpair this computer? Midiora stops tracking and removes everything it kept on this computer, including activity not sent yet."),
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
                TextRenderer.DrawText(g, "M", font, new Rectangle(0, 0, 32, 32), Color.White,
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
