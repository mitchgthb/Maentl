using System.Drawing;
using Microsoft.Extensions.Configuration;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Sync;
using static Midiora.Desktop.Core.Texts;

namespace Midiora.Desktop.UI
{
    /// <summary>
    /// Pairing: the user creates a one-time code in the web app (Devices → Pair a device) and types
    /// it here. No password or MFA code is ever entered in the tray app.
    /// </summary>
    public sealed class PairForm : Form
    {
        private readonly MidioraApiClient _api;
        private readonly AgentState _state;
        private readonly TextBox _server = new() { Width = 320 };
        private readonly TextBox _code = new() { Width = 160, CharacterCasing = CharacterCasing.Upper, MaxLength = 12 };
        private readonly TextBox _name = new() { Width = 320, MaxLength = 100 };
        private readonly Label _error = new() { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(420, 0) };
        private readonly Button _pair = new() { Text = Tr("Pair"), AutoSize = true };

        public PairForm(MidioraApiClient api, AgentState state, IConfiguration config)
        {
            _api = api;
            _state = state;

            Text = Tr("Pair this computer with Midiora");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(16);
            Font = new Font("Segoe UI", 9.5f);

            _server.Text = config["Server:DefaultAddress"] ?? "";
            _name.Text = Environment.MachineName;

            var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            layout.Controls.Add(new Label
            {
                Text = Tr("In Midiora, open Devices → Pair a device, and type the code it shows.\nThe code has no 0, O, 1 or I. It works once, for 10 minutes."),
                AutoSize = true,
                MaximumSize = new Size(440, 0),
                Margin = new Padding(0, 0, 0, 12),
            }, 0, 0);
            layout.SetColumnSpan(layout.GetControlFromPosition(0, 0)!, 2);
            AddRow(layout, 1, Tr("Pairing code"), _code);
            AddRow(layout, 2, Tr("This computer"), _name);
            AddRow(layout, 3, Tr("Midiora address"), _server);
            layout.Controls.Add(_error, 0, 4);
            layout.SetColumnSpan(_error, 2);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
            var cancel = new Button { Text = Tr("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
            buttons.Controls.AddRange([cancel, _pair]);
            layout.Controls.Add(buttons, 0, 5);
            layout.SetColumnSpan(buttons, 2);

            Controls.Add(layout);
            Look.Apply(this);
            Look.Apply(_pair, main: true);
            Look.Apply(cancel);
            AcceptButton = _pair;
            CancelButton = cancel;
            _pair.Click += async (_, _) => await PairAsync();
        }

        private static void AddRow(TableLayoutPanel layout, int row, string label, Control control)
        {
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) }, 0, row);
            layout.Controls.Add(control, 1, row);
        }

        private async Task PairAsync()
        {
            _error.Text = "";
            Uri server;
            try { server = MidioraApiClient.ValidateServer(_server.Text); }
            catch (ArgumentException e) { _error.Text = Tr(e.Message); return; }

            var code = _code.Text.Trim();
            var name = _name.Text.Trim();
            if (code.Length < 8 || name.Length == 0) { _error.Text = Tr("Fill in the pairing code and a name for this computer."); return; }

            _pair.Enabled = false;
            UseWaitCursor = true;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var enrolled = await _api.EnrolAsync(server, code, name, timeout.Token);
                var device = new DeviceCredential(server, enrolled.TenantId, enrolled.DeviceId, enrolled.DeviceSecret, enrolled.UserEmail, name);
                await _api.GetSessionAsync(device, timeout.Token); // proves the credential works before saving it
                _state.Paired(device);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                _error.Text = Tr("Cannot reach Midiora at {0}. Check the address and your connection.", server);
            }
            catch (Exception e)
            {
                _error.Text = Tr(e.Message);
            }
            finally
            {
                _pair.Enabled = true;
                UseWaitCursor = false;
            }
        }
    }
}
