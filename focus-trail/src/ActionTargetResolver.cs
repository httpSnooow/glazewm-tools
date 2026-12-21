using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace FocusTrail
{
    public struct WezTermCaretData
    {
        public float RelX;
        public float RelY;
        public float PixelW;
        public float PixelH;
        public long WinId;
        public long Seq;

        public WezTermCaretData(float relX, float relY, float pixelW, float pixelH, long winId, long seq)
        {
            RelX = relX;
            RelY = relY;
            PixelW = pixelW;
            PixelH = pixelH;
            WinId = winId;
            Seq = seq;
        }

        public static bool TryParse(string json, out WezTermCaretData data)
        {
            data = new WezTermCaretData();
            if (string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> map = serializer.Deserialize<Dictionary<string, object>>(json);
                if (map == null)
                    return false;

                float rx, ry, pw, ph;
                if (!TryGetFloat(map, "relX", out rx) || !TryGetFloat(map, "relY", out ry))
                    return false;

                TryGetFloat(map, "pixelW", out pw);
                TryGetFloat(map, "pixelH", out ph);
                long winId = 0;
                long seq = 0;
                TryGetLong(map, "winId", out winId);
                TryGetLong(map, "seq", out seq);

                data = new WezTermCaretData(rx, ry, pw, ph, winId, seq);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetFloat(Dictionary<string, object> map, string key, out float result)
        {
            result = 0f;
            object value;
            if (!map.TryGetValue(key, out value) || value == null || value is bool)
                return false;

            try
            {
                double num = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(num) || double.IsInfinity(num))
                    return false;
                result = (float)num;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetLong(Dictionary<string, object> map, string key, out long result)
        {
            result = 0;
            object value;
            if (!map.TryGetValue(key, out value) || value == null || value is bool)
                return false;

            try
            {
                result = Convert.ToInt64(value, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public struct WezTermPaneJumpData
    {
        public float FromRelX;
        public float FromRelY;
        public float ToRelX;
        public float ToRelY;
        public float PixelW;
        public float PixelH;
        public long WinId;
        public long Seq;

        public WezTermPaneJumpData(
            float fromRelX,
            float fromRelY,
            float toRelX,
            float toRelY,
            float pixelW,
            float pixelH,
            long winId,
            long seq)
        {
            FromRelX = fromRelX;
            FromRelY = fromRelY;
            ToRelX = toRelX;
            ToRelY = toRelY;
            PixelW = pixelW;
            PixelH = pixelH;
            WinId = winId;
            Seq = seq;
        }

        public static bool TryParse(string json, out WezTermPaneJumpData data)
        {
            data = new WezTermPaneJumpData();
            if (string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> map = serializer.Deserialize<Dictionary<string, object>>(json);
                if (map == null)
                    return false;

                float fx, fy, tx, ty, pw, ph;
                if (!TryGetFloat(map, "fromRelX", out fx) ||
                    !TryGetFloat(map, "fromRelY", out fy) ||
                    !TryGetFloat(map, "toRelX", out tx) ||
                    !TryGetFloat(map, "toRelY", out ty))
                {
                    return false;
                }

                TryGetFloat(map, "pixelW", out pw);
                TryGetFloat(map, "pixelH", out ph);
                long winId = 0;
                long seq = 0;
                TryGetLong(map, "winId", out winId);
                TryGetLong(map, "seq", out seq);

                data = new WezTermPaneJumpData(fx, fy, tx, ty, pw, ph, winId, seq);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetFloat(Dictionary<string, object> map, string key, out float result)
        {
            result = 0f;
            object value;
            if (!map.TryGetValue(key, out value) || value == null || value is bool)
                return false;

            try
            {
                double num = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(num) || double.IsInfinity(num))
                    return false;
                result = (float)num;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetLong(Dictionary<string, object> map, string key, out long result)
        {
            result = 0;
            object value;
            if (!map.TryGetValue(key, out value) || value == null || value is bool)
                return false;

            try
            {
                result = Convert.ToInt64(value, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public static class ActionTargetMath
    {
        public static bool CanQueryWin32Caret(FocusContainer container)
        {
            if (container == null || container.Handle == IntPtr.Zero)
                return false;
            if (container.Width <= 0f || container.Height <= 0f)
                return false;
            return string.Equals(container.Type, "window", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsDuplicateWezTermWrite(
            long prevMtimeTicks,
            WezTermCaretData prev,
            long currMtimeTicks,
            WezTermCaretData curr)
        {
            if (prevMtimeTicks <= 0)
                return false;

            if (prevMtimeTicks != currMtimeTicks)
                return false;

            return prev.WinId == curr.WinId &&
                   prev.Seq == curr.Seq &&
                   Math.Abs(prev.RelX - curr.RelX) < 0.01f &&
                   Math.Abs(prev.RelY - curr.RelY) < 0.01f;
        }

        public static bool TryResolveWezTermScreenPoint(
            WezTermCaretData data,
            PointF2 clientOrigin,
            FocusContainer container,
            out PointF2 screenPoint)
        {
            screenPoint = new PointF2(0f, 0f);
            if (container == null || container.Width <= 0f || container.Height <= 0f)
                return false;

            if (float.IsNaN(data.RelX) || float.IsNaN(data.RelY) ||
                float.IsInfinity(data.RelX) || float.IsInfinity(data.RelY))
                return false;

            if (data.RelX < -8f || data.RelY < -8f ||
                data.RelX > container.Width + 24f || data.RelY > container.Height + 24f)
                return false;

            if (data.PixelW > 0f && data.PixelH > 0f)
            {
                if (Math.Abs(data.PixelW - container.Width) > 80f ||
                    Math.Abs(data.PixelH - container.Height) > 80f)
                {
                    return false;
                }
            }

            float sx = Clamp(clientOrigin.X + data.RelX, container.X + 2f, container.X + container.Width - 2f);
            float sy = Clamp(clientOrigin.Y + data.RelY, container.Y + 2f, container.Y + container.Height - 2f);
            screenPoint = new PointF2(sx, sy);
            return true;
        }

        public static bool IsDuplicateWezTermPaneJump(
            long prevMtimeTicks,
            WezTermPaneJumpData prev,
            long currMtimeTicks,
            WezTermPaneJumpData curr)
        {
            if (prevMtimeTicks <= 0)
                return false;

            if (curr.Seq > 0 && prev.WinId == curr.WinId && prev.Seq == curr.Seq)
                return true;

            if (prevMtimeTicks != currMtimeTicks)
                return false;

            return prev.WinId == curr.WinId &&
                   prev.Seq == curr.Seq &&
                   Math.Abs(prev.FromRelX - curr.FromRelX) < 0.01f &&
                   Math.Abs(prev.FromRelY - curr.FromRelY) < 0.01f &&
                   Math.Abs(prev.ToRelX - curr.ToRelX) < 0.01f &&
                   Math.Abs(prev.ToRelY - curr.ToRelY) < 0.01f;
        }

        public static bool TryResolveWezTermPaneJump(
            WezTermPaneJumpData data,
            PointF2 clientOrigin,
            FocusContainer container,
            PointF2? activeHead,
            float minDistance,
            out JumpDecision decision,
            out PointF2 targetPoint)
        {
            decision = JumpDecision.None;
            targetPoint = new PointF2(0f, 0f);

            WezTermCaretData fromData = new WezTermCaretData(data.FromRelX, data.FromRelY, data.PixelW, data.PixelH, data.WinId, data.Seq);
            WezTermCaretData toData = new WezTermCaretData(data.ToRelX, data.ToRelY, data.PixelW, data.PixelH, data.WinId, data.Seq);

            PointF2 fromPt;
            PointF2 toPt;
            if (!TryResolveWezTermScreenPoint(fromData, clientOrigin, container, out fromPt) ||
                !TryResolveWezTermScreenPoint(toData, clientOrigin, container, out toPt))
            {
                return false;
            }

            targetPoint = toPt;
            PointF2 start = activeHead.HasValue ? activeHead.Value : fromPt;
            if (PointF2.Distance(start, toPt) < minDistance)
                return false;

            decision = JumpDecision.Trigger(start, toPt);
            return true;
        }

        public static bool TrySelectUiaElementPoint(
            float left,
            float top,
            float width,
            float height,
            bool isCaretRect,
            FocusContainer container,
            out PointF2 point)
        {
            point = new PointF2(0f, 0f);
            if (container == null || container.Width <= 0f || container.Height <= 0f)
                return false;

            if (float.IsNaN(left) || float.IsNaN(top) || float.IsNaN(width) || float.IsNaN(height) ||
                float.IsInfinity(left) || float.IsInfinity(top) || float.IsInfinity(width) || float.IsInfinity(height))
            {
                return false;
            }

            if (width < 0f || height < 0f)
                return false;

            if (isCaretRect)
            {
                if (width <= 0f && height <= 0f)
                    return false;
            }
            else
            {
                if (width < 4f || height < 4f)
                    return false;

                if (width >= container.Width * 0.85f && height >= container.Height * 0.85f)
                    return false;
            }

            float cx = left + width * 0.5f;
            float cy = top + height * 0.5f;

            const float tol = 16f;
            if (cx < container.X - tol || cx > container.X + container.Width + tol ||
                cy < container.Y - tol || cy > container.Y + container.Height + tol)
            {
                return false;
            }

            point = new PointF2(
                Clamp(cx, container.X + 2f, container.X + container.Width - 2f),
                Clamp(cy, container.Y + 2f, container.Y + container.Height - 2f));
            return true;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (min > max) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }

    public sealed class ActionTrailState
    {
        private string _lastFocusedId;
        private FocusContainer _lastContainer;
        private PointF2? _lastActionPoint;

        public FocusContainer LastContainer
        {
            get { return _lastContainer; }
        }

        public void Seed(FocusContainer container, PointF2 actionPoint)
        {
            if (container == null || string.IsNullOrEmpty(container.Id))
                return;

            _lastFocusedId = container.Id;
            _lastContainer = container;
            _lastActionPoint = actionPoint;
        }

        public void UpdateLastActionPointIfSame(string containerId, PointF2 actionPoint)
        {
            if (!string.IsNullOrEmpty(containerId) &&
                string.Equals(containerId, _lastFocusedId, StringComparison.Ordinal))
            {
                _lastActionPoint = actionPoint;
            }
        }

        public JumpDecision EvaluateTransition(
            FocusContainer target,
            PointF2 resolvedTarget,
            PointF2? updatedOutgoingPoint,
            PointF2? activeHead,
            float minJumpDistance)
        {
            if (target == null || string.IsNullOrEmpty(target.Id))
                return JumpDecision.None;

            if (target.Width <= 0f || target.Height <= 0f)
                return JumpDecision.None;

            if (!string.Equals(target.Type, "window", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(target.Type, "workspace", StringComparison.OrdinalIgnoreCase))
            {
                return JumpDecision.None;
            }

            if (string.Equals(target.Id, _lastFocusedId, StringComparison.Ordinal))
                return JumpDecision.None;

            PointF2? previousPoint = _lastActionPoint;
            _lastFocusedId = target.Id;
            _lastContainer = target;
            _lastActionPoint = resolvedTarget;

            if (!previousPoint.HasValue && !updatedOutgoingPoint.HasValue && !activeHead.HasValue)
                return JumpDecision.None;

            PointF2 start = activeHead.HasValue
                ? activeHead.Value
                : (updatedOutgoingPoint.HasValue ? updatedOutgoingPoint.Value : previousPoint.Value);

            if (PointF2.Distance(start, resolvedTarget) < minJumpDistance)
                return JumpDecision.None;

            return JumpDecision.Trigger(start, resolvedTarget);
        }
    }

    public sealed class WindowsActionResolver
    {
        private readonly string _wezTermFocusPath;
        private readonly string _wezTermBlurPath;
        private readonly string _wezTermPanePath;
        private readonly object _stampLock = new object();
        private long _lastFocusMtimeTicks;
        private WezTermCaretData _lastFocusData;
        private long _lastBlurMtimeTicks;
        private WezTermCaretData _lastBlurData;
        private long _lastPaneMtimeTicks;
        private WezTermPaneJumpData _lastPaneData;
        private int _uiaInFlight;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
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
        private struct GUITHREADINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        public WindowsActionResolver(string dataDir)
        {
            _wezTermFocusPath = Path.Combine(dataDir, "wezterm-focus.json");
            _wezTermBlurPath = Path.Combine(dataDir, "wezterm-blur.json");
            _wezTermPanePath = Path.Combine(dataDir, "wezterm-pane.json");
        }

        public bool TryReadWezTermPaneJump(
            FocusContainer fallbackContainer,
            PointF2? activeHead,
            float minDistance,
            DateTime nowUtc,
            out JumpDecision decision,
            out PointF2 targetPoint,
            out FocusContainer resolvedContainer)
        {
            decision = JumpDecision.None;
            targetPoint = new PointF2(0f, 0f);
            resolvedContainer = null;

            long prevTicks;
            WezTermPaneJumpData prevData;
            lock (_stampLock)
            {
                prevTicks = _lastPaneMtimeTicks;
                prevData = _lastPaneData;
            }

            WezTermPaneJumpData data;
            long mtimeTicks;
            if (!TryReadFreshPaneFileWithRetry(_wezTermPanePath, nowUtc.AddMilliseconds(-500), out data, out mtimeTicks))
                return false;

            if (ActionTargetMath.IsDuplicateWezTermPaneJump(prevTicks, prevData, mtimeTicks, data))
                return false;

            FocusContainer container = ResolveForegroundWezTermContainer(fallbackContainer);
            if (container == null)
                return false;

            PointF2 origin = GetClientOrigin(container);
            bool triggered = ActionTargetMath.TryResolveWezTermPaneJump(
                data,
                origin,
                container,
                activeHead,
                minDistance,
                out decision,
                out targetPoint);

            // Always mark this seq as consumed so duplicate FileSystemWatcher events don't reprocess it
            lock (_stampLock)
            {
                _lastPaneMtimeTicks = mtimeTicks;
                _lastPaneData = data;
            }

            resolvedContainer = container;
            return triggered;
        }

        public PointF2? TryReadOutgoingWezTermPoint(FocusContainer prevContainer, DateTime eventUtc)
        {
            if (prevContainer == null || !IsWezTerm(prevContainer))
                return null;

            long prevTicks;
            WezTermCaretData prevData;
            lock (_stampLock)
            {
                prevTicks = _lastBlurMtimeTicks;
                prevData = _lastBlurData;
            }

            WezTermCaretData data;
            long mtimeTicks;
            if (!TryReadFreshCaretFileWithRetry(_wezTermBlurPath, eventUtc.AddMilliseconds(-700), out data, out mtimeTicks))
                return null;

            if (ActionTargetMath.IsDuplicateWezTermWrite(prevTicks, prevData, mtimeTicks, data))
                return null;

            PointF2 origin = GetClientOrigin(prevContainer);
            PointF2 pt;
            if (ActionTargetMath.TryResolveWezTermScreenPoint(data, origin, prevContainer, out pt))
            {
                lock (_stampLock)
                {
                    _lastBlurMtimeTicks = mtimeTicks;
                    _lastBlurData = data;
                }
                return pt;
            }

            return null;
        }

        public PointF2? TryGetWin32CaretForContainer(FocusContainer container)
        {
            if (!ActionTargetMath.CanQueryWin32Caret(container))
                return null;

            try
            {
                uint pid;
                uint threadId = GetWindowThreadProcessId(container.Handle, out pid);
                if (threadId == 0)
                    return null;

                GUITHREADINFO info = new GUITHREADINFO();
                info.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (!GetGUIThreadInfo(threadId, ref info))
                    return null;

                if (info.hwndCaret == IntPtr.Zero)
                    return null;

                int w = info.rcCaret.Right - info.rcCaret.Left;
                int h = info.rcCaret.Bottom - info.rcCaret.Top;
                if (h <= 0 && w <= 0)
                    return null;

                POINT ptTopLeft = new POINT { X = info.rcCaret.Left, Y = info.rcCaret.Top };
                if (!ClientToScreen(info.hwndCaret, ref ptTopLeft))
                    return null;

                PointF2 selected;
                if (ActionTargetMath.TrySelectUiaElementPoint(ptTopLeft.X, ptTopLeft.Y, Math.Max(1, w), Math.Max(1, h), true, container, out selected))
                    return selected;
            }
            catch
            {
            }

            return null;
        }

        public async Task<PointF2> ResolveTargetAsync(
            FocusContainer container,
            FocusContainer prevContainer,
            DateTime eventUtc,
            CancellationToken ct)
        {
            if (container == null)
                return new PointF2(0f, 0f);

            // Tier 1: WezTerm exact cursor cell -> physical pixel via Lua focus hook
            if (IsWezTerm(container))
            {
                bool prevWasWezTerm = IsWezTerm(prevContainer);
                PointF2? wezPt = await TryResolveWezTermFocusAsync(container, prevWasWezTerm, eventUtc, ct).ConfigureAwait(false);
                if (wezPt.HasValue)
                    return wezPt.Value;
                return container.Center;
            }

            // Tier 2: Fast Win32 native caret (<0.1ms)
            PointF2? win32Caret = TryGetWin32CaretForContainer(container);
            if (win32Caret.HasValue)
                return win32Caret.Value;

            // Tier 3: Windows UI Automation (foreground-gated, bounded concurrency, strict 55ms total budget)
            if (string.Equals(container.Type, "window", StringComparison.OrdinalIgnoreCase))
            {
                PointF2? uiaPt = await TryResolveViaUiaWithBudgetAsync(container, 55, ct).ConfigureAwait(false);
                if (uiaPt.HasValue)
                    return uiaPt.Value;
            }

            // Tier 4: Universal fallback to window/workspace center
            return container.Center;
        }

        private async Task<PointF2?> TryResolveWezTermFocusAsync(
            FocusContainer container,
            bool prevWasWezTerm,
            DateTime eventUtc,
            CancellationToken ct)
        {
            long prevTicks;
            WezTermCaretData prevData;
            lock (_stampLock)
            {
                prevTicks = _lastFocusMtimeTicks;
                prevData = _lastFocusData;
            }

            DateTime freshnessFloor = prevWasWezTerm ? eventUtc.AddMilliseconds(-80) : eventUtc.AddMilliseconds(-200);
            PointF2 origin = GetClientOrigin(container);

            for (int attempt = 0; attempt < 7; attempt++)
            {
                if (ct.IsCancellationRequested)
                    return null;

                WezTermCaretData data;
                long mtimeTicks;
                if (TryReadFreshCaretFileWithRetry(_wezTermFocusPath, freshnessFloor, out data, out mtimeTicks))
                {
                    bool isDuplicate = prevWasWezTerm && ActionTargetMath.IsDuplicateWezTermWrite(prevTicks, prevData, mtimeTicks, data);
                    if (!isDuplicate)
                    {
                        PointF2 pt;
                        if (ActionTargetMath.TryResolveWezTermScreenPoint(data, origin, container, out pt))
                        {
                            lock (_stampLock)
                            {
                                _lastFocusMtimeTicks = mtimeTicks;
                                _lastFocusData = data;
                            }
                            return pt;
                        }
                    }
                }

                if (attempt < 6)
                {
                    try
                    {
                        await Task.Delay(5, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return null;
                    }
                }
            }

            // Only allow wider fallback when previous window was NOT WezTerm (prevents stale same-size cross-reads)
            if (!prevWasWezTerm)
            {
                WezTermCaretData fallbackData;
                long fallbackTicks;
                if (TryReadFreshCaretFileWithRetry(_wezTermFocusPath, eventUtc.AddMilliseconds(-1200), out fallbackData, out fallbackTicks))
                {
                    PointF2 pt;
                    if (ActionTargetMath.TryResolveWezTermScreenPoint(fallbackData, origin, container, out pt))
                    {
                        lock (_stampLock)
                        {
                            _lastFocusMtimeTicks = fallbackTicks;
                            _lastFocusData = fallbackData;
                        }
                        return pt;
                    }
                }
            }

            return null;
        }

        private async Task<PointF2?> TryResolveViaUiaWithBudgetAsync(FocusContainer container, int totalBudgetMs, CancellationToken ct)
        {
            DateTime deadlineUtc = DateTime.UtcNow.AddMilliseconds(totalBudgetMs);

            // Wait briefly for Windows foreground HWND to settle on target window (prevents reading outgoing window's UIA element)
            if (container.Handle != IntPtr.Zero)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (ct.IsCancellationRequested)
                        return null;
                    if (GetForegroundWindow() == container.Handle)
                        break;

                    int remaining = (int)(deadlineUtc - DateTime.UtcNow).TotalMilliseconds;
                    if (remaining <= 12)
                        return null;

                    try
                    {
                        await Task.Delay(6, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return null;
                    }
                }

                if (GetForegroundWindow() != container.Handle)
                    return null;
            }

            int remainingForUia = (int)(deadlineUtc - DateTime.UtcNow).TotalMilliseconds;
            if (remainingForUia < 10)
                return null;

            // Concurrency gate: never pile up ThreadPool threads if a hung COM/elevated window stalls UIA
            if (Interlocked.CompareExchange(ref _uiaInFlight, 1, 0) != 0)
                return null;

            Task<PointF2?> uiaTask = Task.Run(() =>
            {
                try
                {
                    return TryResolveViaUia(container);
                }
                finally
                {
                    Interlocked.Exchange(ref _uiaInFlight, 0);
                }
            });

            Task delayTask = Task.Delay(remainingForUia, ct);
            Task completed = await Task.WhenAny(uiaTask, delayTask).ConfigureAwait(false);
            if (completed == uiaTask)
            {
                try
                {
                    return await uiaTask.ConfigureAwait(false);
                }
                catch
                {
                    return null;
                }
            }
            return null;
        }

        private static PointF2? TryResolveViaUia(FocusContainer container)
        {
            try
            {
                if (container.Handle != IntPtr.Zero && GetForegroundWindow() != container.Handle)
                    return null;

                AutomationElement focused = AutomationElement.FocusedElement;
                if (focused == null)
                    return null;

                // 3a. Exact text caret via UIA TextPattern selection / character expansion
                object patObj;
                if (focused.TryGetCurrentPattern(TextPattern.Pattern, out patObj))
                {
                    TextPattern textPattern = patObj as TextPattern;
                    if (textPattern != null)
                    {
                        TextPatternRange[] selection = textPattern.GetSelection();
                        if (selection != null && selection.Length > 0 && selection[0] != null)
                        {
                            Rect[] rects = selection[0].GetBoundingRectangles();
                            if (rects != null && rects.Length > 0)
                            {
                                Rect r = rects[0];
                                PointF2 caretPt;
                                if (ActionTargetMath.TrySelectUiaElementPoint((float)r.Left, (float)r.Top, (float)r.Width, (float)r.Height, true, container, out caretPt))
                                    return caretPt;
                            }
                            else
                            {
                                TextPatternRange expanded = selection[0].Clone();
                                expanded.ExpandToEnclosingUnit(TextUnit.Character);
                                Rect[] charRects = expanded.GetBoundingRectangles();
                                if (charRects != null && charRects.Length > 0)
                                {
                                    Rect r = charRects[0];
                                    PointF2 caretPt;
                                    if (ActionTargetMath.TrySelectUiaElementPoint((float)r.Left, (float)r.Top, 2f, (float)Math.Max(1.0, r.Height), true, container, out caretPt))
                                        return caretPt;
                                }
                            }
                        }
                    }
                }

                // 3b. Focused interactive/text element bounding rect (e.g., browser address bar / search input / chat box)
                Rect bounds = focused.Current.BoundingRectangle;
                if (!bounds.IsEmpty)
                {
                    PointF2 elemPt;
                    if (ActionTargetMath.TrySelectUiaElementPoint((float)bounds.Left, (float)bounds.Top, (float)bounds.Width, (float)bounds.Height, false, container, out elemPt))
                        return elemPt;
                }
            }
            catch
            {
            }

            return null;
        }

        private static bool TryReadFreshCaretFileWithRetry(string path, DateTime minUtc, out WezTermCaretData data, out long mtimeTicks)
        {
            data = new WezTermCaretData();
            mtimeTicks = 0;

            for (int retry = 0; retry < 3; retry++)
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        if (retry < 2) { Thread.Sleep(3); continue; }
                        return false;
                    }

                    DateTime mtime = File.GetLastWriteTimeUtc(path);
                    if (mtime < minUtc)
                        return false;

                    string content = ReadAllTextShared(path);
                    if (WezTermCaretData.TryParse(content, out data))
                    {
                        mtimeTicks = mtime.Ticks;
                        return true;
                    }
                }
                catch
                {
                }

                if (retry < 2)
                    Thread.Sleep(3);
            }

            return false;
        }

        private static bool TryReadFreshPaneFileWithRetry(string path, DateTime minUtc, out WezTermPaneJumpData data, out long mtimeTicks)
        {
            data = new WezTermPaneJumpData();
            mtimeTicks = 0;

            for (int retry = 0; retry < 4; retry++)
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        if (retry < 3) { Thread.Sleep(3); continue; }
                        return false;
                    }

                    DateTime mtime = File.GetLastWriteTimeUtc(path);
                    if (mtime < minUtc)
                        return false;

                    string content = ReadAllTextShared(path);
                    if (WezTermPaneJumpData.TryParse(content, out data))
                    {
                        mtimeTicks = mtime.Ticks;
                        return true;
                    }
                }
                catch
                {
                }

                if (retry < 3)
                    Thread.Sleep(3);
            }

            return false;
        }

        private static FocusContainer ResolveForegroundWezTermContainer(FocusContainer fallbackContainer)
        {
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                try
                {
                    bool knownWezTerm = fallbackContainer != null &&
                        IsWezTerm(fallbackContainer) &&
                        fallbackContainer.Handle == fg;

                    bool isWezTermFg = knownWezTerm;
                    if (!isWezTermFg)
                    {
                        uint pid;
                        GetWindowThreadProcessId(fg, out pid);
                        if (pid != 0)
                        {
                            using (Process proc = Process.GetProcessById((int)pid))
                            {
                                isWezTermFg = string.Equals(proc.ProcessName, "wezterm-gui", StringComparison.OrdinalIgnoreCase);
                            }
                        }
                    }

                    if (isWezTermFg)
                    {
                        RECT rc;
                        POINT origin = new POINT { X = 0, Y = 0 };
                        if (GetClientRect(fg, out rc) && ClientToScreen(fg, ref origin))
                        {
                            float w = rc.Right - rc.Left;
                            float h = rc.Bottom - rc.Top;
                            if (w > 0f && h > 0f)
                            {
                                string id = knownWezTerm
                                    ? fallbackContainer.Id
                                    : "wezterm-fg-" + fg.ToInt64().ToString(CultureInfo.InvariantCulture);
                                return new FocusContainer(
                                    id,
                                    "window",
                                    origin.X,
                                    origin.Y,
                                    w,
                                    h,
                                    fg,
                                    "wezterm-gui");
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            return (fallbackContainer != null && IsWezTerm(fallbackContainer)) ? fallbackContainer : null;
        }

        private static string ReadAllTextShared(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader sr = new StreamReader(fs))
            {
                return sr.ReadToEnd();
            }
        }

        private static PointF2 GetClientOrigin(FocusContainer container)
        {
            if (container != null && container.Handle != IntPtr.Zero)
            {
                POINT pt = new POINT { X = 0, Y = 0 };
                if (ClientToScreen(container.Handle, ref pt))
                    return new PointF2(pt.X, pt.Y);
            }
            return container != null ? new PointF2(container.X, container.Y) : new PointF2(0f, 0f);
        }

        private static bool IsWezTerm(FocusContainer container)
        {
            return container != null &&
                string.Equals(container.ProcessName, "wezterm-gui", StringComparison.OrdinalIgnoreCase);
        }
    }
}
