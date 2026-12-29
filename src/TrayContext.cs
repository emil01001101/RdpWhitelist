using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RdpWhitelist
{
    /// <summary>The icon next to the clock. Runs without administrator rights.</summary>
    public class TrayContext : ApplicationContext
    {
        const int FailuresBeforeAlert = 3;
        static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(60);

        readonly NotifyIcon icon = new NotifyIcon();
        readonly Icon on = Shield.ToIcon(true), off = Shield.ToIcon(false);
        readonly Timer timer = new Timer();
        readonly ToolStripMenuItem state = new ToolStripMenuItem();
        readonly DateTime started = DateTime.UtcNow;
        bool? shown;
        int failures;

        public TrayContext()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            state.Enabled = false;
            menu.Items.Add(state);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripItem edit = menu.Items.Add("Edit whitelist...", null, delegate { App.OpenManager(); });
            edit.Font = new Font(edit.Font, FontStyle.Bold);
            menu.Items.Add("Hide icon (protection stays on)", null, delegate { ExitThread(); });
            icon.ContextMenuStrip = menu;
            icon.DoubleClick += delegate { App.OpenManager(); };
            icon.Icon = off;
            icon.Text = "RDP Whitelist: checking protection";
            RefreshState();
            icon.Visible = true;
            timer.Interval = 5000;
            timer.Tick += delegate { RefreshState(); };
            timer.Start();
        }

        void RefreshState()
        {
            bool ok; string text;
            try { ok = App.GetState(out text); }
            catch (Exception e) { ok = false; text = "Status unavailable: " + e.Message; }
            state.Text = text;
            failures = ok ? 0 : failures + 1;
            // Ignore brief interruptions and the time the service needs after Windows starts.
            if (!ok && (failures < FailuresBeforeAlert || shown == null && DateTime.UtcNow - started < StartupGrace)) return;
            if (shown == ok) return;
            shown = ok;
            icon.Icon = ok ? on : off;
            icon.Text = ok ? "RDP Whitelist: protection active" : "RDP Whitelist: NOT protected";
            if (!ok) icon.ShowBalloonTip(10000, "RDP Whitelist", "RDP protection needs attention. " + text, ToolTipIcon.Warning);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); icon.Visible = false; icon.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Draws the green or red shield.</summary>
    public static class Shield
    {
        public static Bitmap Draw(int size, bool ok)
        {
            Bitmap b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            using (Brush fill = new SolidBrush(ok ? Color.FromArgb(34, 139, 70) : Color.FromArgb(200, 40, 40)))
            using (Pen pen = new Pen(Color.White, 4))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size / 32f, size / 32f);
                g.FillClosedCurve(fill, new[] { new Point(16, 1), new Point(29, 6), new Point(28, 19), new Point(16, 31), new Point(4, 19), new Point(3, 6) }, FillMode.Winding, 0.15f);
                if (ok) g.DrawLines(pen, new[] { new Point(9, 15), new Point(14, 21), new Point(23, 10) });
                else { g.DrawLine(pen, 10, 10, 22, 21); g.DrawLine(pen, 22, 10, 10, 21); }
            }
            return b;
        }

        /// <summary>The icon handle lives as long as the process; call this once per icon.</summary>
        public static Icon ToIcon(bool ok)
        {
            using (Bitmap b = Draw(32, ok)) return Icon.FromHandle(b.GetHicon());
        }
    }
}
