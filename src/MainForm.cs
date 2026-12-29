using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RdpWhitelist
{
    /// <summary>The management window. Requires administrator rights to save changes.</summary>
    public class MainForm : Form
    {
        const int LogLines = 100;
        readonly DataGridView grid = new DataGridView();
        readonly Label status = new Label();
        readonly TextBox log = new TextBox();
        // Tag is the country code. Any other country can be typed into the list as "Country:XX".
        readonly CheckBox[] countries = { new CheckBox { Text = "Spain", Tag = "ES" }, new CheckBox { Text = "Romania", Tag = "RO" } };
        readonly Button save = new Button(), enable = new Button(), disable = new Button();
        readonly Timer timer = new Timer();

        public MainForm()
        {
            Text = "RDP Whitelist " + typeof(App).Assembly.GetName().Version.ToString(3);
            Icon = Shield.ToIcon(true);
            Font = new Font("Segoe UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(640, 560);
            MinimumSize = new Size(560, 480);
            StartPosition = FormStartPosition.CenterScreen;

            status.AutoSize = true;
            status.Font = new Font(Font, FontStyle.Bold);
            status.Margin = new Padding(0, 0, 0, 8);

            Label help = new Label();
            help.AutoSize = true;
            help.MaximumSize = new Size(600, 0);
            help.Margin = new Padding(0, 0, 0, 8);
            help.Text = "Remote Desktop answers only the addresses below and the selected countries. Everything else is blocked. "
                + "Accepted: IP address, network (10.0.0.0/8), DNS name, LocalSubnet or Country:XX. To remove a row, select it and press Delete.";

            grid.Dock = DockStyle.Fill;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.BackgroundColor = SystemColors.Window;
            grid.RowHeadersWidth = 30;
            grid.Columns.Add("address", "Allowed address");
            grid.Columns.Add("note", "Note");

            FlowLayoutPanel region = Row(new Padding(0, 8, 0, 0));
            region.Controls.Add(new Label { Text = "Also allow any address from:", AutoSize = true, Margin = new Padding(0, 4, 8, 0) });
            foreach (CheckBox c in countries) { c.AutoSize = true; region.Controls.Add(c); }

            FlowLayoutPanel buttons = Row(new Padding(0, 8, 0, 8));
            AddButton(buttons, enable, "Enable protection", delegate { Apply(App.Install, "Protection is enabled."); });
            AddButton(buttons, save, "Save list", delegate { Apply(App.SaveConfig, "The list is saved and takes effect within a few seconds."); });
            AddButton(buttons, disable, "Disable protection", delegate { Disable(); });

            log.Dock = DockStyle.Fill;
            log.Multiline = true;
            log.ReadOnly = true;
            log.ScrollBars = ScrollBars.Vertical;

            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1 };
            foreach (Control c in new Control[] { status, help, grid, region, buttons, log })
            {
                layout.RowStyles.Add(c == grid ? new RowStyle(SizeType.Percent, 60) : c == log ? new RowStyle(SizeType.Percent, 40) : new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(c);
            }
            Controls.Add(layout);

            foreach (string line in App.CurrentLines()) AddLine(line);
            timer.Interval = 3000;
            timer.Tick += delegate { RefreshStatus(); };
            timer.Start();
            RefreshStatus();
        }

        static FlowLayoutPanel Row(Padding margin) { return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = margin }; }

        static void AddButton(Control parent, Button b, string text, EventHandler click)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Padding = new Padding(6, 2, 6, 2);
            b.Click += click;
            parent.Controls.Add(b);
        }

        void AddLine(string line)
        {
            string entry = Rules.StripNote(line), code;
            if (entry.Length == 0) return;
            CheckBox box = Rules.TryParseCountry(entry, out code) ? countries.FirstOrDefault(c => (string)c.Tag == code) : null;
            if (box != null) { box.Checked = true; return; }
            int i = line.IndexOf('#');
            grid.Rows.Add(entry, i >= 0 ? line.Substring(i + 1).Trim() : "");
        }

        void RefreshStatus()
        {
            try
            {
                bool installed = App.IsInstalled();
                string state;
                status.ForeColor = App.GetState(out state) ? Color.DarkGreen : Color.Firebrick;
                status.Text = state;
                save.Enabled = disable.Enabled = installed;
                enable.Text = installed ? "Restart protection" : "Enable protection";
                if (File.Exists(App.LogPath))
                {
                    string text = string.Join(Environment.NewLine, App.ReadShared(App.LogPath).Reverse().Take(LogLines));
                    if (log.Text != text) log.Text = text;
                }
            }
            catch (Exception e)
            {
                status.Text = "Status unavailable: " + e.Message;
                status.ForeColor = Color.Firebrick;
            }
        }

        bool Confirm(string text)
        {
            return MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        void Apply(Action<IEnumerable<string>> action, string done)
        {
            grid.EndEdit();
            List<string> lines = new List<string>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                string address = Convert.ToString(row.Cells[0].Value).Trim();
                string note = Convert.ToString(row.Cells[1].Value).Replace("\r", " ").Replace("\n", " ").Trim();
                if (address.Length == 0) continue;
                if (!Rules.IsValidEntry(address))
                {
                    MessageBox.Show(this, "Invalid address: " + address, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                lines.Add(address + (note.Length > 0 ? " # " + note : ""));
            }
            foreach (CheckBox c in countries.Where(c => c.Checked)) lines.Add("Country:" + c.Tag + " # " + c.Text);
            if (lines.Count == 0 && !Confirm("The list is empty: RDP will be blocked from everywhere. Continue?")) return;
            if (SystemInformation.TerminalServerSession && !Confirm("You are connected through RDP. If your address is not on the list, you will lose the connection. Continue?")) return;
            Run(delegate { action(lines); }, done);
        }

        void Disable()
        {
            if (Confirm("Disable the protection? RDP will be reachable from any address again.")) Run(App.Uninstall, "Protection is disabled.");
        }

        void Run(Action action, string done)
        {
            Cursor = Cursors.WaitCursor;
            try { action(); MessageBox.Show(this, done, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); }
            catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { Cursor = Cursors.Default; RefreshStatus(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
