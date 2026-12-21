using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FocusTrail
{
    public sealed class OverlayWindow : NativeWindow, IDisposable
    {
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;

        private const int SW_HIDE = 0;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;
        private const int ULW_ALPHA = 0x00000002;
        private const uint DIB_RGB_COLORS = 0;
        private const uint BI_RGB = 0;
        private const int MaxIdleBufferPixels = 512 * 512;

        private bool _isVisible;
        private bool _disposed;

        // Reusable top-down 32bpp premultiplied DIBSection surface (eliminates per-frame Bitmap + GetHbitmap copies)
        private IntPtr _memDc = IntPtr.Zero;
        private IntPtr _hBitmap = IntPtr.Zero;
        private IntPtr _oldBitmap = IntPtr.Zero;
        private IntPtr _dibBits = IntPtr.Zero;
        private Bitmap _surfaceBitmap;
        private Graphics _surfaceGraphics;
        private int _surfaceWidth;
        private int _surfaceHeight;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int CX;
            public int CY;
            public SIZE(int cx, int cy) { CX = cx; CY = cy; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd,
            IntPtr hdcDst,
            ref POINT pptDst,
            ref SIZE psize,
            IntPtr hdcSrc,
            ref POINT pptSrc,
            int crKey,
            ref BLENDFUNCTION pblend,
            int dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(
            IntPtr hdc,
            ref BITMAPINFO pbmi,
            uint iUsage,
            out IntPtr ppvBits,
            IntPtr hSection,
            uint dwOffset);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags);

        public OverlayWindow()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "GlazeWM Focus Trail Overlay";
            cp.Style = WS_POPUP;
            cp.ExStyle = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            cp.X = 0;
            cp.Y = 0;
            cp.Width = 1;
            cp.Height = 1;
            CreateHandle(cp);
            ShowWindow(Handle, SW_HIDE);
            _isVisible = false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = new IntPtr(MA_NOACTIVATE);
                return;
            }
            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = new IntPtr(HTTRANSPARENT);
                return;
            }
            base.WndProc(ref m);
        }

        public void RenderFrame(IntRect bounds, TrailFrame frame, TrailConfig config)
        {
            if (_disposed || Handle == IntPtr.Zero || frame == null || frame.IsFinished)
                return;

            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            if (frame.Alpha <= 0.005f && frame.LandingAlpha <= 0.005f)
                return;

            if (!EnsureSurface(bounds.Width, bounds.Height))
                return;

            Graphics g = _surfaceGraphics;
            g.SetClip(new Rectangle(0, 0, bounds.Width, bounds.Height));
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;

            DrawLandingPulse(g, bounds, frame, config);
            if (frame.Alpha > 0.005f)
            {
                if (string.Equals(frame.Style, "smear", StringComparison.OrdinalIgnoreCase))
                {
                    DrawSmear(g, bounds, frame, config);
                }
                else
                {
                    DrawComet(g, bounds, frame, config);
                }
            }

            g.Flush(FlushIntention.Sync);
            PushSurface(bounds);
        }

        public void HideOverlay()
        {
            if (_disposed || Handle == IntPtr.Zero)
                return;

            if (_isVisible)
            {
                ShowWindow(Handle, SW_HIDE);
                _isVisible = false;
            }

            if ((long)_surfaceWidth * (long)_surfaceHeight > MaxIdleBufferPixels)
            {
                ReleaseSurface();
            }
        }

        private bool EnsureSurface(int requiredWidth, int requiredHeight)
        {
            if (_surfaceGraphics != null && requiredWidth <= _surfaceWidth && requiredHeight <= _surfaceHeight)
                return true;

            int newWidth = Math.Max(_surfaceWidth, RoundUp64(requiredWidth));
            int newHeight = Math.Max(_surfaceHeight, RoundUp64(requiredHeight));

            ReleaseSurface();

            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                _memDc = CreateCompatibleDC(screenDc);
                if (_memDc == IntPtr.Zero)
                    return false;

                BITMAPINFO bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = newWidth;
                bmi.bmiHeader.biHeight = -newHeight; // top-down DIB matches GDI+ row order
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = BI_RGB;

                _hBitmap = CreateDIBSection(_memDc, ref bmi, DIB_RGB_COLORS, out _dibBits, IntPtr.Zero, 0);
                if (_hBitmap == IntPtr.Zero || _dibBits == IntPtr.Zero)
                {
                    ReleaseSurface();
                    return false;
                }

                _oldBitmap = SelectObject(_memDc, _hBitmap);
                _surfaceBitmap = new Bitmap(newWidth, newHeight, newWidth * 4, PixelFormat.Format32bppPArgb, _dibBits);
                _surfaceGraphics = Graphics.FromImage(_surfaceBitmap);
                _surfaceGraphics.SmoothingMode = SmoothingMode.AntiAlias;
                _surfaceGraphics.CompositingQuality = CompositingQuality.HighQuality;
                _surfaceGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                _surfaceGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                _surfaceWidth = newWidth;
                _surfaceHeight = newHeight;
                return true;
            }
            catch
            {
                ReleaseSurface();
                return false;
            }
            finally
            {
                if (screenDc != IntPtr.Zero)
                    ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void ReleaseSurface()
        {
            if (_surfaceGraphics != null)
            {
                _surfaceGraphics.Dispose();
                _surfaceGraphics = null;
            }
            if (_surfaceBitmap != null)
            {
                _surfaceBitmap.Dispose();
                _surfaceBitmap = null;
            }
            if (_oldBitmap != IntPtr.Zero && _memDc != IntPtr.Zero)
            {
                SelectObject(_memDc, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }
            if (_hBitmap != IntPtr.Zero)
            {
                DeleteObject(_hBitmap);
                _hBitmap = IntPtr.Zero;
            }
            if (_memDc != IntPtr.Zero)
            {
                DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            _dibBits = IntPtr.Zero;
            _surfaceWidth = 0;
            _surfaceHeight = 0;
        }

        private static int RoundUp64(int value)
        {
            int safe = Math.Max(64, value);
            return (safe + 63) & ~63;
        }

        private static Color ResolvePulseColor(TrailConfig config)
        {
            if (!config.PulseColor.IsEmpty)
                return config.PulseColor;
            return config.OutlineOpacity > 0.005f ? config.OutlineColor : config.Color;
        }

        private static void DrawLandingPulse(Graphics g, IntRect bounds, TrailFrame frame, TrailConfig config)
        {
            if (frame.LandingAlpha <= 0.005f || frame.LandingRadius <= 0.5f)
                return;

            float cx = frame.LandingCenter.X - bounds.X;
            float cy = frame.LandingCenter.Y - bounds.Y;
            Color ringColor = ResolvePulseColor(config);

            if (string.Equals(frame.Style, "smear", StringComparison.OrdinalIgnoreCase))
            {
                float w = frame.CursorWidth + frame.LandingExpand * 2f;
                float h = frame.CursorHeight + frame.LandingExpand * 2f;
                float r = config.CornerRadius + frame.LandingExpand * 0.35f;

                using (GraphicsPath pulsePath = CreateRoundedRectPath(cx - w * 0.5f, cy - h * 0.5f, w, h, r))
                {
                    // Soft luminous Nebula outer halo
                    int glowAlpha = ClampByte(frame.LandingAlpha * 0.36f * 255f);
                    if (glowAlpha > 0)
                    {
                        using (Pen glowPen = new Pen(Color.FromArgb(glowAlpha, ringColor), 5.0f))
                        {
                            glowPen.LineJoin = LineJoin.Round;
                            g.DrawPath(glowPen, pulsePath);
                        }
                    }

                    // Crisp main Rose Pine focus ring
                    int mainAlpha = ClampByte(frame.LandingAlpha * 255f);
                    if (mainAlpha > 0)
                    {
                        using (Pen mainPen = new Pen(Color.FromArgb(mainAlpha, ringColor), 1.85f))
                        {
                            mainPen.LineJoin = LineJoin.Round;
                            g.DrawPath(mainPen, pulsePath);
                        }
                    }

                    // Glossy bright inner highlight at arrival peak
                    int glintAlpha = ClampByte(frame.LandingAlpha * 0.42f * 255f);
                    if (glintAlpha > 0)
                    {
                        using (Pen glintPen = new Pen(Color.FromArgb(glintAlpha, config.GlintColor), 0.9f))
                        {
                            glintPen.LineJoin = LineJoin.Round;
                            g.DrawPath(glintPen, pulsePath);
                        }
                    }
                }
                return;
            }

            float rad = frame.LandingRadius;
            int alpha = ClampByte(frame.LandingAlpha * 255f);
            if (alpha <= 0)
                return;

            using (Pen pen = new Pen(Color.FromArgb(alpha, ringColor), 1.5f))
            {
                g.DrawEllipse(pen, cx - rad, cy - rad, rad * 2f, rad * 2f);
            }

            if (config.GlowSize > 0.5f)
            {
                int glowAlpha = ClampByte(frame.LandingAlpha * 0.35f * 255f);
                if (glowAlpha > 0)
                {
                    using (Pen glowPen = new Pen(Color.FromArgb(glowAlpha, ringColor), 3.5f))
                    {
                        g.DrawEllipse(glowPen, cx - rad, cy - rad, rad * 2f, rad * 2f);
                    }
                }
            }
        }

        private static void DrawSmear(Graphics g, IntRect bounds, TrailFrame frame, TrailConfig config)
        {
            PointF2 localHead = new PointF2(frame.Head.X - bounds.X, frame.Head.Y - bounds.Y);
            PointF2 localTail = new PointF2(frame.Tail.X - bounds.X, frame.Tail.Y - bounds.Y);
            float dist = PointF2.Distance(localTail, localHead);
            float capExtent = Math.Max(frame.CursorWidth, frame.CursorHeight) * 0.65f;
            float cornerR = config.CornerRadius;
            float borderW = config.BorderWidth;
            bool hasGlow = config.GlowSize > 0.5f;
            bool hasOutline = config.OutlineOpacity > 0.005f;

            using (GraphicsPath smearPath = BuildSmearPath(frame, bounds, localHead, cornerR))
            {
                if (smearPath == null)
                    return;

                // 1. Soft luminous outer Rose Pine rim halo around Dark Glass silhouette
                if (hasGlow && hasOutline)
                {
                    float[] glowWidths = new float[] { borderW + config.GlowSize * 1.25f, borderW + config.GlowSize * 0.55f };
                    float[] glowMultipliers = new float[] { 0.16f, 0.32f };
                    for (int i = 0; i < glowWidths.Length; i++)
                    {
                        int glowAlpha = ClampByte(frame.Alpha * config.OutlineOpacity * glowMultipliers[i] * 255f);
                        if (glowAlpha > 0)
                        {
                            StrokePathGradient(g, smearPath, localTail, localHead, capExtent, config.OutlineColor, glowAlpha, glowWidths[i]);
                        }
                    }
                }

                // 2. Dark Glass interior body (solid matte dark near head, smoothly translucent toward tail)
                int bodyAlpha = ClampByte(frame.Alpha * 255f);
                if (bodyAlpha > 0)
                {
                    FillPathGradient(g, smearPath, localTail, localHead, capExtent, config.Color, bodyAlpha);
                }

                // 3. Crisp luminous Rose Pine rim border
                if (hasOutline)
                {
                    int rimAlpha = ClampByte(frame.Alpha * config.OutlineOpacity * 255f);
                    if (rimAlpha > 0)
                    {
                        StrokePathGradient(g, smearPath, localTail, localHead, capExtent, config.OutlineColor, rimAlpha, borderW);
                    }
                }
            }

            // 4. Tactile leading cursor block glass bevel (subtle bright inner specular edge)
            if (frame.CursorWidth >= 6f && frame.CursorHeight >= 8f)
            {
                float inset = Math.Max(1.0f, borderW * 0.65f);
                float innerW = Math.Max(2f, frame.CursorWidth - inset * 2f);
                float innerH = Math.Max(2f, frame.CursorHeight - inset * 2f);
                float innerR = Math.Max(1f, cornerR - 0.8f);
                Color sheenColor = (config.CoreColor.ToArgb() != config.Color.ToArgb())
                    ? config.CoreColor
                    : config.GlintColor;
                int sheenAlpha = ClampByte(frame.Alpha * (dist < 4f ? 0.34f : 0.24f) * 255f);
                if (sheenAlpha > 0)
                {
                    using (GraphicsPath headInner = CreateRoundedRectPath(
                        localHead.X - innerW * 0.5f,
                        localHead.Y - innerH * 0.5f,
                        innerW,
                        innerH,
                        innerR))
                    using (Pen sheenPen = new Pen(Color.FromArgb(sheenAlpha, sheenColor), 1.0f))
                    {
                        g.DrawPath(sheenPen, headInner);
                    }
                }
            }
        }

        private static GraphicsPath BuildSmearPath(TrailFrame frame, IntRect bounds, PointF2 localHead, float cornerRadius)
        {
            if (!frame.IsCurved && frame.SmearHull != null && frame.SmearHull.Length >= 3)
            {
                PointF[] localHull = ToLocalPoints(frame.SmearHull, bounds);
                return CreateRoundedPolygonPath(localHull, cornerRadius);
            }

            if (frame.TaperedOutline != null && frame.TaperedOutline.Length >= 3)
            {
                PointF[] localPoly = ToLocalPoints(frame.TaperedOutline, bounds);
                GraphicsPath path = new GraphicsPath();
                path.AddPolygon(localPoly);
                return path;
            }

            return CreateRoundedRectPath(
                localHead.X - frame.CursorWidth * 0.5f,
                localHead.Y - frame.CursorHeight * 0.5f,
                frame.CursorWidth,
                frame.CursorHeight,
                cornerRadius);
        }

        private static GraphicsPath CreateRoundedPolygonPath(PointF[] pts, float cornerRadius)
        {
            GraphicsPath path = new GraphicsPath();
            int n = pts.Length;
            if (n < 3)
                return path;

            float r = Math.Max(0.5f, cornerRadius);
            PointF[] starts = new PointF[n];
            PointF[] ends = new PointF[n];

            for (int i = 0; i < n; i++)
            {
                PointF prev = pts[(i - 1 + n) % n];
                PointF curr = pts[i];
                PointF next = pts[(i + 1) % n];

                float dPrev = DistF(prev, curr);
                float dNext = DistF(next, curr);
                float fillet = Math.Min(r, Math.Min(dPrev, dNext) * 0.42f);
                if (fillet < 0.25f)
                {
                    starts[i] = curr;
                    ends[i] = curr;
                }
                else
                {
                    starts[i] = new PointF(
                        curr.X + (prev.X - curr.X) * (fillet / dPrev),
                        curr.Y + (prev.Y - curr.Y) * (fillet / dPrev));
                    ends[i] = new PointF(
                        curr.X + (next.X - curr.X) * (fillet / dNext),
                        curr.Y + (next.Y - curr.Y) * (fillet / dNext));
                }
            }

            for (int i = 0; i < n; i++)
            {
                PointF curr = pts[i];
                PointF a = starts[i];
                PointF b = ends[i];
                if (i == 0)
                {
                    path.StartFigure();
                }
                else
                {
                    path.AddLine(ends[i - 1], a);
                }

                if (DistF(a, b) > 0.25f)
                {
                    PointF c1 = new PointF(a.X + (curr.X - a.X) * 0.60f, a.Y + (curr.Y - a.Y) * 0.60f);
                    PointF c2 = new PointF(b.X + (curr.X - b.X) * 0.60f, b.Y + (curr.Y - b.Y) * 0.60f);
                    path.AddBezier(a, c1, c2, b);
                }
            }

            path.CloseFigure();
            return path;
        }

        private static GraphicsPath CreateRoundedRectPath(float x, float y, float width, float height, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float w = Math.Max(1f, width);
            float h = Math.Max(1f, height);
            float r = Math.Min(Math.Max(0f, radius), Math.Min(w, h) * 0.49f);
            if (r < 0.5f)
            {
                path.AddRectangle(new RectangleF(x, y, w, h));
                return path;
            }

            float d = r * 2f;
            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + w - d, y, d, d, 270f, 90f);
            path.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
            path.AddArc(x, y + h - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        private static float DistF(PointF a, PointF b)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static void FillPathGradient(Graphics g, GraphicsPath path, PointF2 tail, PointF2 head, float capExtent, Color baseColor, int headAlpha)
        {
            if (PointF2.Distance(tail, head) < 2f)
            {
                using (SolidBrush solid = new SolidBrush(Color.FromArgb(headAlpha, baseColor)))
                {
                    g.FillPath(solid, path);
                }
                return;
            }

            GradientSpan span = TrailAnimator.ComputeGradientSpan(tail, head, capExtent);
            PointF pTail = new PointF(tail.X, tail.Y);
            PointF pEnd = new PointF(span.End.X, span.End.Y);
            Color c0 = Color.FromArgb(0, baseColor.R, baseColor.G, baseColor.B);
            Color c1 = Color.FromArgb(ClampByte(headAlpha * 0.24f), baseColor.R, baseColor.G, baseColor.B);
            Color c2 = Color.FromArgb(ClampByte(headAlpha * 0.72f), baseColor.R, baseColor.G, baseColor.B);
            Color c3 = Color.FromArgb(headAlpha, baseColor.R, baseColor.G, baseColor.B);

            using (LinearGradientBrush brush = new LinearGradientBrush(pTail, pEnd, c0, c3))
            {
                brush.WrapMode = WrapMode.TileFlipXY;
                ColorBlend blend = new ColorBlend(5);
                blend.Positions = new float[] { 0f, span.HeadStop * 0.22f, span.HeadStop * 0.56f, span.HeadStop, 1f };
                blend.Colors = new Color[] { c0, c1, c2, c3, c3 };
                brush.InterpolationColors = blend;
                g.FillPath(brush, path);
            }
        }

        private static void StrokePathGradient(Graphics g, GraphicsPath path, PointF2 tail, PointF2 head, float capExtent, Color baseColor, int headAlpha, float width)
        {
            if (PointF2.Distance(tail, head) < 2f)
            {
                using (Pen solidPen = new Pen(Color.FromArgb(headAlpha, baseColor), width))
                {
                    solidPen.LineJoin = LineJoin.Round;
                    g.DrawPath(solidPen, path);
                }
                return;
            }

            GradientSpan span = TrailAnimator.ComputeGradientSpan(tail, head, capExtent);
            PointF pTail = new PointF(tail.X, tail.Y);
            PointF pEnd = new PointF(span.End.X, span.End.Y);
            Color c0 = Color.FromArgb(0, baseColor.R, baseColor.G, baseColor.B);
            Color c1 = Color.FromArgb(ClampByte(headAlpha * 0.22f), baseColor.R, baseColor.G, baseColor.B);
            Color c2 = Color.FromArgb(ClampByte(headAlpha * 0.72f), baseColor.R, baseColor.G, baseColor.B);
            Color c3 = Color.FromArgb(headAlpha, baseColor.R, baseColor.G, baseColor.B);

            using (LinearGradientBrush brush = new LinearGradientBrush(pTail, pEnd, c0, c3))
            {
                brush.WrapMode = WrapMode.TileFlipXY;
                ColorBlend blend = new ColorBlend(5);
                blend.Positions = new float[] { 0f, span.HeadStop * 0.22f, span.HeadStop * 0.56f, span.HeadStop, 1f };
                blend.Colors = new Color[] { c0, c1, c2, c3, c3 };
                brush.InterpolationColors = blend;
                using (Pen pen = new Pen(brush, width))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, path);
                }
            }
        }

        private static void DrawComet(Graphics g, IntRect bounds, TrailFrame frame, TrailConfig config)
        {
            PointF2 localHead = new PointF2(frame.Head.X - bounds.X, frame.Head.Y - bounds.Y);
            PointF2 localTail = new PointF2(frame.Tail.X - bounds.X, frame.Tail.Y - bounds.Y);
            float dist = PointF2.Distance(localTail, localHead);
            bool hasGlow = config.GlowSize > 0.5f;
            bool hasDistinctCore = config.CoreColor.ToArgb() != config.Color.ToArgb();
            bool hasOutline = frame.TaperedOutline != null && frame.TaperedOutline.Length >= 3;

            if (hasGlow && dist >= 1f)
            {
                float[] glowFractions = new float[] { 1.0f, 0.62f, 0.32f };
                float[] glowAlphas = new float[] { 0.11f, 0.20f, 0.34f };

                for (int i = 0; i < glowFractions.Length; i++)
                {
                    float r = frame.HeadRadius + config.GlowSize * glowFractions[i];
                    PointF2[] glowPoly = TrailAnimator.BuildTaperedPolygon(localTail, localHead, r);
                    int a = ClampByte(frame.Alpha * glowAlphas[i] * 255f);
                    if (glowPoly.Length >= 3 && a > 0)
                    {
                        FillTaperedGradient(g, glowPoly, localTail, localHead, r, config.Color, a);
                    }
                }
            }

            if (hasOutline)
            {
                PointF[] localPoly = ToLocalPoints(frame.TaperedOutline, bounds);
                int bodyAlpha = ClampByte(frame.Alpha * 255f);
                if (bodyAlpha > 0)
                {
                    FillPolygonGradient(g, localPoly, localTail, localHead, frame.HeadRadius, config.Color, bodyAlpha);
                }

                if (config.OutlineOpacity > 0.005f)
                {
                    int outlineAlpha = ClampByte(frame.Alpha * config.OutlineOpacity * 255f);
                    if (outlineAlpha > 0)
                    {
                        StrokePolygonGradient(g, localPoly, localTail, localHead, frame.HeadRadius, config.OutlineColor, outlineAlpha, config.BorderWidth);
                    }
                }

                if (hasDistinctCore && dist >= 1f)
                {
                    PointF2 coreTail = new PointF2(
                        localTail.X + (localHead.X - localTail.X) * 0.35f,
                        localTail.Y + (localHead.Y - localTail.Y) * 0.35f);
                    float coreRadius = Math.Max(1.0f, frame.HeadRadius * 0.45f);
                    PointF2[] corePoly = TrailAnimator.BuildTaperedPolygon(coreTail, localHead, coreRadius);
                    int coreAlpha = ClampByte(frame.Alpha * 240f);
                    if (corePoly.Length >= 3 && coreAlpha > 0 && PointF2.Distance(coreTail, localHead) >= 1f)
                    {
                        FillTaperedGradient(g, corePoly, coreTail, localHead, coreRadius, config.CoreColor, coreAlpha);
                    }
                }
            }
            else
            {
                float dotR = Math.Max(1.0f, frame.HeadRadius * 0.85f);
                int dotAlpha = ClampByte(frame.Alpha * 255f);
                if (dotAlpha > 0)
                {
                    using (SolidBrush brush = new SolidBrush(Color.FromArgb(dotAlpha, config.Color)))
                    {
                        g.FillEllipse(brush, localHead.X - dotR, localHead.Y - dotR, dotR * 2f, dotR * 2f);
                    }
                    if (config.OutlineOpacity > 0.005f)
                    {
                        int outAlpha = ClampByte(frame.Alpha * config.OutlineOpacity * 255f);
                        if (outAlpha > 0)
                        {
                            using (Pen pen = new Pen(Color.FromArgb(outAlpha, config.OutlineColor), config.BorderWidth))
                            {
                                g.DrawEllipse(pen, localHead.X - dotR, localHead.Y - dotR, dotR * 2f, dotR * 2f);
                            }
                        }
                    }
                }
            }

            if (hasGlow)
            {
                float haloR = frame.HeadRadius + config.GlowSize * 0.7f;
                if (haloR >= 2f)
                {
                    DrawRadialOrb(g, localHead, haloR, config.Color, ClampByte(frame.Alpha * 115f));
                }
                if (hasDistinctCore)
                {
                    float orbR = Math.Max(1.2f, frame.HeadRadius * 0.65f);
                    DrawRadialOrb(g, localHead, orbR, config.CoreColor, ClampByte(frame.Alpha * 240f));
                }
            }
        }

        private static void StrokePolygonGradient(Graphics g, PointF[] pts, PointF2 tail, PointF2 head, float capRadius, Color baseColor, int headAlpha, float width)
        {
            if (PointF2.Distance(tail, head) < 1f)
            {
                using (Pen solidPen = new Pen(Color.FromArgb(headAlpha, baseColor), width))
                {
                    solidPen.LineJoin = LineJoin.Round;
                    g.DrawPolygon(solidPen, pts);
                }
                return;
            }

            GradientSpan span = TrailAnimator.ComputeGradientSpan(tail, head, capRadius);
            PointF pTail = new PointF(tail.X, tail.Y);
            PointF pEnd = new PointF(span.End.X, span.End.Y);
            Color c0 = Color.FromArgb(0, baseColor.R, baseColor.G, baseColor.B);
            Color c1 = Color.FromArgb(ClampByte(headAlpha * 0.20f), baseColor.R, baseColor.G, baseColor.B);
            Color c2 = Color.FromArgb(ClampByte(headAlpha * 0.65f), baseColor.R, baseColor.G, baseColor.B);
            Color c3 = Color.FromArgb(headAlpha, baseColor.R, baseColor.G, baseColor.B);

            using (LinearGradientBrush brush = new LinearGradientBrush(pTail, pEnd, c0, c3))
            {
                brush.WrapMode = WrapMode.TileFlipXY;
                ColorBlend blend = new ColorBlend(5);
                blend.Positions = new float[] { 0f, span.HeadStop * 0.25f, span.HeadStop * 0.58f, span.HeadStop, 1f };
                blend.Colors = new Color[] { c0, c1, c2, c3, c3 };
                brush.InterpolationColors = blend;
                using (Pen pen = new Pen(brush, width))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPolygon(pen, pts);
                }
            }
        }

        private static void FillTaperedGradient(Graphics g, PointF2[] poly, PointF2 tail, PointF2 head, float capRadius, Color baseColor, int headAlpha)
        {
            PointF[] pts = new PointF[poly.Length];
            for (int i = 0; i < poly.Length; i++)
                pts[i] = new PointF(poly[i].X, poly[i].Y);
            FillPolygonGradient(g, pts, tail, head, capRadius, baseColor, headAlpha);
        }

        private static void FillPolygonGradient(Graphics g, PointF[] pts, PointF2 tail, PointF2 head, float capRadius, Color baseColor, int headAlpha)
        {
            if (PointF2.Distance(tail, head) < 1f)
            {
                using (SolidBrush solid = new SolidBrush(Color.FromArgb(headAlpha, baseColor)))
                {
                    g.FillPolygon(solid, pts);
                }
                return;
            }

            GradientSpan span = TrailAnimator.ComputeGradientSpan(tail, head, capRadius);
            PointF pTail = new PointF(tail.X, tail.Y);
            PointF pEnd = new PointF(span.End.X, span.End.Y);
            Color c0 = Color.FromArgb(0, baseColor.R, baseColor.G, baseColor.B);
            Color c1 = Color.FromArgb(ClampByte(headAlpha * 0.18f), baseColor.R, baseColor.G, baseColor.B);
            Color c2 = Color.FromArgb(ClampByte(headAlpha * 0.62f), baseColor.R, baseColor.G, baseColor.B);
            Color c3 = Color.FromArgb(headAlpha, baseColor.R, baseColor.G, baseColor.B);

            using (LinearGradientBrush brush = new LinearGradientBrush(pTail, pEnd, c0, c3))
            {
                brush.WrapMode = WrapMode.TileFlipXY;
                ColorBlend blend = new ColorBlend(5);
                blend.Positions = new float[] { 0f, span.HeadStop * 0.25f, span.HeadStop * 0.58f, span.HeadStop, 1f };
                blend.Colors = new Color[] { c0, c1, c2, c3, c3 };
                brush.InterpolationColors = blend;
                g.FillPolygon(brush, pts);
            }
        }

        private static void DrawRadialOrb(Graphics g, PointF2 center, float radius, Color baseColor, int centerAlpha)
        {
            if (radius < 1f || centerAlpha <= 0)
                return;

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(center.X - radius, center.Y - radius, radius * 2f, radius * 2f);
                using (PathGradientBrush pgb = new PathGradientBrush(path))
                {
                    pgb.CenterPoint = new PointF(center.X, center.Y);
                    pgb.CenterColor = Color.FromArgb(centerAlpha, baseColor.R, baseColor.G, baseColor.B);
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, baseColor.R, baseColor.G, baseColor.B) };
                    g.FillPath(pgb, path);
                }
            }
        }

        private static PointF[] ToLocalPoints(PointF2[] worldPts, IntRect bounds)
        {
            PointF[] local = new PointF[worldPts.Length];
            for (int i = 0; i < worldPts.Length; i++)
            {
                local[i] = new PointF(worldPts[i].X - bounds.X, worldPts[i].Y - bounds.Y);
            }
            return local;
        }

        private void PushSurface(IntRect bounds)
        {
            if (_memDc == IntPtr.Zero)
                return;

            IntPtr screenDc = IntPtr.Zero;
            try
            {
                screenDc = GetDC(IntPtr.Zero);
                SIZE size = new SIZE(bounds.Width, bounds.Height);
                POINT pointSource = new POINT(0, 0);
                POINT topPos = new POINT(bounds.X, bounds.Y);
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = AC_SRC_ALPHA;

                UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, _memDc, ref pointSource, 0, ref blend, ULW_ALPHA);

                if (!_isVisible)
                {
                    SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                    _isVisible = true;
                }
            }
            finally
            {
                if (screenDc != IntPtr.Zero)
                    ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static int ClampByte(float value)
        {
            if (value <= 0f) return 0;
            if (value >= 255f) return 255;
            return (int)Math.Round(value);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            ReleaseSurface();
            if (Handle != IntPtr.Zero)
            {
                ShowWindow(Handle, SW_HIDE);
                DestroyHandle();
            }
        }
    }
}
