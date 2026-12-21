using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GlazeWindowAnimations
{
    public sealed class SpriteWindow : NativeWindow, IDisposable
    {
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_LAYERED = 0x00080000;

        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;

        private const int SW_HIDE = 0;
        private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_DONOTROUND = 1;

        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;
        private const int ULW_ALPHA = 0x00000002;
        private const uint DIB_RGB_COLORS = 0;
        private const uint BI_RGB = 0;

        private CapturedSpriteBitmap _bitmap;
        private ResizeMode _resizeMode = ResizeMode.Crop;
        private int _cornerRadiusPx = 8;
        private bool _borderEnabled;
        private int _borderWidthPx;
        private uint _borderStartArgb;
        private uint _borderEndArgb;

        // Reusable top-down 32bpp premultiplied DIBSection for zero-flicker UpdateLayeredWindow
        private IntPtr _memDc = IntPtr.Zero;
        private IntPtr _hBitmap = IntPtr.Zero;
        private IntPtr _oldBitmap = IntPtr.Zero;
        private IntPtr _dibBits = IntPtr.Zero;
        private int _surfaceWidth;
        private int _surfaceHeight;
        private int[] _scratchBuffer;
        private bool _disposed;

        public IntRect CurrentRect { get; internal set; }
        public bool IsVisible { get; internal set; }
        internal bool SurfacePrepared { get; set; }
        public bool IsTranslucent { get { return _bitmap != null && _bitmap.Opacity < 0.995; } }
        public IntPtr Hwnd { get { return Handle; } }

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

        [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow", SetLastError = true)]
        private static extern bool UpdateLayeredWindowSizeOnly(
            IntPtr hwnd,
            IntPtr hdcDst,
            IntPtr pptDstNull,
            ref SIZE psize,
            IntPtr hdcSrc,
            ref POINT pptSrc,
            int crKey,
            ref BLENDFUNCTION pblend,
            int dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(
            IntPtr hdc,
            ref BITMAPINFO pbmi,
            uint iUsage,
            out IntPtr ppvBits,
            IntPtr hSection,
            uint dwOffset);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        public SpriteWindow()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "GlazeWM Window Animation Sprite";
            cp.Style = WS_POPUP;
            // Non-topmost + WS_EX_LAYERED|WS_EX_TRANSPARENT: click-through across processes, above tiled windows, below Zebar/focus-trail.
            cp.ExStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED;
            cp.X = -32000;
            cp.Y = -32000;
            cp.Width = 1;
            cp.Height = 1;
            CreateHandle(cp);

            int disableTransitions = 1;
            DwmSetWindowAttribute(Handle, DWMWA_TRANSITIONS_FORCEDISABLED, ref disableTransitions, sizeof(int));
            // Per-pixel alpha channel renders antialiased rounded corners without DWM double-clipping.
            int noDwmRound = DWMWCP_DONOTROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref noDwmRound, sizeof(int));

            ShowWindow(Handle, SW_HIDE);
            IsVisible = false;
        }

        public void AttachBitmap(
            CapturedSpriteBitmap bmp,
            ResizeMode resizeMode,
            int cornerRadiusPx,
            bool borderEnabled,
            int borderWidthPx,
            uint borderStartArgb,
            uint borderEndArgb)
        {
            ReleaseBitmap();
            _bitmap = bmp;
            _resizeMode = resizeMode;
            _cornerRadiusPx = Math.Max(0, cornerRadiusPx);
            _borderEnabled = borderEnabled && borderWidthPx > 0;
            _borderWidthPx = Math.Max(0, borderWidthPx);
            _borderStartArgb = borderStartArgb;
            _borderEndArgb = borderEndArgb;
            SurfacePrepared = false;
        }

        public void UpdateBorderStyle(bool borderEnabled, int borderWidthPx, uint borderStartArgb, uint borderEndArgb)
        {
            _borderEnabled = borderEnabled && borderWidthPx > 0;
            _borderWidthPx = Math.Max(0, borderWidthPx);
            _borderStartArgb = borderStartArgb;
            _borderEndArgb = borderEndArgb;
            SurfacePrepared = false;
        }

        public void ReleaseBitmap()
        {
            if (_bitmap != null)
            {
                _bitmap.Dispose();
                _bitmap = null;
            }
        }

        public void Hide()
        {
            if (_disposed || Handle == IntPtr.Zero)
                return;

            if (IsVisible)
            {
                ShowWindow(Handle, SW_HIDE);
                IsVisible = false;
            }
            CurrentRect = new IntRect(0, 0, 0, 0);
            SurfacePrepared = false;
        }

        public void ReserveSurface(int maxWidth, int maxHeight)
        {
            if (_disposed || Handle == IntPtr.Zero || maxWidth <= 0 || maxHeight <= 0)
                return;
            EnsureSurface(maxWidth, maxHeight);
            int needed = _surfaceWidth * _surfaceHeight;
            if (_scratchBuffer == null || _scratchBuffer.Length < needed)
                _scratchBuffer = new int[needed];
        }

        internal bool EnsureSurfaceForRect(IntRect rect)
        {
            if (_disposed || Handle == IntPtr.Zero || _bitmap == null || _bitmap.Pixels == null || rect.IsEmpty)
                return false;
            if (!EnsureSurface(rect.Width, rect.Height))
                return false;
            int needed = rect.Height * _surfaceWidth;
            if (_scratchBuffer == null || _scratchBuffer.Length < needed)
                _scratchBuffer = new int[_surfaceWidth * _surfaceHeight];
            return true;
        }

        // Pure CPU pixel work (thread-safe across distinct SpriteWindow instances for Parallel.For).
        internal void RenderSurfacePixels(IntRect rect)
        {
            int dstW = rect.Width;
            int dstH = rect.Height;
            int stride = _surfaceWidth;

            if (dstW == _bitmap.Width && dstH == _bitmap.Height && stride == dstW)
            {
                Array.Copy(_bitmap.Pixels, 0, _scratchBuffer, 0, dstW * dstH);
            }
            else if (_resizeMode == ResizeMode.Stretch)
            {
                PixelSurfaceOps.BlitStretchNearestStrided(_bitmap.Pixels, _bitmap.Width, _bitmap.Height, _scratchBuffer, dstW, dstH, stride);
            }
            else
            {
                PixelSurfaceOps.BlitCropOrPadStrided(
                    _bitmap.Pixels,
                    _bitmap.Width,
                    _bitmap.Height,
                    _scratchBuffer,
                    dstW,
                    dstH,
                    stride,
                    _bitmap.BackgroundPremul);
            }

            if (_borderEnabled && _borderWidthPx > 0)
            {
                PixelSurfaceOps.DrawRoundedBorderStrided(
                    _scratchBuffer,
                    dstW,
                    dstH,
                    stride,
                    _cornerRadiusPx,
                    _borderWidthPx,
                    _borderStartArgb,
                    _borderEndArgb);
            }

            if (_cornerRadiusPx > 0)
            {
                PixelSurfaceOps.ApplyRoundedCornerMaskStrided(_scratchBuffer, dstW, dstH, stride, _cornerRadiusPx);
            }
        }

        // Single contiguous Marshal.Copy + UpdateLayeredWindow (must run on UI thread).
        // When keepCurrentPosition is true, passes pptDst=NULL so ALL sprites move (X,Y) atomically together in EndDeferWindowPos.
        internal bool FlushPreparedSurface(IntRect rect, bool keepCurrentPosition)
        {
            int dstW = rect.Width;
            int dstH = rect.Height;
            Marshal.Copy(_scratchBuffer, 0, _dibBits, dstH * _surfaceWidth);

            SIZE sz = new SIZE(dstW, dstH);
            POINT ptSrc = new POINT(0, 0);
            BLENDFUNCTION blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AC_SRC_ALPHA
            };

            bool ok;
            if (keepCurrentPosition && IsVisible)
            {
                ok = UpdateLayeredWindowSizeOnly(Handle, IntPtr.Zero, IntPtr.Zero, ref sz, _memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
            }
            else
            {
                POINT ptDst = new POINT(rect.X, rect.Y);
                ok = UpdateLayeredWindow(Handle, IntPtr.Zero, ref ptDst, ref sz, _memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
                if (ok)
                    CurrentRect = rect;
            }

            if (ok)
            {
                SurfacePrepared = true;
            }
            return ok;
        }

        internal bool PresentSurface(IntRect rect)
        {
            if (!EnsureSurfaceForRect(rect))
                return false;
            RenderSurfacePixels(rect);
            return FlushPreparedSurface(rect, false);
        }

        private bool EnsureSurface(int requiredWidth, int requiredHeight)
        {
            if (_memDc != IntPtr.Zero && _dibBits != IntPtr.Zero &&
                requiredWidth <= _surfaceWidth && requiredHeight <= _surfaceHeight)
            {
                return true;
            }

            int newWidth = Math.Max(_surfaceWidth, RoundUp64(requiredWidth));
            int newHeight = Math.Max(_surfaceHeight, RoundUp64(requiredHeight));
            ReleaseSurface();

            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                return false;

            try
            {
                _memDc = CreateCompatibleDC(screenDc);
                if (_memDc == IntPtr.Zero)
                    return false;

                BITMAPINFO bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = newWidth;
                bmi.bmiHeader.biHeight = -newHeight; // top-down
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
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void ReleaseSurface()
        {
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

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Hide();
            ReleaseBitmap();
            ReleaseSurface();
            _scratchBuffer = null;
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }

    public sealed class SpritePool : IDisposable
    {
        private const int MaxPoolSize = 16;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private static readonly IntPtr HWND_TOP = IntPtr.Zero;

        private readonly List<SpriteWindow> _all = new List<SpriteWindow>();
        private readonly HashSet<SpriteWindow> _inUse = new HashSet<SpriteWindow>();
        private bool _disposed;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr BeginDeferWindowPos(int nNumWindows);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr DeferWindowPos(
            IntPtr hWinPosInfo,
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EndDeferWindowPos(IntPtr hWinPosInfo);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags);

        public SpriteWindow Acquire()
        {
            if (_disposed)
                throw new ObjectDisposedException("SpritePool");

            for (int i = 0; i < _all.Count; i++)
            {
                if (!_inUse.Contains(_all[i]))
                {
                    _inUse.Add(_all[i]);
                    return _all[i];
                }
            }

            if (_all.Count >= MaxPoolSize)
                return null;

            SpriteWindow created = new SpriteWindow();
            _all.Add(created);
            _inUse.Add(created);
            return created;
        }

        public void Release(SpriteWindow sprite)
        {
            if (sprite == null)
                return;
            sprite.Hide();
            sprite.ReleaseBitmap();
            _inUse.Remove(sprite);
        }

        public void ReleaseAll()
        {
            for (int i = 0; i < _all.Count; i++)
            {
                _all[i].Hide();
                _all[i].ReleaseBitmap();
            }
            _inUse.Clear();
        }

        public static void CommitBatch(List<KeyValuePair<SpriteWindow, IntRect>> orderedBackToFront, bool forceInitialPaint)
        {
            if (orderedBackToFront == null || orderedBackToFront.Count == 0)
                return;

            bool[] updatedByUlw = new bool[orderedBackToFront.Count];
            List<int> toRenderIndices = new List<int>(orderedBackToFront.Count);

            // Step 1 (UI thread): Identify sprites whose size changed and ensure their DIB surfaces exist.
            for (int i = 0; i < orderedBackToFront.Count; i++)
            {
                SpriteWindow sprite = orderedBackToFront[i].Key;
                IntRect rect = orderedBackToFront[i].Value;
                if (sprite == null || sprite.Hwnd == IntPtr.Zero || rect.IsEmpty)
                    continue;

                bool alreadyReady = (sprite.IsVisible || sprite.SurfacePrepared) &&
                                    sprite.CurrentRect.Width == rect.Width &&
                                    sprite.CurrentRect.Height == rect.Height;

                if (forceInitialPaint || !alreadyReady)
                {
                    if (sprite.EnsureSurfaceForRect(rect))
                        toRenderIndices.Add(i);
                }
                else if (!sprite.IsVisible && sprite.SurfacePrepared && sprite.CurrentRect.Equals(rect))
                {
                    updatedByUlw[i] = true;
                }
            }

            // Step 2 (Parallel CPU): Prepare all resized pixel buffers simultaneously across CPU cores (<0.5ms).
            if (toRenderIndices.Count == 1)
            {
                int idx = toRenderIndices[0];
                orderedBackToFront[idx].Key.RenderSurfacePixels(orderedBackToFront[idx].Value);
            }
            else if (toRenderIndices.Count > 1)
            {
                Parallel.For(0, toRenderIndices.Count, delegate(int k)
                {
                    int idx = toRenderIndices[k];
                    orderedBackToFront[idx].Key.RenderSurfacePixels(orderedBackToFront[idx].Value);
                });
            }

            // Step 3 (UI thread): Upload resized surfaces WITHOUT moving (X,Y) on visible sprites, so Step 4 moves
            // ALL sprites (resized + equal-size) to their new (X,Y) and Z-order atomically in ONE EndDeferWindowPos call!
            for (int k = 0; k < toRenderIndices.Count; k++)
            {
                int idx = toRenderIndices[k];
                SpriteWindow sp = orderedBackToFront[idx].Key;
                bool keepPos = sp.IsVisible;
                if (sp.FlushPreparedSurface(orderedBackToFront[idx].Value, keepPos) && !keepPos)
                {
                    updatedByUlw[idx] = true;
                }
            }

            // Apply atomic Z-order (focused sprite at HWND_TOP, siblings chained behind it) and GPU moves.
            IntPtr hdwp = BeginDeferWindowPos(orderedBackToFront.Count);
            IntPtr insertAfter = HWND_TOP;
            bool deferFailed = hdwp == IntPtr.Zero;

            for (int i = orderedBackToFront.Count - 1; i >= 0; i--)
            {
                SpriteWindow sprite = orderedBackToFront[i].Key;
                IntRect rect = orderedBackToFront[i].Value;
                if (sprite == null || sprite.Hwnd == IntPtr.Zero || rect.IsEmpty)
                    continue;

                uint flags = SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOSIZE;
                if (updatedByUlw[i])
                    flags |= SWP_NOMOVE;

                if (!deferFailed)
                {
                    hdwp = DeferWindowPos(hdwp, sprite.Hwnd, insertAfter, rect.X, rect.Y, rect.Width, rect.Height, flags);
                    if (hdwp == IntPtr.Zero)
                        deferFailed = true;
                }

                insertAfter = sprite.Hwnd;
                sprite.CurrentRect = rect;
                sprite.IsVisible = true;
            }

            if (!deferFailed && hdwp != IntPtr.Zero)
            {
                EndDeferWindowPos(hdwp);
            }
            else if (deferFailed)
            {
                IntPtr fallbackAfter = HWND_TOP;
                for (int i = orderedBackToFront.Count - 1; i >= 0; i--)
                {
                    SpriteWindow sprite = orderedBackToFront[i].Key;
                    IntRect rect = orderedBackToFront[i].Value;
                    if (sprite == null || sprite.Hwnd == IntPtr.Zero || rect.IsEmpty)
                        continue;

                    uint flags = SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOSIZE;
                    if (updatedByUlw[i])
                        flags |= SWP_NOMOVE;

                    SetWindowPos(sprite.Hwnd, fallbackAfter, rect.X, rect.Y, rect.Width, rect.Height, flags);
                    fallbackAfter = sprite.Hwnd;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            for (int i = 0; i < _all.Count; i++)
            {
                _all[i].Dispose();
            }
            _all.Clear();
            _inUse.Clear();
        }
    }
}
