using System;
using System.Collections.Generic;

namespace GlazeWindowAnimations
{
    public sealed class CaptureScope
    {
        public bool ShouldBypass { get; private set; }
        public string BypassReason { get; private set; }
        public string FocusedWindowId { get; private set; }
        public List<WindowNode> Candidates { get; private set; }

        public CaptureScope(bool shouldBypass, string bypassReason, string focusedWindowId, List<WindowNode> candidates)
        {
            ShouldBypass = shouldBypass;
            BypassReason = bypassReason ?? string.Empty;
            FocusedWindowId = focusedWindowId ?? string.Empty;
            Candidates = candidates ?? new List<WindowNode>();
        }

        public static CaptureScope Bypass(string reason)
        {
            return new CaptureScope(true, reason, string.Empty, new List<WindowNode>());
        }
    }

    public sealed class ActiveWindowAnimation
    {
        public string WindowId { get; private set; }
        public IntPtr Handle { get; private set; }
        public IntRect StartRect { get; private set; }
        public IntRect TargetRect { get; private set; }
        public long StartTimeMs { get; private set; }
        public bool IsFocused { get; private set; }

        public ActiveWindowAnimation(
            string windowId,
            IntPtr handle,
            IntRect startRect,
            IntRect targetRect,
            long startTimeMs,
            bool isFocused)
        {
            WindowId = windowId ?? string.Empty;
            Handle = handle;
            StartRect = startRect;
            TargetRect = targetRect;
            StartTimeMs = startTimeMs;
            IsFocused = isFocused;
        }

        public double ComputeRawProgress(long nowMs, AnimationConfig config)
        {
            int duration = config != null && config.DurationMs > 0 ? config.DurationMs : 180;
            long elapsed = nowMs - StartTimeMs;
            if (elapsed <= 0) return 0.0;
            if (elapsed >= duration) return 1.0;
            return (double)elapsed / (double)duration;
        }

        public bool IsComplete(long nowMs, AnimationConfig config)
        {
            return ComputeRawProgress(nowMs, config) >= 1.0;
        }

        public ActiveWindowAnimation WithStartTime(long newStartTimeMs)
        {
            return new ActiveWindowAnimation(WindowId, Handle, StartRect, TargetRect, newStartTimeMs, IsFocused);
        }

        public IntRect EvaluateRect(long nowMs, AnimationConfig config)
        {
            double raw = ComputeRawProgress(nowMs, config);
            if (raw <= 0.0) return StartRect;
            if (raw >= 1.0) return TargetRect;

            double eased = AnimationMath.EvaluateCubicBezier(
                config.BezierX1,
                config.BezierY1,
                config.BezierX2,
                config.BezierY2,
                raw);
            return AnimationMath.LerpRect(StartRect, TargetRect, eased);
        }
    }

    public sealed class DiffPlan
    {
        public List<ActiveWindowAnimation> Animations { get; private set; }
        public List<IntPtr> UnchangedHandles { get; private set; }

        public DiffPlan(List<ActiveWindowAnimation> animations, List<IntPtr> unchangedHandles)
        {
            Animations = animations ?? new List<ActiveWindowAnimation>();
            UnchangedHandles = unchangedHandles ?? new List<IntPtr>();
        }
    }

