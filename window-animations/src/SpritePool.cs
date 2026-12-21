using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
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
        private const uint LWA_ALPHA = 0x00000002;

        private const int WM_PAINT = 0x000F;
        private const int WM_ERASEBKGND = 0x0014;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;

        private const int SW_HIDE = 0;
        private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_DONOTROUND = 1;
        private const int DWMWCP_ROUND = 2;

        private const int COLORONCOLOR = 3;
        private const int HALFTONE = 4;
        private const uint SRCCOPY = 0x00CC0020;

        private CapturedSpriteBitmap _bitmap;
        private StretchMode _stretchMode = StretchMode.Halftone;
        private bool _roundedCorners = true;
        private bool _disposed;

        public IntRect CurrentRect { get; internal set; }
        public bool IsVisible { get; internal set; }
        public IntPtr Hwnd { get { return Handle; } }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public bool fErase;
            public RECT rcPaint;
            public bool fRestore;
            public bool fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] rgbReserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);

        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

        [DllImport("user32.dll")]
        private static extern bool UpdateWindow(IntPtr hWnd);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern int SetStretchBltMode(IntPtr hdc, int iStretchMode);

        [DllImport("gdi32.dll")]
        private static extern bool SetBrushOrgEx(IntPtr hdc, int nXOrg, int nYOrg, out POINT lppt);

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

        [DllImport("gdi32.dll")]
        private static extern bool StretchBlt(
            IntPtr hdcDest,
            int nXOriginDest,
            int nYOriginDest,
            int nWidthDest,
            int nHeightDest,
            IntPtr hdcSrc,
            int nXOriginSrc,
            int nYOriginSrc,
            int nWidthSrc,
            int nHeightSrc,
            uint dwRop);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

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

            SetLayeredWindowAttributes(Handle, 0, 255, LWA_ALPHA);
            int disableTransitions = 1;
            DwmSetWindowAttribute(Handle, DWMWA_TRANSITIONS_FORCEDISABLED, ref disableTransitions, sizeof(int));
            ApplyCornerStyle(true);
            ShowWindow(Handle, SW_HIDE);
            IsVisible = false;
        }

        public void AttachBitmap(CapturedSpriteBitmap bmp, StretchMode mode, bool roundedCorners)
        {
            ReleaseBitmap();
            _bitmap = bmp;
            _stretchMode = mode;
            if (_roundedCorners != roundedCorners)
            {
                _roundedCorners = roundedCorners;
                ApplyCornerStyle(roundedCorners);
            }
            if (Handle != IntPtr.Zero)
                InvalidateRect(Handle, IntPtr.Zero, false);
        }

        public void ForceRepaintNow()
        {
            if (_disposed || Handle == IntPtr.Zero)
                return;
            InvalidateRect(Handle, IntPtr.Zero, false);
            UpdateWindow(Handle);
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
        }

        private void ApplyCornerStyle(bool rounded)
        {
            if (Handle == IntPtr.Zero)
                return;
            int pref = rounded ? DWMWCP_ROUND : DWMWCP_DONOTROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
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
            if (m.Msg == WM_ERASEBKGND)
            {
                m.Result = new IntPtr(1);
                return;
            }
            if (m.Msg == WM_PAINT)
            {
                PaintSprite();
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        private void PaintSprite()
        {
            PAINTSTRUCT ps;
            IntPtr hdc = BeginPaint(Handle, out ps);
            if (hdc == IntPtr.Zero)
                return;

            try
            {
                CapturedSpriteBitmap bmp = _bitmap;
                if (bmp == null || bmp.HBitmap == IntPtr.Zero || bmp.Width <= 0 || bmp.Height <= 0)
                    return;

                RECT client;
                if (!GetClientRect(Handle, out client))
                    return;

                int dstW = client.Right - client.Left;
                int dstH = client.Bottom - client.Top;
                if (dstW <= 0 || dstH <= 0)
                    return;

                IntPtr srcDc = CreateCompatibleDC(hdc);
                if (srcDc == IntPtr.Zero)
                    return;

                IntPtr oldObj = SelectObject(srcDc, bmp.HBitmap);
                try
                {
                    if (dstW == bmp.Width && dstH == bmp.Height)
                    {
                        BitBlt(hdc, 0, 0, dstW, dstH, srcDc, 0, 0, SRCCOPY);
                    }
                    else
                    {
                        if (_stretchMode == StretchMode.Halftone)
                        {
                            SetStretchBltMode(hdc, HALFTONE);
                            POINT prevOrg;
                            SetBrushOrgEx(hdc, 0, 0, out prevOrg);
                        }
                        else
                        {
                            SetStretchBltMode(hdc, COLORONCOLOR);
                        }

                        StretchBlt(hdc, 0, 0, dstW, dstH, srcDc, 0, 0, bmp.Width, bmp.Height, SRCCOPY);
                    }
                }
                finally
                {
                    SelectObject(srcDc, oldObj);
                    DeleteDC(srcDc);
                }
            }
            finally
            {
                EndPaint(Handle, ref ps);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Hide();
            ReleaseBitmap();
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
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_NOCOPYBITS = 0x0100;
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

            List<SpriteWindow> resizedSprites = new List<SpriteWindow>();
            IntPtr hdwp = BeginDeferWindowPos(orderedBackToFront.Count);
            IntPtr insertAfter = HWND_TOP;

            // Walk front-to-back so the last item (focused window) sits at HWND_TOP and siblings chain below it.
            for (int i = orderedBackToFront.Count - 1; i >= 0; i--)
            {
                SpriteWindow sprite = orderedBackToFront[i].Key;
                IntRect rect = orderedBackToFront[i].Value;
                if (sprite == null || sprite.Hwnd == IntPtr.Zero || rect.IsEmpty)
                    continue;

                bool sameSize = sprite.IsVisible &&
                                sprite.CurrentRect.Width == rect.Width &&
                                sprite.CurrentRect.Height == rect.Height;

                uint flags = SWP_NOACTIVATE | SWP_SHOWWINDOW;
                if (sameSize)
                {
                    flags |= SWP_NOSIZE;
                }
                else
                {
                    flags |= SWP_NOCOPYBITS;
                    resizedSprites.Add(sprite);
                }

                if (hdwp != IntPtr.Zero)
                {
                    hdwp = DeferWindowPos(hdwp, sprite.Hwnd, insertAfter, rect.X, rect.Y, rect.Width, rect.Height, flags);
                }
                else
                {
                    SetWindowPos(sprite.Hwnd, insertAfter, rect.X, rect.Y, rect.Width, rect.Height, flags);
                }

                insertAfter = sprite.Hwnd;
                sprite.CurrentRect = rect;
                sprite.IsVisible = true;
            }

            if (hdwp != IntPtr.Zero)
            {
                EndDeferWindowPos(hdwp);
            }

            if (forceInitialPaint)
            {
                for (int i = 0; i < orderedBackToFront.Count; i++)
                {
                    if (orderedBackToFront[i].Key != null)
                        orderedBackToFront[i].Key.ForceRepaintNow();
                }
            }
            else
            {
                for (int i = 0; i < resizedSprites.Count; i++)
                {
                    resizedSprites[i].ForceRepaintNow();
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
