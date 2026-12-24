using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GlazePowerMenu
{
    internal sealed class PowerMenuForm : Form
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        private readonly Color BgBase;
        private readonly Color SurfaceColor;
        private readonly Color OverlayColor;
        private readonly Color MutedColor;
        private readonly Color TextColor;
        private readonly Color SubtleColor;
        private readonly Color RoseAccent;

        private readonly PowerMenuController _controller;
        private readonly EventWaitHandle _closeSignal;
        private readonly System.Windows.Forms.Timer _fadeTimer;
        private readonly System.Windows.Forms.Timer _signalTimer;
        private readonly System.Windows.Forms.Timer _autoCloseTimer;
        private IList<CardBox> _cardBoxes;
        private int _hoveredIndex = -1;
        private PowerActionItem _selectedAction;
        private bool _closing;

        public PowerActionItem SelectedAction
        {
            get { return _selectedAction; }
        }

        public PowerMenuForm(PowerMenuController controller, EventWaitHandle closeSignal, int autoCloseMs)
            : this(controller, PowerMenuTheme.Default(), closeSignal, autoCloseMs)
        {
        }

        public PowerMenuForm(PowerMenuController controller, PowerMenuTheme theme, EventWaitHandle closeSignal, int autoCloseMs)
        {
            PowerMenuTheme t = theme ?? PowerMenuTheme.Default();
            BgBase = t.Base;
            SurfaceColor = t.Surface;
            OverlayColor = t.Overlay;
            MutedColor = t.Muted;
            TextColor = t.Text;
            SubtleColor = t.Subtle;
            RoseAccent = t.Rose;

            _controller = controller;
            _closeSignal = closeSignal;

            // Keyboard-first: abre no monitor da janela em foco (evita abrir no monitor onde o cursor oculto ficou parado)
            IntPtr fgHwnd = GetForegroundWindow();
            Screen targetScreen = fgHwnd != IntPtr.Zero
                ? Screen.FromHandle(fgHwnd)
                : Screen.FromPoint(Cursor.Position);
            Rectangle bounds = targetScreen.Bounds;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = BgBase;
            Opacity = 0.0;
            DoubleBuffered = true;
            Text = "GlazeWM Power Menu";

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);

            _cardBoxes = PowerMenuLayout.ComputeCardBoxes(bounds.Width, bounds.Height, _controller.Items.Count);

            _fadeTimer = new System.Windows.Forms.Timer();
            _fadeTimer.Interval = 14;
            _fadeTimer.Tick += OnFadeTick;

            _signalTimer = new System.Windows.Forms.Timer();
            _signalTimer.Interval = 40;
            _signalTimer.Tick += OnPollCloseSignal;

            if (autoCloseMs > 0)
            {
                _autoCloseTimer = new System.Windows.Forms.Timer();
                _autoCloseTimer.Interval = autoCloseMs;
                _autoCloseTimer.Tick += delegate
                {
                    _autoCloseTimer.Stop();
                    CloseSafely();
                };
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_EX_TOOLWINDOW prevents Alt+Tab clutter while keeping keyboard focus
                cp.ExStyle |= 0x00000080;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            Focus();
            _fadeTimer.Start();
            _signalTimer.Start();
            if (_autoCloseTimer != null)
                _autoCloseTimer.Start();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!_closing)
                CloseSafely();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_controller != null)
            {
                _cardBoxes = PowerMenuLayout.ComputeCardBoxes(ClientSize.Width, ClientSize.Height, _controller.Items.Count);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            string keyName = MapKeyData(keyData);
            if (keyName != null)
            {
                ApplyOutcome(_controller.HandleKey(keyName));
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTestCard(e.X, e.Y);
            if (idx != _hoveredIndex)
            {
                _hoveredIndex = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                if (idx >= 0)
                    _controller.SelectIndex(idx);
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                CloseSafely();
                return;
            }

            int idx = HitTestCard(e.X, e.Y);
            if (idx < 0)
            {
                CloseSafely();
                return;
            }

            ApplyOutcome(_controller.HandleCardClick(idx));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            Rectangle full = ClientRectangle;
            using (SolidBrush bgBrush = new SolidBrush(BgBase))
            {
                g.FillRectangle(bgBrush, full);
            }

            // Subtle Rose Pine radial ambient glow behind the card row
            if (_cardBoxes != null && _cardBoxes.Count > 0)
            {
                int rowLeft = _cardBoxes[0].X;
                int rowRight = _cardBoxes[_cardBoxes.Count - 1].X + _cardBoxes[_cardBoxes.Count - 1].Width;
                int rowTop = _cardBoxes[0].Y;
                int rowBottom = _cardBoxes[0].Y + _cardBoxes[0].Height;
                Rectangle glowRect = new Rectangle(
                    rowLeft - 120,
                    rowTop - 96,
                    (rowRight - rowLeft) + 240,
                    (rowBottom - rowTop) + 192);

                using (GraphicsPath glowPath = new GraphicsPath())
                {
                    glowPath.AddEllipse(glowRect);
                    using (PathGradientBrush pgb = new PathGradientBrush(glowPath))
                    {
                        pgb.CenterColor = Color.FromArgb(46, SurfaceColor.R, SurfaceColor.G, SurfaceColor.B);
                        pgb.SurroundColors = new[] { Color.FromArgb(0, BgBase.R, BgBase.G, BgBase.B) };
                        g.FillEllipse(pgb, glowRect);
                    }
                }

                DrawHeader(g, rowLeft, rowRight, rowTop);
                for (int i = 0; i < _controller.Items.Count; i++)
                {
                    DrawCard(g, _controller.Items[i], _cardBoxes[i], i);
                }
                DrawFooter(g, rowLeft, rowRight, rowBottom);
            }
        }

        private void DrawHeader(Graphics g, int rowLeft, int rowRight, int rowTop)
        {
            int centerX = (rowLeft + rowRight) / 2;
            string clock = DateTime.Now.ToString("HH:mm");

            using (Font clockFont = CreateFont(28f, FontStyle.Bold))
            using (Font subFont = CreateFont(9.5f, FontStyle.Regular))
            using (SolidBrush textBrush = new SolidBrush(TextColor))
            using (SolidBrush subtleBrush = new SolidBrush(SubtleColor))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.DrawString(clock, clockFont, textBrush, centerX, rowTop - 88, sf);
                g.DrawString("POWER MENU", subFont, subtleBrush, centerX, rowTop - 36, sf);
            }
        }

        private void DrawCard(Graphics g, PowerActionItem item, CardBox box, int index)
        {
            bool isSelected = index == _controller.SelectedIndex;
            bool isHovered = index == _hoveredIndex;
            bool isConfirming = _controller.PendingConfirmAction.HasValue && _controller.PendingConfirmAction.Value == item.Id;
            bool highlighted = isSelected || isHovered || isConfirming;

            Color accent = ColorTranslator.FromHtml(item.AccentHex);
            Rectangle rect = new Rectangle(box.X, box.Y, box.Width, box.Height);

            // Soft outer glow halo on focused/confirming card
            if (highlighted)
            {
                int haloAlpha = isConfirming ? 72 : 38;
                Rectangle haloRect = Rectangle.Inflate(rect, 4, 4);
                using (GraphicsPath haloPath = CreateRoundedRect(haloRect, 20))
                using (Pen haloPen = new Pen(Color.FromArgb(haloAlpha, accent), isConfirming ? 5f : 3f))
                {
                    g.DrawPath(haloPen, haloPath);
                }
            }

            Color fillColor = highlighted ? OverlayColor : SurfaceColor;
            Color borderColor = highlighted ? accent : Color.FromArgb(140, OverlayColor);
            float borderWidth = isConfirming ? 2.5f : (highlighted ? 1.8f : 1.2f);

            using (GraphicsPath cardPath = CreateRoundedRect(rect, 16))
            using (SolidBrush fillBrush = new SolidBrush(fillColor))
            using (Pen borderPen = new Pen(borderColor, borderWidth))
            {
                g.FillPath(fillBrush, cardPath);
                g.DrawPath(borderPen, cardPath);
            }

            // Icon centered in upper half (8px grid aligned)
            int iconSize = Math.Min(40, Math.Max(28, box.Width / 4));
            int iconCenterX = box.X + (box.Width / 2);
            int iconCenterY = box.Y + 56;
            Color iconColor = highlighted ? accent : SubtleColor;
            DrawVectorIcon(g, item.Id, iconCenterX, iconCenterY, iconSize, iconColor);

            // Label
            string title = isConfirming ? "Confirmar?" : item.Label;
            Color titleColor = isConfirming ? accent : (highlighted ? TextColor : SubtleColor);
            using (Font labelFont = CreateFont(10.5f, highlighted ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush labelBrush = new SolidBrush(titleColor))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.DrawString(title, labelFont, labelBrush, iconCenterX, box.Y + 96, sf);
            }

            // Shortcut keycap pill [L]
            int pillW = 32;
            int pillH = 24;
            Rectangle pillRect = new Rectangle(iconCenterX - (pillW / 2), box.Y + box.Height - 36, pillW, pillH);
            Color pillBg = highlighted ? Color.FromArgb(isConfirming ? 64 : 38, accent) : BgBase;
            Color pillBorder = highlighted ? Color.FromArgb(160, accent) : Color.FromArgb(90, MutedColor);
            Color pillText = highlighted ? accent : MutedColor;

            using (GraphicsPath pillPath = CreateRoundedRect(pillRect, 8))
            using (SolidBrush pillBrush = new SolidBrush(pillBg))
            using (Pen pillPen = new Pen(pillBorder, 1f))
            using (Font keyFont = CreateFont(9f, FontStyle.Bold))
            using (SolidBrush keyBrush = new SolidBrush(pillText))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillPath(pillBrush, pillPath);
                g.DrawPath(pillPen, pillPath);
                g.DrawString(item.ShortcutKey, keyFont, keyBrush, pillRect, sf);
            }
        }

        private void DrawFooter(Graphics g, int rowLeft, int rowRight, int rowBottom)
        {
            int centerX = (rowLeft + rowRight) / 2;
            string hint;
            Color hintColor = SubtleColor;

            if (_controller.PendingConfirmAction.HasValue)
            {
                PowerActionItem armed = _controller.Items[_controller.SelectedIndex];
                hint = string.Format("Pressione [{0}] ou Enter novamente para {1}  ·  Esc cancelar", armed.ShortcutKey, armed.Label.ToLowerInvariant());
                hintColor = ColorTranslator.FromHtml(armed.AccentHex);
            }
            else
            {
                hint = "← → / Tab navegar  ·  L S R P E atalho  ·  Enter confirmar  ·  Esc fechar";
            }

            using (Font footerFont = CreateFont(9.5f, _controller.PendingConfirmAction.HasValue ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush brush = new SolidBrush(hintColor))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.DrawString(hint, footerFont, brush, centerX, rowBottom + 32, sf);
            }
        }

        private static void DrawVectorIcon(Graphics g, PowerActionId id, int cx, int cy, int size, Color color)
        {
            float r = size * 0.5f;
            float stroke = Math.Max(2.2f, size * 0.085f);

            using (Pen pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (SolidBrush brush = new SolidBrush(color))
            {
                switch (id)
                {
                    case PowerActionId.Lock:
                    {
                        float bw = size * 0.72f;
                        float bh = size * 0.52f;
                        float bx = cx - bw * 0.5f;
                        float by = cy - bh * 0.1f;
                        using (GraphicsPath body = CreateRoundedRect(new RectangleF(bx, by, bw, bh), 5f))
                        {
                            g.DrawPath(pen, body);
                        }
                        float sw = size * 0.44f;
                        float sh = size * 0.44f;
                        g.DrawArc(pen, cx - sw * 0.5f, by - sh * 0.58f, sw, sh, 180f, 180f);
                        g.DrawLine(pen, cx - sw * 0.5f, by - sh * 0.08f, cx - sw * 0.5f, by);
                        g.DrawLine(pen, cx + sw * 0.5f, by - sh * 0.08f, cx + sw * 0.5f, by);
                        g.FillEllipse(brush, cx - 2.5f, by + bh * 0.42f - 2.5f, 5f, 5f);
                        break;
                    }
                    case PowerActionId.Sleep:
                    {
                        // Clean crescent moon + tiny star
                        g.DrawArc(pen, cx - r * 0.85f, cy - r * 0.85f, r * 1.7f, r * 1.7f, 45f, 240f);
                        g.DrawArc(pen, cx - r * 0.25f, cy - r * 0.95f, r * 1.35f, r * 1.35f, 95f, 165f);
                        g.FillEllipse(brush, cx + r * 0.48f, cy - r * 0.52f, 4.5f, 4.5f);
                        break;
                    }
                    case PowerActionId.Reboot:
                    {
                        float d = r * 1.65f;
                        g.DrawArc(pen, cx - d * 0.5f, cy - d * 0.5f, d, d, -55f, 285f);
                        float ax = cx + (float)(Math.Cos(-55.0 * Math.PI / 180.0) * (d * 0.5f));
                        float ay = cy + (float)(Math.Sin(-55.0 * Math.PI / 180.0) * (d * 0.5f));
                        g.DrawLine(pen, ax, ay, ax - 8f, ay - 2f);
                        g.DrawLine(pen, ax, ay, ax + 1f, ay - 8f);
                        break;
                    }
                    case PowerActionId.Shutdown:
                    {
                        float d = r * 1.65f;
                        g.DrawArc(pen, cx - d * 0.5f, cy - d * 0.5f, d, d, -55f, 290f);
                        g.DrawLine(pen, cx, cy - r * 0.95f, cx, cy - r * 0.1f);
                        break;
                    }
                    case PowerActionId.ExitWm:
                    {
                        float frameW = size * 0.52f;
                        float frameH = size * 0.84f;
                        float fx = cx - r * 0.82f;
                        float fy = cy - frameH * 0.5f;
                        g.DrawLine(pen, fx + frameW, fy, fx, fy);
                        g.DrawLine(pen, fx, fy, fx, fy + frameH);
                        g.DrawLine(pen, fx, fy + frameH, fx + frameW, fy + frameH);
                        float ay = cy;
                        float ax1 = cx - r * 0.18f;
                        float ax2 = cx + r * 0.85f;
                        g.DrawLine(pen, ax1, ay, ax2, ay);
                        g.DrawLine(pen, ax2, ay, ax2 - 7f, ay - 6f);
                        g.DrawLine(pen, ax2, ay, ax2 - 7f, ay + 6f);
                        break;
                    }
                }
            }
        }

        private static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Font CreateFont(float size, FontStyle style)
        {
            string[] candidates = { "JetBrainsMono Nerd Font", "JetBrains Mono", "Cascadia Mono", "Segoe UI" };
            for (int i = 0; i < candidates.Length; i++)
            {
                try
                {
                    Font f = new Font(candidates[i], size, style, GraphicsUnit.Point);
                    if (string.Equals(f.Name, candidates[i], StringComparison.OrdinalIgnoreCase))
                        return f;
                    f.Dispose();
                }
                catch
                {
                }
            }
            return new Font(FontFamily.GenericSansSerif, size, style, GraphicsUnit.Point);
        }

        private static string MapKeyData(Keys keyData)
        {
            if (keyData == Keys.Escape) return "Escape";
            if (keyData == Keys.Left) return "Left";
            if (keyData == Keys.Right) return "Right";
            if (keyData == Keys.Tab) return "Tab";
            if (keyData == (Keys.Shift | Keys.Tab)) return "ShiftTab";
            if (keyData == Keys.Enter || keyData == Keys.Return) return "Enter";
            if (keyData == Keys.Space) return "Space";

            Keys bare = keyData & Keys.KeyCode;
            if ((keyData & (Keys.Control | Keys.Alt)) == 0)
            {
                if (bare == Keys.H) return "H";
                if (bare == Keys.L) return "L";
                if (bare == Keys.S) return "S";
                if (bare == Keys.R) return "R";
                if (bare == Keys.P) return "P";
                if (bare == Keys.E) return "E";
            }
            return null;
        }

        private int HitTestCard(int x, int y)
        {
            if (_cardBoxes == null)
                return -1;
            for (int i = 0; i < _cardBoxes.Count; i++)
            {
                if (_cardBoxes[i].Contains(x, y))
                    return i;
            }
            return -1;
        }

        private void ApplyOutcome(MenuOutcome outcome)
        {
            if (outcome == null)
                return;

            if (outcome.Kind == MenuOutcomeKind.Close)
            {
                CloseSafely();
                return;
            }

            if (outcome.Kind == MenuOutcomeKind.Execute && outcome.Action != null)
            {
                _selectedAction = outcome.Action;
                CloseSafely();
                return;
            }

            Invalidate();
        }

        private void OnFadeTick(object sender, EventArgs e)
        {
            double next = Opacity + 0.14;
            if (next >= 0.94)
            {
                Opacity = 0.94;
                _fadeTimer.Stop();
            }
            else
            {
                Opacity = next;
            }
        }

        private void OnPollCloseSignal(object sender, EventArgs e)
        {
            if (_closeSignal != null && _closeSignal.WaitOne(0))
            {
                CloseSafely();
            }
        }

        private void CloseSafely()
        {
            if (_closing)
                return;
            _closing = true;
            _fadeTimer.Stop();
            _signalTimer.Stop();
            if (_autoCloseTimer != null)
                _autoCloseTimer.Stop();
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _fadeTimer.Dispose();
                _signalTimer.Dispose();
                if (_autoCloseTimer != null)
                    _autoCloseTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