    public static class AnimationPlanner
    {
        public static CaptureScope SelectCaptureScope(GlazeTree preTree, MoveDirection direction, AnimationConfig config)
        {
            if (preTree == null || preTree.Monitors.Count == 0)
                return CaptureScope.Bypass("no_monitors");

            MonitorNode focusedMon = preTree.FindFocusedMonitor();
            if (focusedMon == null)
                return CaptureScope.Bypass("no_focused_monitor");

            WorkspaceNode focusedWs = focusedMon.FindDisplayedWorkspace();
            if (focusedWs == null)
                return CaptureScope.Bypass("no_displayed_workspace");

            WindowNode focusedWin = focusedWs.FindFocusedWindow();
            if (focusedWin == null)
                return CaptureScope.Bypass("no_focused_window");

            if (!focusedWin.IsTiling || !focusedWin.IsShown || focusedWin.IsMinimized)
                return CaptureScope.Bypass("focused_not_tiling");

            List<WorkspaceNode> includedWorkspaces = new List<WorkspaceNode>();
            includedWorkspaces.Add(focusedWs);

            // Only include adjacent monitor when the focused window has no tiled sibling further in `direction`.
            if (!HasSiblingInDirection(focusedWs, focusedWin, direction))
            {
                MonitorNode adjacent = FindAdjacentMonitor(preTree, focusedMon, direction);
                if (adjacent != null)
                {
                    WorkspaceNode adjWs = adjacent.FindDisplayedWorkspace();
                    if (adjWs != null)
                        includedWorkspaces.Add(adjWs);
                }
            }

            List<WindowNode> candidates = new List<WindowNode>();
            HashSet<IntPtr> seenHandles = new HashSet<IntPtr>();

            for (int w = 0; w < includedWorkspaces.Count; w++)
            {
                WorkspaceNode ws = includedWorkspaces[w];
                List<WindowNode> wsTiled = new List<WindowNode>();
                List<WindowNode> wsFloating = new List<WindowNode>();

                for (int i = 0; i < ws.Windows.Count; i++)
                {
                    WindowNode win = ws.Windows[i];
                    if (win.Handle == IntPtr.Zero || win.IsMinimized || !win.IsShown || win.Bounds.IsEmpty)
                        continue;

                    if (win.IsFloating)
                    {
                        wsFloating.Add(win);
                    }
                    else if (win.IsTiling)
                    {
                        wsTiled.Add(win);
                    }
                }

                // Floating window overlapping any tiled candidate would bake a cutout into BitBlt.
                for (int f = 0; f < wsFloating.Count; f++)
                {
                    for (int t = 0; t < wsTiled.Count; t++)
                    {
                        if (wsFloating[f].Bounds.IntersectsWith(wsTiled[t].Bounds))
                            return CaptureScope.Bypass("floating_occlusion");
                    }
                }

                for (int t = 0; t < wsTiled.Count; t++)
                {
                    WindowNode win = wsTiled[t];
                    if (config != null && config.SkipProcesses != null &&
                        !string.IsNullOrEmpty(win.ProcessName) &&
                        config.SkipProcesses.Contains(win.ProcessName))
                    {
                        continue;
                    }

                    if (seenHandles.Add(win.Handle))
                        candidates.Add(win);
                }
            }

            if (candidates.Count == 0)
                return CaptureScope.Bypass("no_candidates");

            return new CaptureScope(false, string.Empty, focusedWin.Id, candidates);
        }

        public static DiffPlan BuildDiffPlan(
            List<WindowNode> candidates,
            Dictionary<IntPtr, IntRect> preVisualRects,
            Dictionary<IntPtr, ActiveWindowAnimation> existingMidFlight,
            GlazeTree postTree,
            long nowMs,
            AnimationConfig config)
        {
            return BuildDiffPlan(candidates, preVisualRects, existingMidFlight, postTree, nowMs, nowMs, config);
        }

        public static DiffPlan BuildDiffPlan(
            List<WindowNode> candidates,
            Dictionary<IntPtr, IntRect> preVisualRects,
            Dictionary<IntPtr, ActiveWindowAnimation> existingMidFlight,
            GlazeTree postTree,
            long evalNowMs,
            long startNowMs,
            AnimationConfig config)
        {
            List<ActiveWindowAnimation> animations = new List<ActiveWindowAnimation>();
            List<IntPtr> unchanged = new List<IntPtr>();
            HashSet<IntPtr> processed = new HashSet<IntPtr>();

            int threshold = config != null ? config.TriggerThresholdPx : 10;

            if (candidates != null)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    WindowNode cand = candidates[i];
                    if (cand == null || cand.Handle == IntPtr.Zero || !processed.Add(cand.Handle))
                        continue;

                    IntRect fallbackPre = cand.Bounds;
                    if (preVisualRects != null && preVisualRects.ContainsKey(cand.Handle))
                        fallbackPre = preVisualRects[cand.Handle];

                    ProcessHandle(
                        cand.Handle,
                        cand.Id,
                        fallbackPre,
                        existingMidFlight,
                        postTree,
                        evalNowMs,
                        startNowMs,
                        config,
                        threshold,
                        animations,
                        unchanged);
                }
            }

            if (existingMidFlight != null)
            {
                foreach (KeyValuePair<IntPtr, ActiveWindowAnimation> kv in existingMidFlight)
                {
                    if (kv.Key == IntPtr.Zero || !processed.Add(kv.Key))
                        continue;

                    ProcessHandle(
                        kv.Key,
                        kv.Value.WindowId,
                        kv.Value.StartRect,
                        existingMidFlight,
                        postTree,
                        evalNowMs,
                        startNowMs,
                        config,
                        threshold,
                        animations,
                        unchanged);
                }
            }

            if (config == null || config.FocusedOnTop)
            {
                animations.Sort(delegate(ActiveWindowAnimation a, ActiveWindowAnimation b)
                {
                    if (a.IsFocused == b.IsFocused)
                        return 0;
                    return a.IsFocused ? 1 : -1;
                });
            }

