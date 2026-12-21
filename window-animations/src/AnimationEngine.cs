using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GlazeWindowAnimations
{
    public sealed class AnimationEngine : IDisposable
    {
        private const int IpcTimeoutMs = 1500;
        private const uint PM_REMOVE = 0x0001;

        private readonly AnimationConfig _config;
        private readonly GlazeIpcClient _ipc;
        private readonly WindowHider _hider;
        private readonly SpritePool _sprites;
        private readonly Action<string> _onLog;

        private EventAbortWatcher _abortWatcher;
        private readonly Dictionary<IntPtr, SpriteWindow> _activeSprites = new Dictionary<IntPtr, SpriteWindow>();
        private readonly Dictionary<IntPtr, ActiveWindowAnimation> _activeAnims = new Dictionary<IntPtr, ActiveWindowAnimation>();
        private readonly Queue<MoveDirection> _queuedRetargets = new Queue<MoveDirection>();

        private bool _inLoop;
        private bool _abortRequested;
        private bool _disposed;

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        [DllImport("user32.dll")]
        private static extern bool PeekMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

        public AnimationEngine(
            AnimationConfig config,
            GlazeIpcClient ipc,
            WindowHider hider,
            SpritePool sprites,
            Action<string> onLog)
        {
            _config = config ?? AnimationConfig.CreateDefault();
            _ipc = ipc;
            _hider = hider;
            _sprites = sprites;
            _onLog = onLog;
        }

        public void AttachAbortWatcher(EventAbortWatcher watcher)
        {
            _abortWatcher = watcher;
        }

        public void RequestAbort()
        {
            _abortRequested = true;
        }

        public void HandleMoveTrigger(MoveDirection direction)
        {
            if (_disposed)
                return;

            if (_inLoop)
            {
                if (_queuedRetargets.Count < 4)
                    _queuedRetargets.Enqueue(direction);
                return;
            }

            _abortRequested = false;
            _queuedRetargets.Clear();
            MoveDirection? nextDirection = direction;

            while (nextDirection.HasValue && !_disposed)
            {
                MoveDirection currentDir = nextDirection.Value;
                nextDirection = null;

                Stopwatch clock = Stopwatch.StartNew();
                try
                {
                    if (BeginOrRetargetMove(currentDir, clock, false))
                    {
                        RunAnimationLoop(clock);
                    }
                }
                catch (Exception ex)
                {
                    Log("AnimationEngine error: " + ex.Message);
                }
                finally
                {
                    SetWatcherArmed(false);
                    _inLoop = false;
                    CleanupAllImmediate();
                }

                if (!_abortRequested && _queuedRetargets.Count > 0)
                {
                    nextDirection = _queuedRetargets.Dequeue();
                }
                else
                {
                    _queuedRetargets.Clear();
                }

                _abortRequested = false;
            }
        }

        private bool BeginOrRetargetMove(MoveDirection direction, Stopwatch clock, bool isMidFlight)
        {
            GlazeTree preTree = _ipc.QueryMonitorsSync(IpcTimeoutMs);
            if (preTree == null)
            {
                ForwardMoveOnly(direction);
                return false;
            }

            CaptureScope scope = AnimationPlanner.SelectCaptureScope(preTree, direction, _config);
            if (scope.ShouldBypass)
            {
                if (isMidFlight)
                {
                    CleanupAllImmediate();
                }
                ForwardMoveOnly(direction);
                return false;
            }

            // Capture any candidate windows not already held in active sprites.
            List<CaptureTarget> toCapture = new List<CaptureTarget>();
            Dictionary<IntPtr, IntRect> preVisualRects = new Dictionary<IntPtr, IntRect>();

            for (int i = 0; i < scope.Candidates.Count; i++)
            {
                WindowNode cand = scope.Candidates[i];
                if (_activeSprites.ContainsKey(cand.Handle))
                    continue;

                IntRect visual = ScreenCapture.GetVisualRect(cand.Handle, cand.Bounds);
                preVisualRects[cand.Handle] = visual;
                double opacity = _config.GetProcessOpacity(cand.ProcessName);
                toCapture.Add(new CaptureTarget(cand.Handle, visual, opacity));
            }

            if (toCapture.Count > 0)
            {
                Dictionary<IntPtr, CapturedSpriteBitmap> captured = ScreenCapture.CaptureWindows(toCapture);
                List<KeyValuePair<SpriteWindow, IntRect>> initialBatch = new List<KeyValuePair<SpriteWindow, IntRect>>();
                List<IntPtr> newlyCapturedHandles = new List<IntPtr>();
                int radius = _config.RoundedCorners ? _config.CornerRadiusPx : 0;

                // Map handles to focus state so initial sprite surface carries the exact active/inactive border.
                HashSet<IntPtr> preFocusedHandles = new HashSet<IntPtr>();
                for (int i = 0; i < scope.Candidates.Count; i++)
                {
                    if (scope.Candidates[i].HasFocus)
                        preFocusedHandles.Add(scope.Candidates[i].Handle);
                }

                foreach (KeyValuePair<IntPtr, CapturedSpriteBitmap> kv in captured)
                {
                    SpriteWindow sprite = _sprites.Acquire();
                    if (sprite == null)
                    {
                        kv.Value.Dispose();
                        continue;
                    }

                    bool isFoc = preFocusedHandles.Contains(kv.Key);
                    uint bStart = isFoc ? _config.ActiveBorderStartArgb : _config.InactiveBorderArgb;
                    uint bEnd = isFoc ? _config.ActiveBorderEndArgb : _config.InactiveBorderArgb;
                    sprite.AttachBitmap(kv.Value, _config.ResizeMode, radius, _config.BorderEnabled, _config.BorderWidthPx, bStart, bEnd);
                    // Pre-upload DIB surface while hidden so Show + Hide happen back-to-back in <0.3ms (zero double-stack flash).
                    sprite.PresentSurface(kv.Value.VisualRect);

                    _activeSprites[kv.Key] = sprite;
                    newlyCapturedHandles.Add(kv.Key);
                    initialBatch.Add(new KeyValuePair<SpriteWindow, IntRect>(sprite, kv.Value.VisualRect));
                }

                // Order initialBatch focused-last so Z-order is focused-on-top from t=0.
                initialBatch.Sort(delegate(KeyValuePair<SpriteWindow, IntRect> a, KeyValuePair<SpriteWindow, IntRect> b)
                {
                    bool af = false, bf = false;
                    foreach (KeyValuePair<IntPtr, SpriteWindow> kv in _activeSprites)
                    {
                        if (kv.Value == a.Key) af = preFocusedHandles.Contains(kv.Key);
                        if (kv.Value == b.Key) bf = preFocusedHandles.Contains(kv.Key);
                    }
                    if (af == bf) return 0;
                    return af ? 1 : -1;
                });

                // Batch hide of tacky-borders + real windows so the crash-recovery journal flushes ONCE (~2ms vs ~200ms).
                _hider.BeginBatch();
                try
                {
                    if (_config.HideTackyBorders && !isMidFlight)
                    {
                        List<IntPtr> borderHwnds = WindowHider.FindVisibleTackyBorderHandles();
                        for (int i = 0; i < borderHwnds.Count; i++)
                        {
                            _hider.TryHide(borderHwnds[i]);
                        }
                    }

                    // Show pre-rendered sprites and immediately hide real windows in the same DWM frame.
                    if (initialBatch.Count > 0)
                    {
                        SpritePool.CommitBatch(initialBatch, false);
                    }

                    for (int i = 0; i < newlyCapturedHandles.Count; i++)
                    {
                        IntPtr h = newlyCapturedHandles[i];
                        if (!_hider.TryHide(h))
                        {
                            // Elevated (UIPI) or UpdateLayeredWindow: exclude cleanly without blocking swap.
                            ReleaseSpriteForHandle(h);
                        }
                    }
                }
                finally
                {
                    _hider.EndBatch();
                }
            }

            // Freeze mid-flight evaluation timestamp BEFORE blocking IPC round-trip so sprites never jump forward.
            long evalNowMs = clock.ElapsedMilliseconds;

            // Pause abort watcher while our own IPC move runs so our command never self-aborts.
            SetWatcherArmed(false);
            string moveCmd = "command move --direction " + CliOptions.DirectionToCliArg(direction);
            bool moved = _ipc.SendCommandSync(moveCmd, IpcTimeoutMs);
            if (!moved)
            {
                return false;
            }

            // Guard against GlazeWM window_effects.transparency resetting alpha during move.
            _hider.ReassertHidden();

            GlazeTree postTree = _ipc.QueryMonitorsSync(IpcTimeoutMs);
            if (postTree == null)
            {
                return false;
            }

            long startNowMs = clock.ElapsedMilliseconds;
            List<WindowNode> trackedCandidates = new List<WindowNode>();
            for (int i = 0; i < scope.Candidates.Count; i++)
            {
                if (_activeSprites.ContainsKey(scope.Candidates[i].Handle))
                    trackedCandidates.Add(scope.Candidates[i]);
            }

            DiffPlan plan = AnimationPlanner.BuildDiffPlan(
                trackedCandidates,
                preVisualRects,
                _activeAnims,
                postTree,
                evalNowMs,
                startNowMs,
                _config);

            if (plan.UnchangedHandles.Count > 0)
            {
                _hider.BeginBatch();
                try
                {
                    for (int i = 0; i < plan.UnchangedHandles.Count; i++)
                    {
                        IntPtr h = plan.UnchangedHandles[i];
                        _hider.Restore(h);
                        ReleaseSpriteForHandle(h);
                        _activeAnims.Remove(h);
                    }
                }
                finally
                {
                    _hider.EndBatch();
                }
            }

            _activeAnims.Clear();
            for (int i = 0; i < plan.Animations.Count; i++)
            {
                ActiveWindowAnimation anim = plan.Animations[i];
                SpriteWindow sprite;
                if (_activeSprites.TryGetValue(anim.Handle, out sprite))
                {
                    _activeAnims[anim.Handle] = anim;
                    // Pre-allocate DIB surface ONLY when resizing so equal-size GPU moves stay zero-allocation.
                    if (anim.StartRect.Width != anim.TargetRect.Width || anim.StartRect.Height != anim.TargetRect.Height)
                    {
                        int maxW = Math.Max(anim.StartRect.Width, anim.TargetRect.Width) + 96;
                        int maxH = Math.Max(anim.StartRect.Height, anim.TargetRect.Height) + 96;
                        sprite.ReserveSurface(maxW, maxH);
                    }
                }
                else
                {
                    _hider.Restore(anim.Handle);
                }
            }

            // Rebase StartTimeMs AFTER unchanged restores & ReserveSurface so Frame 1 never jumps straight to 85%!
            if (_activeAnims.Count > 0)
            {
                long rebasedNowMs = clock.ElapsedMilliseconds;
                List<IntPtr> keys = new List<IntPtr>(_activeAnims.Keys);
                for (int i = 0; i < keys.Count; i++)
                {
                    IntPtr h = keys[i];
                    _activeAnims[h] = _activeAnims[h].WithStartTime(rebasedNowMs);
                }
            }

            return _activeAnims.Count > 0;
        }

        private void RunAnimationLoop(Stopwatch clock)
        {
            _inLoop = true;
            SetWatcherArmed(true);

            int fallbackIntervalMs = Math.Max(4, (int)Math.Round(1000.0 / Math.Max(30, _config.FallbackFps)));
            long deadlineMs = clock.ElapsedMilliseconds + _config.DurationMs + 500;
            List<KeyValuePair<SpriteWindow, IntRect>> frameBatch = new List<KeyValuePair<SpriteWindow, IntRect>>();

            while (!_abortRequested && _activeAnims.Count > 0)
            {
                // Align every frame cleanly right after VSync (also avoids wasting Frame 1 motionless at StartRect).
                WaitNextFrame(clock, _config.UseVsync, fallbackIntervalMs);

                PumpMessages();
                if (_abortRequested)
                    return;

                if (_queuedRetargets.Count > 0)
                {
                    MoveDirection nextDir = _queuedRetargets.Dequeue();
                    if (!BeginOrRetargetMove(nextDir, clock, true))
                        return;

                    deadlineMs = clock.ElapsedMilliseconds + _config.DurationMs + 500;
                    SetWatcherArmed(true);
                    continue;
                }

                long nowMs = clock.ElapsedMilliseconds;
                if (nowMs >= deadlineMs)
                {
                    Log("Animation watchdog deadline reached; restoring windows.");
                    return;
                }

                frameBatch.Clear();
                bool allDone = true;
                List<ActiveWindowAnimation> ordered = BuildOrderedActiveList();

                for (int i = 0; i < ordered.Count; i++)
                {
                    ActiveWindowAnimation anim = ordered[i];
                    SpriteWindow sprite;
                    if (!_activeSprites.TryGetValue(anim.Handle, out sprite))
                        continue;

                    if (!anim.IsComplete(nowMs, _config))
                        allDone = false;

                    IntRect rect = anim.EvaluateRect(nowMs, _config);
                    frameBatch.Add(new KeyValuePair<SpriteWindow, IntRect>(sprite, rect));
                }

                SpritePool.CommitBatch(frameBatch, false);

                if (allDone)
                    break;
            }

            if (_abortRequested)
                return;

            // Flicker-free handoff: snap to exact target, align to VSync, and reveal real windows.
            // For translucent sprites (e.g. WezTerm 0.7), reveal real windows and hide sprites in the SAME VSync frame
            // so two 70% surfaces never stack into a 91% dark flash during handoffDelayFrames.
            SetWatcherArmed(false);
            frameBatch.Clear();
            bool hasTranslucent = false;
            List<ActiveWindowAnimation> finalOrdered = BuildOrderedActiveList();
            for (int i = 0; i < finalOrdered.Count; i++)
            {
                SpriteWindow sprite;
                if (_activeSprites.TryGetValue(finalOrdered[i].Handle, out sprite))
                {
                    if (sprite.IsTranslucent)
                        hasTranslucent = true;
                    frameBatch.Add(new KeyValuePair<SpriteWindow, IntRect>(sprite, finalOrdered[i].TargetRect));
                }
            }
            SpritePool.CommitBatch(frameBatch, false);

            if (hasTranslucent)
            {
                WaitNextFrame(clock, _config.UseVsync, fallbackIntervalMs);
                _hider.RestoreAll();
                _sprites.ReleaseAll();
                _activeSprites.Clear();
                return;
            }

            _hider.RestoreAll();

            for (int f = 0; f < _config.HandoffDelayFrames; f++)
            {
                PumpMessages();
                if (_abortRequested || _queuedRetargets.Count > 0)
                    break;
                WaitNextFrame(clock, _config.UseVsync, fallbackIntervalMs);
            }
            // Any late keypress queued during handoff is drained iteratively by HandleMoveTrigger after cleanup.
        }

        private List<ActiveWindowAnimation> BuildOrderedActiveList()
        {
            List<ActiveWindowAnimation> list = new List<ActiveWindowAnimation>(_activeAnims.Values);
            if (_config.FocusedOnTop)
            {
                list.Sort(delegate(ActiveWindowAnimation a, ActiveWindowAnimation b)
                {
                    if (a.IsFocused == b.IsFocused)
                        return 0;
                    return a.IsFocused ? 1 : -1;
                });
            }
            return list;
        }

        private void ReleaseSpriteForHandle(IntPtr hwnd)
        {
            SpriteWindow sprite;
            if (_activeSprites.TryGetValue(hwnd, out sprite))
            {
                _activeSprites.Remove(hwnd);
                _sprites.Release(sprite);
            }
        }

        private void CleanupAllImmediate()
        {
            _activeAnims.Clear();
            _hider.RestoreAll();
            _activeSprites.Clear();
            _sprites.ReleaseAll();
        }

        private void ForwardMoveOnly(MoveDirection direction)
        {
            _ipc.SendCommandSync("command move --direction " + CliOptions.DirectionToCliArg(direction), IpcTimeoutMs);
        }

        private void SetWatcherArmed(bool armed)
        {
            if (_abortWatcher != null)
                _abortWatcher.SetArmed(armed);
        }

        private static void PumpMessages()
        {
            MSG msg;
            while (PeekMessageW(out msg, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }

        private static void WaitNextFrame(Stopwatch clock, bool useVsync, int fallbackIntervalMs)
        {
            long before = clock.ElapsedMilliseconds;
            if (useVsync)
            {
                try
                {
                    int hr = DwmFlush();
                    long elapsed = clock.ElapsedMilliseconds - before;
                    if (hr == 0 && elapsed >= 2)
                        return;
                }
                catch
                {
                }
            }

            int sleepMs = fallbackIntervalMs - (int)(clock.ElapsedMilliseconds - before);
            if (sleepMs > 0)
                Thread.Sleep(sleepMs);
        }

        public static void RunDemo(AnimationConfig config)
        {
            AnimationConfig cfg = config ?? AnimationConfig.CreateDefault();
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int pad = 80;
            int gap = 16;
            int totalW = Math.Max(400, area.Width - pad * 2);
            int totalH = Math.Max(300, area.Height - pad * 2);
            int halfW = (totalW - gap) / 2;

            IntRect left50 = new IntRect(area.X + pad, area.Y + pad, halfW, totalH);
            IntRect right50 = new IntRect(area.X + pad + halfW + gap, area.Y + pad, totalW - halfW - gap, totalH);

            int wideW = (int)(totalW * 0.64);
            int narrowW = totalW - wideW - gap;
            IntRect leftWide = new IntRect(area.X + pad, area.Y + pad, wideW, totalH);
            IntRect rightNarrow = new IntRect(area.X + pad + wideW + gap, area.Y + pad, narrowW, totalH);

            using (SpritePool pool = new SpritePool())
            {
                SpriteWindow s1 = pool.Acquire();
                SpriteWindow s2 = pool.Acquire();
                int radius = cfg.RoundedCorners ? cfg.CornerRadiusPx : 0;

                s1.AttachBitmap(
                    ScreenCapture.CreateSyntheticCard(left50, Color.FromArgb(9, 19, 24), Color.FromArgb(56, 196, 229), "Focused Window (WezTerm 70%)", 0.70),
                    cfg.ResizeMode,
                    radius,
                    cfg.BorderEnabled,
                    cfg.BorderWidthPx,
                    cfg.ActiveBorderStartArgb,
                    cfg.ActiveBorderEndArgb);
                s2.AttachBitmap(
                    ScreenCapture.CreateSyntheticCard(right50, Color.FromArgb(31, 29, 46), Color.FromArgb(156, 207, 216), "Sibling Window (Code 100%)", 1.0),
                    cfg.ResizeMode,
                    radius,
                    cfg.BorderEnabled,
                    cfg.BorderWidthPx,
                    cfg.InactiveBorderArgb,
                    cfg.InactiveBorderArgb);

                List<KeyValuePair<SpriteWindow, IntRect>> init = new List<KeyValuePair<SpriteWindow, IntRect>>
                {
                    new KeyValuePair<SpriteWindow, IntRect>(s2, right50),
                    new KeyValuePair<SpriteWindow, IntRect>(s1, left50)
                };
                SpritePool.CommitBatch(init, true);
                Thread.Sleep(220);

                // Phase 1: Equal-size GPU swap (SWP_NOSIZE)
                AnimateDemoStep(cfg, s1, left50, right50, s2, right50, left50);
                Thread.Sleep(240);

                // Phase 2: Dwindle resize swap (focused returns left and expands, sibling narrows)
                AnimateDemoStep(cfg, s1, right50, leftWide, s2, left50, rightNarrow);
                Thread.Sleep(260);

                pool.ReleaseAll();
            }
        }

        private static void AnimateDemoStep(
            AnimationConfig cfg,
            SpriteWindow focusedSprite,
            IntRect focusedStart,
            IntRect focusedEnd,
            SpriteWindow siblingSprite,
            IntRect siblingStart,
            IntRect siblingEnd)
        {
            Stopwatch clock = Stopwatch.StartNew();
            int fallbackMs = Math.Max(4, (int)Math.Round(1000.0 / Math.Max(30, cfg.FallbackFps)));
            List<KeyValuePair<SpriteWindow, IntRect>> batch = new List<KeyValuePair<SpriteWindow, IntRect>>(2);

            while (true)
            {
                PumpMessages();
                double raw = Math.Min(1.0, (double)clock.ElapsedMilliseconds / Math.Max(40, cfg.DurationMs));
                double eased = AnimationMath.EvaluateCubicBezier(cfg.BezierX1, cfg.BezierY1, cfg.BezierX2, cfg.BezierY2, raw);

                IntRect r1 = AnimationMath.LerpRect(focusedStart, focusedEnd, eased);
                IntRect r2 = AnimationMath.LerpRect(siblingStart, siblingEnd, eased);

                batch.Clear();
                batch.Add(new KeyValuePair<SpriteWindow, IntRect>(siblingSprite, r2));
                batch.Add(new KeyValuePair<SpriteWindow, IntRect>(focusedSprite, r1));
                SpritePool.CommitBatch(batch, false);

                if (raw >= 1.0)
                    break;

                WaitNextFrame(clock, cfg.UseVsync, fallbackMs);
            }
        }

        private void Log(string msg)
        {
            if (_onLog != null)
            {
                try { _onLog(msg); } catch { }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            SetWatcherArmed(false);
            CleanupAllImmediate();
        }
    }
}
