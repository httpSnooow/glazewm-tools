using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace GlazeWindowAnimations
{
    public sealed class CapturedSpriteBitmap : IDisposable
    {
        private bool _disposed;

        public IntPtr HBitmap { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public IntRect VisualRect { get; private set; }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        public CapturedSpriteBitmap(IntPtr hBitmap, int width, int height, IntRect visualRect)
        {
            HBitmap = hBitmap;
            Width = width;
            Height = height;
            VisualRect = visualRect;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (HBitmap != IntPtr.Zero)
            {
                DeleteObject(HBitmap);
                HBitmap = IntPtr.Zero;
            }
        }
    }

    public static class ScreenCapture
    {
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const uint SRCCOPY = 0x00CC0020;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(
            IntPtr hdcDest,
            int nXDest,
            int nYDest,
            int nWidth,
            int nHeight,
            IntPtr hdcSrc,
            int nXSrc,
            int nYSrc,
            uint dwRop);

        public static IntRect GetVisualRect(IntPtr hwnd, IntRect fallback)
        {
            if (hwnd == IntPtr.Zero)
                return fallback;

            RECT r;
            int hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT)));
            if (hr == 0)
            {
                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;
                if (w > 0 && h > 0)
                    return new IntRect(r.Left, r.Top, w, h);
            }

            return fallback;
        }

        public static Dictionary<IntPtr, CapturedSpriteBitmap> CaptureWindows(List<KeyValuePair<IntPtr, IntRect>> targets)
        {
            Dictionary<IntPtr, CapturedSpriteBitmap> results = new Dictionary<IntPtr, CapturedSpriteBitmap>();
            if (targets == null || targets.Count == 0)
                return results;

            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                return results;

            IntPtr memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
            {
                ReleaseDC(IntPtr.Zero, screenDc);
                return results;
            }

            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    IntPtr hwnd = targets[i].Key;
                    IntRect rect = targets[i].Value;
                    if (hwnd == IntPtr.Zero || rect.IsEmpty || results.ContainsKey(hwnd))
                        continue;

                    IntPtr hBmp = CreateCompatibleBitmap(screenDc, rect.Width, rect.Height);
                    if (hBmp == IntPtr.Zero)
                        continue;

                    IntPtr oldObj = SelectObject(memDc, hBmp);
                    bool ok = BitBlt(memDc, 0, 0, rect.Width, rect.Height, screenDc, rect.X, rect.Y, SRCCOPY);
                    SelectObject(memDc, oldObj);

                    if (ok)
                    {
                        results[hwnd] = new CapturedSpriteBitmap(hBmp, rect.Width, rect.Height, rect);
                    }
                    else
                    {
                        DeleteObject(hBmp);
                    }
                }
            }
            finally
            {
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }

            return results;
        }

        public static CapturedSpriteBitmap CreateSyntheticCard(IntRect rect, Color bg, Color accent, string label)
        {
            int w = Math.Max(64, rect.Width);
            int h = Math.Max(64, rect.Height);
            using (Bitmap bmp = new Bitmap(w, h))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(bg);

                using (LinearGradientBrush header = new LinearGradientBrush(
                    new Rectangle(0, 0, w, 44),
                    Color.FromArgb(40, accent),
                    Color.FromArgb(8, accent),
                    LinearGradientMode.Horizontal))
                {
                    g.FillRectangle(header, 0, 0, w, 44);
                }

                using (Pen borderPen = new Pen(accent, 3f))
                {
                    g.DrawRectangle(borderPen, 2, 2, w - 5, h - 5);
                }

                using (Font font = new Font("Segoe UI", 20f, FontStyle.Bold))
                using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(235, 232, 244)))
                {
                    StringFormat sf = new StringFormat();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(label ?? "Window", font, textBrush, new RectangleF(0, 0, w, h), sf);
                }

                IntPtr hBitmap = bmp.GetHbitmap();
                return new CapturedSpriteBitmap(hBitmap, w, h, rect);
            }
        }
    }
}