            return new DiffPlan(animations, unchanged);
        }

        private static void ProcessHandle(
            IntPtr hwnd,
            string fallbackId,
            IntRect preRect,
            Dictionary<IntPtr, ActiveWindowAnimation> existingMidFlight,
            GlazeTree postTree,
            long evalNowMs,
            long startNowMs,
            AnimationConfig config,
            int threshold,
            List<ActiveWindowAnimation> animations,
            List<IntPtr> unchanged)
        {
            WindowNode postWin = postTree != null ? postTree.FindWindowByHandle(hwnd) : null;
            if (postWin == null || !postWin.IsShown || postWin.IsMinimized || postWin.Bounds.IsEmpty)
            {
                unchanged.Add(hwnd);
                return;
            }

            bool wasMidFlight = existingMidFlight != null && existingMidFlight.ContainsKey(hwnd);
            IntRect startRect = wasMidFlight
                ? existingMidFlight[hwnd].EvaluateRect(evalNowMs, config)
                : preRect;
            IntRect targetRect = postWin.Bounds;

            int delta = AnimationMath.ManhattanDelta(startRect, targetRect);
            if (delta <= threshold && !wasMidFlight)
            {
                unchanged.Add(hwnd);
                return;
            }

            if (delta == 0)
            {
                unchanged.Add(hwnd);
                return;
            }

            animations.Add(new ActiveWindowAnimation(
                !string.IsNullOrEmpty(postWin.Id) ? postWin.Id : fallbackId,
                hwnd,
                startRect,
                targetRect,
                startNowMs,
                postWin.HasFocus));
        }

        private static bool HasSiblingInDirection(WorkspaceNode ws, WindowNode focused, MoveDirection direction)
        {
            const int tolerance = 12;
            for (int i = 0; i < ws.Windows.Count; i++)
            {
                WindowNode other = ws.Windows[i];
                if (other.Handle == focused.Handle || !other.IsTiling || !other.IsShown || other.IsMinimized)
                    continue;

                switch (direction)
                {
                    case MoveDirection.Left:
                        if (other.Bounds.Right <= focused.Bounds.X + tolerance &&
                            RangesOverlap(other.Bounds.Y, other.Bounds.Bottom, focused.Bounds.Y, focused.Bounds.Bottom))
                            return true;
                        break;
                    case MoveDirection.Right:
                        if (other.Bounds.X >= focused.Bounds.Right - tolerance &&
                            RangesOverlap(other.Bounds.Y, other.Bounds.Bottom, focused.Bounds.Y, focused.Bounds.Bottom))
                            return true;
                        break;
                    case MoveDirection.Up:
                        if (other.Bounds.Bottom <= focused.Bounds.Y + tolerance &&
                            RangesOverlap(other.Bounds.X, other.Bounds.Right, focused.Bounds.X, focused.Bounds.Right))
                            return true;
                        break;
                    case MoveDirection.Down:
                        if (other.Bounds.Y >= focused.Bounds.Bottom - tolerance &&
                            RangesOverlap(other.Bounds.X, other.Bounds.Right, focused.Bounds.X, focused.Bounds.Right))
                            return true;
                        break;
                }
            }
            return false;
        }

        private static MonitorNode FindAdjacentMonitor(GlazeTree tree, MonitorNode current, MoveDirection direction)
        {
            MonitorNode best = null;
            double bestDist = double.MaxValue;

            for (int i = 0; i < tree.Monitors.Count; i++)
            {
                MonitorNode other = tree.Monitors[i];
                if (string.Equals(other.Id, current.Id, StringComparison.Ordinal))
                    continue;

                bool inDirection = false;
                switch (direction)
                {
                    case MoveDirection.Left:
                        inDirection = other.Bounds.CenterX < current.Bounds.CenterX &&
                                      RangesOverlap(other.Bounds.Y, other.Bounds.Bottom, current.Bounds.Y, current.Bounds.Bottom);
                        break;
                    case MoveDirection.Right:
                        inDirection = other.Bounds.CenterX > current.Bounds.CenterX &&
                                      RangesOverlap(other.Bounds.Y, other.Bounds.Bottom, current.Bounds.Y, current.Bounds.Bottom);
                        break;
                    case MoveDirection.Up:
                        inDirection = other.Bounds.CenterY < current.Bounds.CenterY &&
                                      RangesOverlap(other.Bounds.X, other.Bounds.Right, current.Bounds.X, current.Bounds.Right);
                        break;
                    case MoveDirection.Down:
                        inDirection = other.Bounds.CenterY > current.Bounds.CenterY &&
                                      RangesOverlap(other.Bounds.X, other.Bounds.Right, current.Bounds.X, current.Bounds.Right);
                        break;
                }

                if (!inDirection)
                    continue;

                double dx = other.Bounds.CenterX - current.Bounds.CenterX;
                double dy = other.Bounds.CenterY - current.Bounds.CenterY;
                double dist = dx * dx + dy * dy;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = other;
                }
            }

            return best;
        }

        private static bool RangesOverlap(int aStart, int aEnd, int bStart, int bEnd)
        {
            return aStart < bEnd && aEnd > bStart;
        }
    }
}
