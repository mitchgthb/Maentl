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
            Size = new Size(1100, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);

            var intro = new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = store.ExcludedApps.Count > 0 ? 112 : 80, AutoEllipsis = true, Padding = new Padding(8),
                Text = Tr("Midiora records the app and window in front of you (for a browser only the app and the time, or a PDF file from this computer or the network), the document path, {0}. It never records keystrokes, screenshots or document text. Only you see this list; your time entries are made from it after you confirm them.",
                           options.Value.DocumentPages > 0 && store.ReadsDocuments
                               ? Tr("and identifiers it finds in the first pages of open documents (client number, KvK, VAT number, e-mail domain)")
                               : Tr("and identifiers in those names (client number, KvK, VAT number, e-mail domain); it does not open your documents")) +
                       (store.ExcludedApps.Count > 0 ? "\n" + Tr("Your firm never records: {0}.", string.Join(", ", store.ExcludedApps)) : ""),
                UseMnemonic = false,
            };

            foreach (var (name, width) in new[] { (Tr("Time"), 90), (Tr("Length"), 70), (Tr("App"), 110), (Tr("Window"), 300), (Tr("Document"), 260), (Tr("Found"), 220), (Tr("Status"), 80) })
                _list.Columns.Add(name, width);
            _list.SelectedIndexChanged += (_, _) =>
                _remove.Enabled = _list.SelectedItems.Cast<ListViewItem>().Any(i => i.Tag is Block { Waiting: true });

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var close = new Button { Text = Tr("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
            var refresh = new Button { Text = Tr("Refresh"), AutoSize = true };
            refresh.Click += (_, _) => Fill();
            _remove.Click += (_, _) => RemoveSelected();
            bottom.Controls.AddRange([close, refresh, _remove]);

            Controls.Add(_list);
            Controls.Add(bottom);
            Controls.Add(intro);
            CancelButton = close;
            Fill();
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
