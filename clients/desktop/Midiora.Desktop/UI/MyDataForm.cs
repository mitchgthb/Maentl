using System.Drawing;
using DTO;
using Microsoft.Extensions.Options;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Sync;
using static Midiora.Desktop.Core.Texts;

namespace Midiora.Desktop.UI
{
    /// <summary>
    /// "See my data": everything captured today on this computer, exactly as it is (or will be)
    /// sent, including the identifiers found in documents. Blocks not sent yet can be removed.
    /// </summary>
    public sealed class MyDataForm : Form
    {
        private readonly LocalStore _store;
        private readonly ListView _list = new()
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, MultiSelect = true,
        };
        private readonly Button _remove = new() { Text = Tr("Remove selected (not sent yet)"), AutoSize = true, Enabled = false };

        /// <summary>A line in the list. Waiting: not sent yet, so it can still be removed.</summary>
        private sealed record Block(ActivityRequest Activity, bool Waiting);

        public MyDataForm(LocalStore store, IOptions<CaptureOptions> options)
        {
            _store = store;
            Text = Tr("Midiora: my data today");
            Size = LogicalToDeviceUnits(new Size(1100, 600));
            MinimumSize = LogicalToDeviceUnits(new Size(760, 320));
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);

            var intro = new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = LogicalToDeviceUnits(store.ExcludedApps.Count > 0 ? 112 : 80), AutoEllipsis = true, Padding = new Padding(LogicalToDeviceUnits(12)),
                Text = Tr("Midiora records the app and window in front of you (for a browser only the app and the time, or a PDF file from this computer or the network), the document path, {0}. It never records keystrokes, screenshots or document text. Only you see this list; your time entries are made from it after you confirm them.",
                           options.Value.DocumentPages > 0 && store.ReadsDocuments
                               ? Tr("and identifiers it finds in the first pages of open documents (client number, KvK, VAT number, e-mail domain)")
                               : Tr("and identifiers in those names (client number, KvK, VAT number, e-mail domain); it does not open your documents")) +
                       (store.ExcludedApps.Count > 0 ? "\n" + Tr("Your firm never records: {0}.", string.Join(", ", store.ExcludedApps)) : ""),
                UseMnemonic = false,
            };

            foreach (var name in new[] { Tr("Time"), Tr("Length"), Tr("App"), Tr("Window"), Tr("Document"), Tr("Found"), Tr("Status") })
                _list.Columns.Add(name);
            _list.ClientSizeChanged += (_, _) => FitColumns();
            _list.SelectedIndexChanged += (_, _) =>
                _remove.Enabled = _list.SelectedItems.Cast<ListViewItem>().Any(i => i.Tag is Block { Waiting: true });

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var close = new Button { Text = Tr("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
            var refresh = new Button { Text = Tr("Refresh"), AutoSize = true };
            refresh.Click += (_, _) => Fill();
            _remove.Click += (_, _) => RemoveSelected();
            bottom.Controls.AddRange([close, refresh, _remove]);

            Look.Apply(this);
            Look.Apply(_list);
            foreach (var button in new[] { close, refresh, _remove }) Look.Apply(button);

            Controls.Add(_list);
            Controls.Add(bottom);
            Controls.Add(intro);
            CancelButton = close;
            Fill();
            FitColumns();
        }

        /// <summary>The columns fill the window: the short ones as wide as their text, the rest shared by the long ones.</summary>
        private void FitColumns()
        {
            int[] widths = [75, 75, 110, 0, 0, 0, 80];
            var rest = _list.ClientSize.Width - widths.Sum(LogicalToDeviceUnits);
            (widths[3], widths[4]) = (rest * 42 / 100, rest * 33 / 100);
            widths[5] = rest - widths[3] - widths[4];
            for (var i = 0; i < widths.Length; i++)
            {
                var width = i is 3 or 4 or 5 ? Math.Max(0, widths[i]) : LogicalToDeviceUnits(widths[i]);
                if (_list.Columns[i].Width != width) _list.Columns[i].Width = width;
            }
        }

        private void Fill()
        {
            var (pending, sent) = _store.Snapshot();
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var block in sent.Select(a => new Block(a, false)).Concat(pending.Select(a => new Block(a, true))).OrderByDescending(b => b.Activity.StartedAt))
            {
                var activity = block.Activity;
                var length = (activity.EndedAt ?? activity.StartedAt) - activity.StartedAt;
                _list.Items.Add(new ListViewItem([
                    activity.StartedAt.ToLocalTime().ToString("HH:mm:ss"),
                    length.TotalMinutes >= 1 ? $"{(int)length.TotalMinutes}m {length.Seconds:00}s" : $"{length.Seconds}s",
                    activity.App ?? "",
                    activity.Title ?? Tr("(browser or private window: title not recorded)"),
                    activity.Reference ?? "",
                    string.Join(", ", activity.Signals ?? []),
                    block.Waiting ? Tr("waiting") : Tr("sent"),
                ]) { Tag = block });
            }
            _list.EndUpdate();
        }

        private void RemoveSelected()
        {
            foreach (ListViewItem item in _list.SelectedItems)
                if (item.Tag is Block { Waiting: true, Activity.ContentHash: { } hash })
                    _store.RemovePending(hash);
            Fill();
        }
    }
}
