using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CompanionStrip
{
    /// <summary>
    /// The always-on-top 8x1 strip. It is a no-activate window: clicking it never
    /// takes keyboard focus away from ATEM Software Control. Everything is painted
    /// on the form itself so there is no child control that could grab focus.
    /// </summary>
    public sealed class StripForm : Form
    {
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;

        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

        private Config config;
        private SatelliteClient satellite;
        private readonly Presser presser = new Presser();
        private readonly ButtonState[] states = new ButtonState[Config.ButtonCount];
        private readonly DateTime[] errorUntil = new DateTime[Config.ButtonCount];
        private bool live;
        private string status = "Connecting...";

        private int heldIndex = -1;
        private string heldUrl;
        private bool dragging;
        private Point dragOffset;
        // Polls the physical mouse button: a window that is not in the foreground
        // can miss MouseUp once the pointer leaves it.
        private readonly Timer pointer = new Timer { Interval = 15 };
        private readonly Timer errorClear = new Timer { Interval = 1600 };

        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolTip tip = new ToolTip();
        private IntPtr focusBeforeMenu;
        private bool settingsOpen;
        private TopmostKeeper keeper;
        private float scale = 1f;

        public StripForm(Config config)
        {
            this.config = config;
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.DefaultConnectionLimit = 16;

            Text = "CompanionStrip";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(30, 30, 30);
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;

            menu.Items.Add("Settings...", null, (s, e) => BeginInvoke((Action)ShowSettings));
            menu.Items.Add("Reconnect", null, (s, e) => Connect());
            menu.Items.Add("Reset position", null, (s, e) => { PlaceDefault(); SavePosition(); });
            var startup = new ToolStripMenuItem("Start with Windows") { Checked = config.StartWithWindows };
            startup.Click += (s, e) =>
            {
                // this.config: Settings replaces the object the constructor was given.
                bool enabled = !startup.Checked;
                if (!Startup.Apply(enabled)) return;
                startup.Checked = enabled;
                this.config.StartWithWindows = enabled;
                this.config.Save();
            };
            menu.Items.Add(startup);
            Startup.Apply(config.StartWithWindows);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => Close());
            menu.Closed += (s, e) => BeginInvoke((Action)RestoreFocus);

            tray.Icon = SystemIcons.Application;
            tray.Text = "CompanionStrip";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;

            pointer.Tick += (s, e) => TrackPointer();
            errorClear.Tick += (s, e) => { errorClear.Stop(); Invalidate(); };
            presser.Failed += (index, message) => OnUi(() =>
            {
                errorUntil[index] = DateTime.UtcNow.AddMilliseconds(1500);
                status = message;
                errorClear.Stop();
                errorClear.Start();
                Invalidate();
            });

            ApplySize();
            Point saved = new Point(config.X ?? 0, config.Y ?? 0);
            if (config.X.HasValue && config.Y.HasValue && IsVisibleAt(saved)) Location = saved;
            else PlaceDefault();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
                return p;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            keeper = new TopmostKeeper(this, () => menu.Visible || settingsOpen);
            Connect();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Never leave a button held down in Companion.
            Task release = Release();
            if (release != null) release.Wait(1000);
            if (keeper != null) keeper.Dispose();
            if (satellite != null) satellite.Dispose();
            tray.Visible = false;
            tray.Dispose();
            SavePosition();
            base.OnFormClosing(e);
        }

        // ---- Companion ----

        private void Connect()
        {
            if (satellite != null) satellite.Dispose();
            Array.Clear(states, 0, states.Length);
            live = false;
            status = "Connecting...";

            var client = new SatelliteClient(config.Clone());
            satellite = client;
            // Events from a replaced client are ignored.
            client.StateChanged += state => OnUi(() =>
            {
                if (satellite != client) return;
                states[state.Index] = state;
                Invalidate();
            });
            client.StatusChanged += (isLive, message) => OnUi(() =>
            {
                if (satellite != client) return;
                live = isLive;
                status = message;
                if (!isLive) Array.Clear(states, 0, states.Length);
                Invalidate();
            });
            client.Start();
            Invalidate();
        }

        private void OnUi(Action action)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }

        // ---- Layout ----

        private int S(int value) { return (int)Math.Round(value * scale); }
        private int Gap { get { return S(3); } }
        private int GripWidth { get { return S(14); } }
        private int MenuWidth { get { return S(18); } }

        private void ApplySize()
        {
            ClientSize = new Size(
                GripWidth + Config.ButtonCount * (S(config.ButtonWidth) + Gap) + MenuWidth,
                S(config.ButtonHeight) + 2 * Gap);
        }

        private Rectangle ButtonRect(int index)
        {
            return new Rectangle(GripWidth + index * (S(config.ButtonWidth) + Gap), Gap,
                S(config.ButtonWidth), S(config.ButtonHeight));
        }

        private Rectangle MenuRect
        {
            get { return new Rectangle(ClientSize.Width - MenuWidth, 0, MenuWidth, ClientSize.Height); }
        }

        private int ButtonAt(Point point)
        {
            for (int i = 0; i < Config.ButtonCount; i++)
                if (ButtonRect(i).Contains(point)) return i;
            return -1;
        }

        private bool IsVisibleAt(Point location)
        {
            var grip = new Rectangle(location, new Size(GripWidth, ClientSize.Height));
            foreach (var screen in Screen.AllScreens)
                if (screen.WorkingArea.IntersectsWith(grip)) return true;
            return false;
        }

        private void PlaceDefault()
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top);
        }

        private void SavePosition()
        {
            config.X = Location.X;
            config.Y = Location.Y;
            config.Save();
        }

        // ---- Mouse ----

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right || (e.Button == MouseButtons.Left && MenuRect.Contains(e.Location)))
            {
                ShowMenu();
                return;
            }
            if (e.Button != MouseButtons.Left || heldIndex >= 0 || dragging) return;

            int index = ButtonAt(e.Location);
            if (index >= 0)
            {
                heldIndex = index;
                heldUrl = Presser.ButtonUrl(config, index);
                presser.Send(index, heldUrl, "down");
                Invalidate();
            }
            else
            {
                dragging = true;
                dragOffset = e.Location;
            }
            pointer.Start();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) EndPointer();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = ButtonAt(e.Location);
            string text = index >= 0 ? config.Location(index) + "  -  " + status : status;
            if (tip.GetToolTip(this) != text) tip.SetToolTip(this, text);
            Cursor = index >= 0 || MenuRect.Contains(e.Location) ? Cursors.Hand : Cursors.SizeAll;
        }

        private void TrackPointer()
        {
            // 0x01 / 0x02 are the physical buttons; left-handed setups swap them.
            int primary = SystemInformation.MouseButtonsSwapped ? 0x02 : 0x01;
            if ((GetAsyncKeyState(primary) & 0x8000) == 0)
            {
                EndPointer();
                return;
            }
            if (dragging)
            {
                var mouse = Cursor.Position;
                Location = new Point(mouse.X - dragOffset.X, mouse.Y - dragOffset.Y);
            }
        }

        private void EndPointer()
        {
            pointer.Stop();
            if (dragging)
            {
                dragging = false;
                SavePosition();
            }
            Release();
        }

        private Task Release()
        {
            if (heldIndex < 0) return null;
            var task = presser.Send(heldIndex, heldUrl, "up");
            heldIndex = -1;
            Invalidate();
            return task;
        }

        // ---- Menu and settings ----

        private void ShowMenu()
        {
            EndPointer();
            // A menu only closes on an outside click if its owner is in the
            // foreground, so take focus for the menu and hand it back afterwards.
            focusBeforeMenu = GetForegroundWindow();
            SetForegroundWindow(Handle);
            menu.Show(Cursor.Position);
        }

        private void RestoreFocus()
        {
            // Only hand focus back if we still hold it (not after a click elsewhere).
            if (!settingsOpen && focusBeforeMenu != IntPtr.Zero && GetForegroundWindow() == Handle)
                SetForegroundWindow(focusBeforeMenu);
        }

        private void ShowSettings()
        {
            if (settingsOpen) return;
            settingsOpen = true;
            try
            {
                using (var dialog = new SettingsForm(config))
                {
                    if (dialog.ShowDialog() != DialogResult.OK) return;
                    config = dialog.Result;
                    ApplySize();
                    SavePosition();
                    Connect();
                }
            }
            finally
            {
                settingsOpen = false;
                if (focusBeforeMenu != IntPtr.Zero) SetForegroundWindow(focusBeforeMenu);
            }
        }

        // ---- Painting ----

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // Grip dots, coloured by the label connection: grey = live, orange = not.
            using (var dot = new SolidBrush(live ? Color.FromArgb(110, 110, 110) : Color.FromArgb(230, 140, 30)))
                for (int row = -1; row <= 1; row++)
                    for (int col = 0; col < 2; col++)
                        g.FillEllipse(dot, S(4) + col * S(5), ClientSize.Height / 2 + row * S(6) - S(1), S(3), S(3));

            for (int i = 0; i < Config.ButtonCount; i++) PaintButton(g, i);

            TextRenderer.DrawText(g, "≡", Font, MenuRect, Color.Gray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private void PaintButton(Graphics g, int index)
        {
            var rect = ButtonRect(index);
            var state = states[index];
            Color back = Color.FromArgb(55, 55, 55);
            Color fore = Color.Gray;
            string label = config.Location(index);

            if (state != null)
            {
                back = ParseColor(state.Color, back);
                fore = ParseColor(state.TextColor, Color.White);
                label = state.Text;
                if (label.Length == 0 && state.Type == "PAGEUP") label = "▲";
                if (label.Length == 0 && state.Type == "PAGEDOWN") label = "▼";
            }

            bool pressed = heldIndex == index || (state != null && state.Pressed);
            using (var brush = new SolidBrush(pressed ? ControlPaint.Light(back, 0.6f) : back))
                g.FillRectangle(brush, rect);

            Color border = Color.FromArgb(85, 85, 85);
            if (pressed) border = Color.FromArgb(255, 170, 30);
            if (DateTime.UtcNow < errorUntil[index]) border = Color.Red;
            using (var pen = new Pen(border, S(border == Color.Red || pressed ? 2 : 1)))
                g.DrawRectangle(pen, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);

            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            using (var font = new Font("Segoe UI", 8f, FontStyle.Bold))
            {
                // Centre multi-line labels, which VerticalCenter alone does not do with WordBreak.
                var inner = Rectangle.Inflate(rect, -S(2), -S(1));
                var size = TextRenderer.MeasureText(g, label, font, new Size(inner.Width, int.MaxValue), flags);
                if (size.Height < inner.Height)
                    inner = new Rectangle(inner.X, inner.Y + (inner.Height - size.Height) / 2, inner.Width, size.Height);
                TextRenderer.DrawText(g, label, font, inner, fore, flags);
            }
        }

        private static Color ParseColor(string value, Color fallback)
        {
            if (string.IsNullOrEmpty(value)) return fallback;
            try { return ColorTranslator.FromHtml(value); }
            catch (Exception) { return fallback; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                pointer.Dispose();
                errorClear.Dispose();
                menu.Dispose();
                tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
