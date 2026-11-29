using System;
using System.Drawing;
using System.Windows.Forms;

namespace CompanionStrip
{
    /// <summary>An ordinary window (it does take focus, so you can type in it).</summary>
    public sealed class SettingsForm : Form
    {
        private readonly TableLayoutPanel table = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            Padding = new Padding(10),
        };

        public Config Result { get; private set; }

        public SettingsForm(Config current)
        {
            Text = "CompanionStrip settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var host = new TextBox { Text = current.Host, Width = 160 };
            Add("Companion IP / host", host);
            var httpPort = Number("HTTP port", 1, 65535, current.HttpPort);
            var satellitePort = Number("Satellite port (labels)", 1, 65535, current.SatellitePort);
            var page = Number("Page", 1, 999, current.Page);
            var row = Number("Row", -99, 99, current.Row);
            var column = Number("First column", -99, 99, current.FirstColumn);
            var width = Number("Button width", 30, 200, current.ButtonWidth);
            var height = Number("Button height", 20, 100, current.ButtonHeight);

            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
            table.Controls.Add(ok);
            table.Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(table);

            ok.Click += (s, e) =>
            {
                var next = current.Clone();
                next.Host = host.Text.Trim();
                if (Uri.CheckHostName(next.Host) == UriHostNameType.Unknown)
                {
                    MessageBox.Show(this, "Enter an IP address or host name, without http:// or a port.", Text);
                    DialogResult = DialogResult.None;
                    return;
                }
                next.HttpPort = (int)httpPort.Value;
                next.SatellitePort = (int)satellitePort.Value;
                next.Page = (int)page.Value;
                next.Row = (int)row.Value;
                next.FirstColumn = (int)column.Value;
                next.ButtonWidth = (int)width.Value;
                next.ButtonHeight = (int)height.Value;
                Result = next;
            };
        }

        private NumericUpDown Number(string label, int min, int max, int value)
        {
            var input = new NumericUpDown { Minimum = min, Maximum = max, Width = 80 };
            input.Value = Math.Max(min, Math.Min(max, value));
            Add(label, input);
            return input;
        }

        private void Add(string label, Control input)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            table.Controls.Add(input);
        }
    }
}
