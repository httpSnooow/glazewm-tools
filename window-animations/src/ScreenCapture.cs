using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GlazeWindowAnimations
{
    public sealed class CaptureTarget
    {
        public IntPtr Handle { get; private set; }
        public IntRect VisualRect { get; private set; }
        public double Opacity { get; private set; }

        public CaptureTarget(IntPtr handle, IntRect visualRect, double opacity)
        {
            Handle = handle;
            VisualRect = visualRect;
            Opacity = opacity;
        }
    }

    public sealed class CapturedSpriteBitmap : IDisposable
    {
        public int[] Pixels { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public IntRect VisualRect { get; private set; }
        public uint BackgroundPremul { get; private set; }
        public double Opacity { get; private set; }

        public CapturedSpriteBitmap(
            int[] pixels,
            int width,
            int height,
            IntRect visualRect,
            uint backgroundPremul,
            double opacity)
        {
            Pixels = pixels;
            Width = width;
            Height = height;
            VisualRect = visualRect;
            BackgroundPremul = backgroundPremul;
            Opacity = opacity;
        }

        public void Dispose()
        {
            Pixels = null;
        }
    }

    public static class PixelSurfaceOps
    {
        public static uint SampleBackgroundPremul(int[] pixels, int width, int height, double opacity)
        {
            if (pixels == null || width <= 0 || height <= 0)
                return 0xFF000000u;

            int marginX = Math.Min(16, Math.Max(1, width / 10));
            int marginY = Math.Min(16, Math.Max(1, height / 10));
            int[] xs = new int[] { marginX, width / 2, Math.Max(0, width - 1 - marginX) };
            int[] ys = new int[] { marginY, height / 2, Math.Max(0, height - 1 - marginY) };

            // Collect interior edge/corner samples and pick the darkest cluster (avoids text/UI accents).
            int[] samples = new int[9];
            int count = 0;
            for (int yi = 0; yi < ys.Length; yi++)
            {
                for (int xi = 0; xi < xs.Length; xi++)
                {
                    int idx = ys[yi] * width + xs[xi];
                    if (idx >= 0 && idx < pixels.Length)
                        samples[count++] = pixels[idx];
                }
            }

            if (count == 0)
                return 0xFF000000u;

            // Choose the sample with the most neighbors within a small RGB tolerance (mode), breaking ties by luminance.
            int bestSample = samples[0];
            int bestVotes = -1;
            int bestLum = int.MaxValue;

            for (int i = 0; i < count; i++)
            {
                int r1 = (samples[i] >> 16) & 0xFF;
                int g1 = (samples[i] >> 8) & 0xFF;
                int b1 = samples[i] & 0xFF;
                int votes = 0;
                for (int j = 0; j < count; j++)
                {
                    int r2 = (samples[j] >> 16) & 0xFF;
                    int g2 = (samples[j] >> 8) & 0xFF;
                    int b2 = samples[j] & 0xFF;
                    if (Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2) <= 18)
                        votes++;
                }
                int lum = r1 + g1 + b1;
                if (votes > bestVotes || (votes == bestVotes && lum < bestLum))
                {
                    bestVotes = votes;
                    bestLum = lum;
                    bestSample = samples[i];
                }
            }

            int r = (bestSample >> 16) & 0xFF;
            int g = (bestSample >> 8) & 0xFF;
            int b = bestSample & 0xFF;

            int a;
            if (opacity >= 0.995)
            {
                a = 255;
            }
            else
            {
                a = (int)Math.Round(ClampDouble(opacity, 0.15, 1.0) * 255.0, MidpointRounding.AwayFromZero);
                int maxC = Math.Max(r, Math.Max(g, b));
                if (a < maxC)
                    a = maxC;
            }

            return ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
        }

        public static void ApplyPremultipliedOpacity(int[] pixels, int width, int height, uint sampledBgPremul, double opacity)
        {
            if (pixels == null || width <= 0 || height <= 0)
                return;

            int len = Math.Min(pixels.Length, width * height);
            if (opacity >= 0.995)
            {
                int opaqueMask = unchecked((int)0xFF000000);
                for (int i = 0; i < len; i++)
                {
                    pixels[i] |= opaqueMask;
                }
                return;
            }

            int minAlpha = (int)Math.Round(ClampDouble(opacity, 0.15, 1.0) * 255.0, MidpointRounding.AwayFromZero);
            int bgR = (int)((sampledBgPremul >> 16) & 0xFF);
            int bgG = (int)((sampledBgPremul >> 8) & 0xFF);
            int bgB = (int)(sampledBgPremul & 0xFF);

            const int lowDist = 18;
            const int highDist = 96;
            int span = highDist - lowDist;
            int alphaSpan = 255 - minAlpha;

            for (int i = 0; i < len; i++)
            {
                int px = pixels[i];
                int r = (px >> 16) & 0xFF;
                int g = (px >> 8) & 0xFF;
                int b = px & 0xFF;

                int dist = Math.Abs(r - bgR) + Math.Abs(g - bgG) + Math.Abs(b - bgB);
                int a;
                if (dist <= lowDist)
                {
                    a = minAlpha;
                }
                else if (dist >= highDist)
                {
                    a = 255;
                }
                else
                {
                    a = minAlpha + (alphaSpan * (dist - lowDist)) / span;
                }

                // Enforce Win32 UpdateLayeredWindow premultiplied invariant: R,G,B <= A.
                int maxC = r > g ? (r > b ? r : b) : (g > b ? g : b);
                if (a < maxC)
                    a = maxC;

                pixels[i] = (a << 24) | (r << 16) | (g << 8) | b;
            }
        }

        public static void ApplyRoundedCornerMask(int[] pixels, int width, int height, int radius)
        {
            if (pixels == null || width <= 0 || height <= 0 || radius <= 0)
                return;

            int r = Math.Min(radius, Math.Min(width / 2, height / 2));
            if (r <= 0)
                return;

            double rDouble = r;
            int box = r + 1;

            for (int dy = 0; dy < box; dy++)
            {
                double cy = (r - 0.5) - dy;
                for (int dx = 0; dx < box; dx++)
                {
                    double cx = (r - 0.5) - dx;
                    if (cx <= 0.0 || cy <= 0.0)
                        continue;

                    double dist = Math.Sqrt(cx * cx + cy * cy);
                    double cov = rDouble - dist;
                    if (cov >= 1.0)
                        continue;

                    if (cov <= 0.0)
                    {
                        pixels[dy * width + dx] = 0;
                        pixels[dy * width + (width - 1 - dx)] = 0;
                        pixels[(height - 1 - dy) * width + dx] = 0;
                        pixels[(height - 1 - dy) * width + (width - 1 - dx)] = 0;
                    }
                    else
                    {
                        ScalePixelCoverage(pixels, dy * width + dx, cov);
                        ScalePixelCoverage(pixels, dy * width + (width - 1 - dx), cov);
                        ScalePixelCoverage(pixels, (height - 1 - dy) * width + dx, cov);
                        ScalePixelCoverage(pixels, (height - 1 - dy) * width + (width - 1 - dx), cov);
                    }
                }
            }
        }

        public static void BlitCropOrPad(int[] src, int srcW, int srcH, int[] dst, int dstW, int dstH, uint fillPremul)
        {
            if (dst == null || dstW <= 0 || dstH <= 0)
                return;

            int fill = unchecked((int)fillPremul);
            if (src == null || srcW <= 0 || srcH <= 0)
            {
                for (int i = 0; i < dstW * dstH; i++)
                    dst[i] = fill;
                return;
            }

            int copyW = Math.Min(srcW, dstW);
            int copyH = Math.Min(srcH, dstH);

            for (int y = 0; y < copyH; y++)
            {
                int srcRow = y * srcW;
                int dstRow = y * dstW;
                Array.Copy(src, srcRow, dst, dstRow, copyW);
                for (int x = copyW; x < dstW; x++)
                {
                    dst[dstRow + x] = fill;
                }
            }

            for (int y = copyH; y < dstH; y++)
            {
                int dstRow = y * dstW;
                for (int x = 0; x < dstW; x++)
                {
                    dst[dstRow + x] = fill;
                }
            }
        }

        public static void BlitStretchNearest(int[] src, int srcW, int srcH, int[] dst, int dstW, int dstH)
        {
            if (src == null || dst == null || srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0)
                return;

            for (int y = 0; y < dstH; y++)
            {
                int sy = (int)(((long)y * srcH) / dstH);
                int srcRow = sy * srcW;
                int dstRow = y * dstW;
                for (int x = 0; x < dstW; x++)
                {
                    int sx = (int)(((long)x * srcW) / dstW);
                    dst[dstRow + x] = src[srcRow + sx];
                }
            }
        }

        private static void ScalePixelCoverage(int[] pixels, int index, double cov)
        {
            int px = pixels[index];
            int a = (int)Math.Round(((px >> 24) & 0xFF) * cov);
            int r = (int)Math.Round(((px >> 16) & 0xFF) * cov);
            int g = (int)Math.Round(((px >> 8) & 0xFF) * cov);
            int b = (int)Math.Round((px & 0xFF) * cov);
            if (r > a) r = a;
            if (g > a) g = a;
            if (b > a) b = a;
            pixels[index] = (a << 24) | (r << 16) | (g << 8) | b;
        }

        private static double ClampDouble(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

    public static class ScreenCapture
    {
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const uint PW_RENDERFULLCONTENT = 0x00000002;
        private const uint SRCCOPY = 0x00CC0020;
        private const uint DIB_RGB_COLORS = 0;
        private const uint BI_RGB = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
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

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(
            IntPtr hdc,
            ref BITMAPINFO pbmi,
            uint iUsage,
            out IntPtr ppvBits,
            IntPtr hSection,
            uint dwOffset);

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

        public static Dictionary<IntPtr, CapturedSpriteBitmap> CaptureWindows(List<CaptureTarget> targets)
        {
            Dictionary<IntPtr, CapturedSpriteBitmap> results = new Dictionary<IntPtr, CapturedSpriteBitmap>();
            if (targets == null || targets.Count == 0)
                return results;

            CapturedSpriteBitmap[] capturedArray = new CapturedSpriteBitmap[targets.Count];

            if (targets.Count == 1)
            {
                capturedArray[0] = CaptureSingleWindow(targets[0]);
            }
            else
            {
                Parallel.For(0, targets.Count, delegate(int idx)
                {
                    capturedArray[idx] = CaptureSingleWindow(targets[idx]);
                });
            }

            for (int i = 0; i < targets.Count; i++)
            {
                if (capturedArray[i] != null && !results.ContainsKey(targets[i].Handle))
                {
                    results[targets[i].Handle] = capturedArray[i];
                }
            }

            return results;
        }

        private static CapturedSpriteBitmap CaptureSingleWindow(CaptureTarget target)
        {
            if (target == null || target.Handle == IntPtr.Zero || target.VisualRect.IsEmpty)
                return null;

            int w = target.VisualRect.Width;
            int h = target.VisualRect.Height;

            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                return null;

            IntPtr memDc = IntPtr.Zero;
            IntPtr hBmp = IntPtr.Zero;
            IntPtr oldObj = IntPtr.Zero;

            try
            {
                memDc = CreateCompatibleDC(screenDc);
                if (memDc == IntPtr.Zero)
                    return null;

                BITMAPINFO bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = w;
                bmi.bmiHeader.biHeight = -h; // top-down
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = BI_RGB;

                IntPtr bits;
                hBmp = CreateDIBSection(screenDc, ref bmi, DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
                if (hBmp == IntPtr.Zero || bits == IntPtr.Zero)
                    return null;

                oldObj = SelectObject(memDc, hBmp);

                // Primary: PrintWindow(PW_RENDERFULLCONTENT) captures ONLY the window surface with ZERO wallpaper.
                bool captured = PrintWindow(target.Handle, memDc, PW_RENDERFULLCONTENT);
                int[] pixels = new int[w * h];

                if (captured)
                {
                    Marshal.Copy(bits, pixels, 0, pixels.Length);
                    if (!HasVisibleContent(pixels))
                    {
                        captured = false;
                    }
                }

                // Fallback: virtual-screen BitBlt if PrintWindow failed or returned a blank frame.
                double effectiveOpacity = target.Opacity;
                if (!captured)
                {
                    if (!BitBlt(memDc, 0, 0, w, h, screenDc, target.VisualRect.X, target.VisualRect.Y, SRCCOPY))
                        return null;
                    Marshal.Copy(bits, pixels, 0, pixels.Length);
                    // BitBlt already includes composited desktop pixels, so keep opaque to avoid double-dimming.
                    effectiveOpacity = 1.0;
                }

                uint bgPremul = PixelSurfaceOps.SampleBackgroundPremul(pixels, w, h, effectiveOpacity);
                PixelSurfaceOps.ApplyPremultipliedOpacity(pixels, w, h, bgPremul, effectiveOpacity);
                return new CapturedSpriteBitmap(pixels, w, h, target.VisualRect, bgPremul, effectiveOpacity);
            }
            finally
            {
                if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero)
                    SelectObject(memDc, oldObj);
                if (hBmp != IntPtr.Zero)
                    DeleteObject(hBmp);
                if (memDc != IntPtr.Zero)
                    DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static bool HasVisibleContent(int[] pixels)
        {
            if (pixels == null || pixels.Length == 0)
                return false;

            int step = Math.Max(1, pixels.Length / 128);
            for (int i = 0; i < pixels.Length; i += step)
            {
                if ((pixels[i] & 0x00FFFFFF) != 0)
                    return true;
            }
            return false;
        }

        public static CapturedSpriteBitmap CreateSyntheticCard(IntRect rect, Color bg, Color accent, string label, double opacity)
        {
            int w = Math.Max(64, rect.Width);
            int h = Math.Max(64, rect.Height);
            int[] pixels = new int[w * h];

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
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
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(label ?? "Window", font, textBrush, new RectangleF(0, 0, w, h), sf);
                }

                BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
            }

            // Premultiply synthetic background to mirror PrintWindow output for translucent cards.
            if (opacity < 0.995)
            {
                int bgR = (int)Math.Round(bg.R * opacity);
                int bgG = (int)Math.Round(bg.G * opacity);
                int bgB = (int)Math.Round(bg.B * opacity);
                for (int i = 0; i < pixels.Length; i++)
                {
                    int px = pixels[i];
                    int r = (px >> 16) & 0xFF;
                    int g = (px >> 8) & 0xFF;
                    int b = px & 0xFF;
                    if (Math.Abs(r - bg.R) + Math.Abs(g - bg.G) + Math.Abs(b - bg.B) <= 12)
                    {
                        pixels[i] = unchecked((int)0xFF000000) | (bgR << 16) | (bgG << 8) | bgB;
                    }
                }
            }

            uint bgPremul = PixelSurfaceOps.SampleBackgroundPremul(pixels, w, h, opacity);
            PixelSurfaceOps.ApplyPremultipliedOpacity(pixels, w, h, bgPremul, opacity);
            return new CapturedSpriteBitmap(pixels, w, h, rect, bgPremul, opacity);
        }
    }
}
