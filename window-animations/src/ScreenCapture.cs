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

            // 32x32 grid histogram quantized into 4-step RGB buckets (fast & immune to busy TUI bars/edges).
            // For translucent windows (opacity < 1.0), premultiplied background pixels cannot exceed opacity * 255
            // in any channel, so bright opaque UI bars/text are filtered out of background candidates.
            int stepX = Math.Max(1, width / 32);
            int stepY = Math.Max(1, height / 32);
            int maxBgChannel = opacity < 0.995
                ? (int)Math.Ceiling(ClampDouble(opacity, 0.15, 1.0) * 255.0) + 4
                : 255;

            Dictionary<int, int> bucketCounts = new Dictionary<int, int>();
            Dictionary<int, int> bucketExact = new Dictionary<int, int>();
            Dictionary<int, int> fallbackCounts = new Dictionary<int, int>();
            Dictionary<int, int> fallbackExact = new Dictionary<int, int>();

            for (int y = 0; y < height; y += stepY)
            {
                int row = y * width;
                for (int x = 0; x < width; x += stepX)
                {
                    int idx = row + x;
                    if (idx >= pixels.Length)
                        continue;

                    int px = pixels[idx] & 0x00FFFFFF;
                    int pr = (px >> 16) & 0xFF;
                    int pg = (px >> 8) & 0xFF;
                    int pb = px & 0xFF;
                    int key = ((pr & 0xFC) << 16) | ((pg & 0xFC) << 8) | (pb & 0xFC);

                    int cur;
                    if (pr <= maxBgChannel && pg <= maxBgChannel && pb <= maxBgChannel)
                    {
                        if (bucketCounts.TryGetValue(key, out cur))
                            bucketCounts[key] = cur + 1;
                        else
                        {
                            bucketCounts[key] = 1;
                            bucketExact[key] = px;
                        }
                    }

                    if (fallbackCounts.TryGetValue(key, out cur))
                        fallbackCounts[key] = cur + 1;
                    else
                    {
                        fallbackCounts[key] = 1;
                        fallbackExact[key] = px;
                    }
                }
            }

            Dictionary<int, int> activeCounts = bucketCounts.Count > 0 ? bucketCounts : fallbackCounts;
            Dictionary<int, int> activeExact = bucketCounts.Count > 0 ? bucketExact : fallbackExact;

            if (activeCounts.Count == 0)
                return 0xFF000000u;

            int bestKey = 0;
            int bestVotes = -1;
            int bestLum = int.MaxValue;

            foreach (KeyValuePair<int, int> kv in activeCounts)
            {
                int k = kv.Key;
                int lum = ((k >> 16) & 0xFF) + ((k >> 8) & 0xFF) + (k & 0xFF);
                if (kv.Value > bestVotes || (kv.Value == bestVotes && lum < bestLum))
                {
                    bestVotes = kv.Value;
                    bestLum = lum;
                    bestKey = k;
                }
            }

            int bestSample = activeExact[bestKey];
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

        public static void DrawRoundedBorder(
            int[] pixels,
            int width,
            int height,
            int cornerRadiusPx,
            int borderWidthPx,
            uint colorStartArgb,
            uint colorEndArgb)
        {
            DrawRoundedBorderStrided(pixels, width, height, width, cornerRadiusPx, borderWidthPx, colorStartArgb, colorEndArgb);
        }

        public static void DrawRoundedBorderStrided(
            int[] pixels,
            int width,
            int height,
            int stride,
            int cornerRadiusPx,
            int borderWidthPx,
            uint colorStartArgb,
            uint colorEndArgb)
        {
            if (pixels == null || width <= 2 || height <= 2 || stride < width || borderWidthPx <= 0)
                return;

            int bw = Math.Min(borderWidthPx, Math.Min(width / 2, height / 2));
            int r = Math.Min(Math.Max(0, cornerRadiusPx), Math.Min(width / 2, height / 2));

            double sa = ((colorStartArgb >> 24) & 0xFFu) / 255.0;
            double sr = (colorStartArgb >> 16) & 0xFFu;
            double sg = (colorStartArgb >> 8) & 0xFFu;
            double sb = colorStartArgb & 0xFFu;

            double ea = ((colorEndArgb >> 24) & 0xFFu) / 255.0;
            double er = (colorEndArgb >> 16) & 0xFFu;
            double eg = (colorEndArgb >> 8) & 0xFFu;
            double eb = colorEndArgb & 0xFFu;

            if (sa <= 0.001 && ea <= 0.001)
                return;

            double invDenom = 1.0 / Math.Max(1.0, (width - 1) + (height - 1));
            int cornerBox = Math.Min(r + bw + 1, Math.Min(width / 2, height / 2));
            int midXStart = cornerBox;
            int midXEnd = Math.Max(midXStart, width - cornerBox);
            int midYStart = cornerBox;
            int midYEnd = Math.Max(midYStart, height - cornerBox);

            // 1. Fast straight horizontal edges (zero Math.Sqrt, only `bw` rows top & bottom).
            for (int y = 0; y < bw; y++)
            {
                int topRow = y * stride;
                int botY = height - 1 - y;
                int botRow = botY * stride;
                for (int x = midXStart; x < midXEnd; x++)
                {
                    BlendSolidBorderPixel(pixels, topRow + x, x, y, height, invDenom, 1.0, sa, sr, sg, sb, ea, er, eg, eb);
                    BlendSolidBorderPixel(pixels, botRow + x, x, botY, height, invDenom, 1.0, sa, sr, sg, sb, ea, er, eg, eb);
                }
            }

            // 2. Fast straight vertical edges (zero Math.Sqrt, only `bw` columns left & right).
            for (int y = midYStart; y < midYEnd; y++)
            {
                int row = y * stride;
                for (int x = 0; x < bw; x++)
                {
                    int rightX = width - 1 - x;
                    BlendSolidBorderPixel(pixels, row + x, x, y, height, invDenom, 1.0, sa, sr, sg, sb, ea, er, eg, eb);
                    BlendSolidBorderPixel(pixels, row + rightX, rightX, y, height, invDenom, 1.0, sa, sr, sg, sb, ea, er, eg, eb);
                }
            }

            // 3. Smooth SDF rounded corners ONLY on the 4 tiny cornerBox x cornerBox squares (~576 pixels total).
            double halfW = width * 0.5;
            double halfH = height * 0.5;
            double innerHalfW = Math.Max(0.0, halfW - r);
            double innerHalfH = Math.Max(0.0, halfH - r);

            for (int dy = 0; dy < cornerBox; dy++)
            {
                int topY = dy;
                int botY = height - 1 - dy;
                double pyTop = Math.Abs((topY + 0.5) - halfH) - innerHalfH;
                double qyTop = pyTop > 0.0 ? pyTop : 0.0;
                double pyBot = Math.Abs((botY + 0.5) - halfH) - innerHalfH;
                double qyBot = pyBot > 0.0 ? pyBot : 0.0;

                int topRow = topY * stride;
                int botRow = botY * stride;

                for (int dx = 0; dx < cornerBox; dx++)
                {
                    int leftX = dx;
                    int rightX = width - 1 - dx;

                    BlendBorderPixel(pixels, topRow + leftX, leftX, topY, height, halfW, innerHalfW, r, bw, pyTop, qyTop, invDenom, sa, sr, sg, sb, ea, er, eg, eb);
                    BlendBorderPixel(pixels, topRow + rightX, rightX, topY, height, halfW, innerHalfW, r, bw, pyTop, qyTop, invDenom, sa, sr, sg, sb, ea, er, eg, eb);
                    if (botY != topY)
                    {
                        BlendBorderPixel(pixels, botRow + leftX, leftX, botY, height, halfW, innerHalfW, r, bw, pyBot, qyBot, invDenom, sa, sr, sg, sb, ea, er, eg, eb);
                        BlendBorderPixel(pixels, botRow + rightX, rightX, botY, height, halfW, innerHalfW, r, bw, pyBot, qyBot, invDenom, sa, sr, sg, sb, ea, er, eg, eb);
                    }
                }
            }
        }

        private static void BlendSolidBorderPixel(
            int[] pixels,
            int index,
            int x,
            int y,
            int height,
            double invDenom,
            double cov,
            double sa, double sr, double sg, double sb,
            double ea, double er, double eg, double eb)
        {
            double t = ClampDouble((x + (height - 1 - y)) * invDenom, 0.0, 1.0);
            double alpha = (sa + (ea - sa) * t) * cov;
            if (alpha <= 0.001)
                return;

            double br = sr + (er - sr) * t;
            double bg = sg + (eg - sg) * t;
            double bb = sb + (eb - sb) * t;

            if (alpha >= 0.999)
            {
                int rInt = (int)(br + 0.5);
                int gInt = (int)(bg + 0.5);
                int bInt = (int)(bb + 0.5);
                pixels[index] = unchecked((int)0xFF000000) | (rInt << 16) | (gInt << 8) | bInt;
                return;
            }

            int dst = pixels[index];
            double dstA = ((dst >> 24) & 0xFF) / 255.0;
            double dstR = (dst >> 16) & 0xFF;
            double dstG = (dst >> 8) & 0xFF;
            double dstB = dst & 0xFF;

            double invA = 1.0 - alpha;
            int outA = (int)(ClampDouble((alpha + dstA * invA) * 255.0, 0.0, 255.0) + 0.5);
            int outR = (int)(ClampDouble(br * alpha + dstR * invA, 0.0, 255.0) + 0.5);
            int outG = (int)(ClampDouble(bg * alpha + dstG * invA, 0.0, 255.0) + 0.5);
            int outB = (int)(ClampDouble(bb * alpha + dstB * invA, 0.0, 255.0) + 0.5);

            if (outR > outA) outR = outA;
            if (outG > outA) outG = outA;
            if (outB > outA) outB = outA;

            pixels[index] = (outA << 24) | (outR << 16) | (outG << 8) | outB;
        }

        private static void BlendBorderPixel(
            int[] pixels,
            int index,
            int x,
            int y,
            int height,
            double halfW,
            double innerHalfW,
            int r,
            int bw,
            double py,
            double qy,
            double invDenom,
            double sa, double sr, double sg, double sb,
            double ea, double er, double eg, double eb)
        {
            double px = Math.Abs((x + 0.5) - halfW) - innerHalfW;
            double qx = px > 0.0 ? px : 0.0;
            double outside = Math.Sqrt(qx * qx + qy * qy);
            double inside = Math.Min(Math.Max(px, py), 0.0);
            double sdf = outside + inside - r;

            if (sdf > 0.5 || sdf < -(bw + 0.5))
                return;

            double innerCov = ClampDouble(sdf + bw + 0.5, 0.0, 1.0);
            double outerCov = ClampDouble(0.5 - sdf, 0.0, 1.0);
            double cov = innerCov < outerCov ? innerCov : outerCov;
            if (cov <= 0.001)
                return;

            BlendSolidBorderPixel(pixels, index, x, y, height, invDenom, cov, sa, sr, sg, sb, ea, er, eg, eb);
        }

        public static void ApplyRoundedCornerMask(int[] pixels, int width, int height, int radius)
        {
            ApplyRoundedCornerMaskStrided(pixels, width, height, width, radius);
        }

        public static void ApplyRoundedCornerMaskStrided(int[] pixels, int width, int height, int stride, int radius)
        {
            if (pixels == null || width <= 0 || height <= 0 || stride < width || radius <= 0)
                return;

            int r = Math.Min(radius, Math.Min(width / 2, height / 2));
            if (r <= 0)
                return;

            double rDouble = r;
            int box = r + 1;

            for (int dy = 0; dy < box; dy++)
            {
                double cy = (r - 0.5) - dy;
                int topRow = dy * stride;
                int botRow = (height - 1 - dy) * stride;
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
                        pixels[topRow + dx] = 0;
                        pixels[topRow + (width - 1 - dx)] = 0;
                        pixels[botRow + dx] = 0;
                        pixels[botRow + (width - 1 - dx)] = 0;
                    }
                    else
                    {
                        ScalePixelCoverage(pixels, topRow + dx, cov);
                        ScalePixelCoverage(pixels, topRow + (width - 1 - dx), cov);
                        ScalePixelCoverage(pixels, botRow + dx, cov);
                        ScalePixelCoverage(pixels, botRow + (width - 1 - dx), cov);
                    }
                }
            }
        }

        public static void BlitCropOrPad(int[] src, int srcW, int srcH, int[] dst, int dstW, int dstH, uint fillPremul)
        {
            BlitCropOrPadStrided(src, srcW, srcH, dst, dstW, dstH, dstW, fillPremul);
        }

        public static void BlitCropOrPadStrided(int[] src, int srcW, int srcH, int[] dst, int dstW, int dstH, int dstStride, uint fillPremul)
        {
            if (dst == null || dstW <= 0 || dstH <= 0 || dstStride < dstW)
                return;

            int fill = unchecked((int)fillPremul);
            if (src == null || srcW <= 0 || srcH <= 0)
            {
                for (int y = 0; y < dstH; y++)
                {
                    int row = y * dstStride;
                    for (int x = 0; x < dstW; x++)
                        dst[row + x] = fill;
                }
                return;
            }

            int copyW = Math.Min(srcW, dstW);
            int copyH = Math.Min(srcH, dstH);

            for (int y = 0; y < copyH; y++)
            {
                int srcRow = y * srcW;
                int dstRow = y * dstStride;
                Array.Copy(src, srcRow, dst, dstRow, copyW);
                for (int x = copyW; x < dstW; x++)
                {
                    dst[dstRow + x] = fill;
                }
            }

            for (int y = copyH; y < dstH; y++)
            {
                int dstRow = y * dstStride;
                for (int x = 0; x < dstW; x++)
                {
                    dst[dstRow + x] = fill;
                }
            }
        }

        public static void BlitStretchNearest(int[] src, int srcW, int srcH, int[] dst, int dstW, int dstH)
        {
            BlitStretchNearestStrided(src, srcW, srcH, dst, dstW, dstH, dstW);
        }

        public static void BlitStretchNearestStrided(int[] src, int srcW, int srcH, int[] dst, int dstW, int dstH, int dstStride)
        {
            if (src == null || dst == null || srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0 || dstStride < dstW)
                return;

            for (int y = 0; y < dstH; y++)
            {
                int sy = (int)(((long)y * srcH) / dstH);
                int srcRow = sy * srcW;
                int dstRow = y * dstStride;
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
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
        private const uint PW_RENDERFULLCONTENT = 0x00000002;
        private const uint SRCCOPY = 0x00CC0020;
        private const uint DIB_RGB_COLORS = 0;
        private const uint BI_RGB = 0;

        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int DwmGetWindowAttributeInt(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        public static int GetSystemBackdropType(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return 0;
            int val = 0;
            int hr = DwmGetWindowAttributeInt(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, out val, sizeof(int));
            return hr == 0 ? val : 0;
        }

        // Windows 11 DWM backdrops (2=Mica, 3=Acrylic, 4=Tabbed) already render frosted composited frames;
        // applying clear-glass opacity on top would double-dim and revert the theme look during animation.
        public static double ResolveEffectiveOpacity(double configuredOpacity, int systemBackdropType)
        {
            if (systemBackdropType >= 2)
                return 1.0;
            return configuredOpacity;
        }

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

                int backdropType = GetSystemBackdropType(target.Handle);
                double effectiveOpacity = ResolveEffectiveOpacity(target.Opacity, backdropType);
                int[] pixels = new int[w * h];
                bool captured = false;

                // Use PrintWindow(PW_RENDERFULLCONTENT) ONLY for clear translucent windows (e.g. WezTerm 0.7 without Acrylic)
                // so wallpaper isn't baked in. Opaque and Acrylic-frosted windows use ~1ms BitBlt (zero wallpaper bleed
                // because rounded corners are cleanly masked in alpha, and 10-30x faster capture for 4-window layouts).
                if (effectiveOpacity < 0.995)
                {
                    captured = PrintWindow(target.Handle, memDc, PW_RENDERFULLCONTENT);
                    if (captured)
                    {
                        Marshal.Copy(bits, pixels, 0, pixels.Length);
                        if (!HasVisibleContent(pixels))
                            captured = false;
                    }
                }

                if (!captured)
                {
                    if (!BitBlt(memDc, 0, 0, w, h, screenDc, target.VisualRect.X, target.VisualRect.Y, SRCCOPY))
                        return null;
                    Marshal.Copy(bits, pixels, 0, pixels.Length);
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
