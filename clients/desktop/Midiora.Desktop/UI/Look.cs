using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Midiora.Desktop.Core;

namespace Midiora.Desktop.UI
{
    /// <summary>
    /// The logo and the colours of the web app (Maentl.SPA/src/index.css), on otherwise normal Windows windows.
    /// Someone who set Windows to high contrast keeps their own colours.
    /// </summary>
    internal static class Look
    {
        private static readonly Color Navy = Color.FromArgb(0x2B, 0x3A, 0x68);
        private static readonly Color NavyLight = Color.FromArgb(0x3D, 0x4E, 0x80);
        private static readonly Color Page = Color.FromArgb(0xE5, 0xE9, 0xF2);
        private static readonly Color Line = Color.FromArgb(0xA9, 0xB3, 0xC8);
        private static readonly Color Ink = Color.FromArgb(0x1C, 0x24, 0x38);
        private static readonly Color Faint = Color.FromArgb(0x46, 0x50, 0x69);

        /// <summary>The logo as a window needs it: Windows picks the sizes for the title bar and the taskbar from it.</summary>
        private static readonly Lazy<Icon> Logo = new(() => LogoAt(null));

        private static Icon LogoAt(Size? size)
        {
            using var file = typeof(Look).Assembly.GetManifestResourceStream("Midiora.ico")!;
            return size is { } s ? new Icon(file, s) : new Icon(file);
        }

        public static void Apply(Form form)
        {
            form.Icon = Logo.Value;
            if (SystemInformation.HighContrast) return;
            form.BackColor = Page;
            form.ForeColor = Ink;
        }

        /// <param name="main">The one button that does what the window is for.</param>
        public static void Apply(Button button, bool main = false)
        {
            button.Padding = new Padding(button.LogicalToDeviceUnits(8), button.LogicalToDeviceUnits(3), button.LogicalToDeviceUnits(8), button.LogicalToDeviceUnits(3));
            if (SystemInformation.HighContrast) return;
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.EnabledChanged += (_, _) => Colour();
            Colour();

            void Colour()
            {
                var filled = main && button.Enabled;
                button.BackColor = filled ? Navy : button.Enabled ? Color.White : Page;
                button.ForeColor = filled ? Color.White : Ink;
                button.FlatAppearance.BorderColor = filled ? Navy : Line;
                button.FlatAppearance.MouseOverBackColor = filled ? NavyLight : Color.FromArgb(0xDD, 0xE4, 0xF1);
            }
        }

        /// <summary>The names above the columns, as in the tables of the web app. The lines below stay as Windows draws them.</summary>
        public static void Apply(ListView list)
        {
            if (SystemInformation.HighContrast) return;
            list.BackColor = Color.White;
            list.ForeColor = Ink;
            list.OwnerDraw = true;
            list.DrawItem += (_, e) => e.DrawDefault = true;
            list.DrawSubItem += (_, e) => e.DrawDefault = true;
            list.DrawColumnHeader += (_, e) =>
            {
                using var back = new SolidBrush(Color.FromArgb(0xED, 0xF0, 0xF6));
                using var line = new Pen(Color.FromArgb(0xCD, 0xD4, 0xE2));
                e.Graphics.FillRectangle(back, e.Bounds);
                e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                using var bold = new Font(list.Font, FontStyle.Bold);
                var text = Rectangle.Inflate(e.Bounds, -list.LogicalToDeviceUnits(6), 0);
                TextRenderer.DrawText(e.Graphics, e.Header?.Text, bold, text, Faint,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
        }

        /// <summary>The logo, with a dot in the corner whose colour tells the status at a glance.</summary>
        public static Icon TrayIcon(AgentStatus status)
        {
            var color = status switch
            {
                AgentStatus.Tracking => Color.FromArgb(34, 197, 94),
                AgentStatus.Paused => Color.FromArgb(250, 204, 21),
                AgentStatus.Offline => Color.FromArgb(148, 163, 184),
                _ => Color.FromArgb(239, 68, 68),
            };
            var size = SystemInformation.SmallIconSize;
            using var bitmap = new Bitmap(size.Width, size.Height);
            using (var g = Graphics.FromImage(bitmap))
            {
                using (var logo = LogoAt(size)) g.DrawIcon(logo, new Rectangle(Point.Empty, size));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // See-through around the dot, so that it stands out from the logo on a light and on a dark taskbar.
                var dot = size.Width * 0.44f;
                var gap = size.Width / 16f;
                var at = size.Width - dot;
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var clear = new SolidBrush(Color.Transparent)) g.FillEllipse(clear, at - gap, at - gap, dot + 2 * gap, dot + 2 * gap);
                g.CompositingMode = CompositingMode.SourceOver;
                using var fill = new SolidBrush(color);
                g.FillEllipse(fill, at, at, dot, dot);
            }
            var handle = bitmap.GetHicon();
            try
            {
                using var borrowed = Icon.FromHandle(handle);
                return (Icon)borrowed.Clone();
            }
            finally { DestroyIcon(handle); }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(nint handle);
    }
}
