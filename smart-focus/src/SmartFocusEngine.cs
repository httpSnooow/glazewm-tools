using System;
using System.Collections.Generic;

namespace GlazeSmartFocus
{
    public static class SmartFocusEngine
    {
        // Clears asymmetric outer_gap.top (e.g. Zebar 50-62px -> ~25-35px center offset)
        // while easily matching any real split container (250-500px center separation).
        private const float StrictDirectionalThresholdPx = 64f;

        public static string DecideCommand(GlazeTree tree, FocusDirection direction)
        {
            if (tree == null || tree.Monitors.Count == 0)
                return null;

            MonitorNode currentMonitor;
            WorkspaceNode currentWorkspace;
            WindowNode focusedWindow;
            if (!tree.TryFindFocusedLocation(out currentMonitor, out currentWorkspace, out focusedWindow))
                return null;

            if (focusedWindow == null)
            {
                // Empty workspace (or workspace container focused directly)
                return DecideCrossMonitorCommand(tree, currentMonitor, direction);
            }

            if (focusedWindow.IsTiling)
            {
                // Native GlazeWM handles tiling split trees and cross-monitor edges reliably
                return "command focus --direction " + SmartFocusOptions.DirectionToCliArg(direction);
            }

            if (focusedWindow.IsMinimized)
            {
                // GlazeWM focus_in_direction returns None on Minimized windows!
                // If there's a visible window on this workspace, rescue focus to it first;
                // otherwise jump across monitors in the requested direction.
                WindowNode visibleOnCurrent = PickMostRecentVisibleWindow(currentWorkspace, focusedWindow.Id, false);
                if (visibleOnCurrent != null)
                    return BuildFocusContainerCommand(visibleOnCurrent.Id);

                return DecideCrossMonitorCommand(tree, currentMonitor, direction);
            }

            if (focusedWindow.IsFloating)
            {
                return DecideFromFloating(tree, currentMonitor, currentWorkspace, focusedWindow, direction);
            }

            if (focusedWindow.IsFullscreen)
            {
                return DecideCrossMonitorCommand(tree, currentMonitor, direction);
            }

            return "command focus --direction " + SmartFocusOptions.DirectionToCliArg(direction);
        }

        private static string DecideFromFloating(
            GlazeTree tree,
            MonitorNode currentMonitor,
            WorkspaceNode currentWorkspace,
            WindowNode focusedFloating,
            FocusDirection direction)
        {
            // 1. Prefer another visible floating window strictly in the requested direction
            WindowNode floatingTarget = FindNearestWindowInDirection(
                currentWorkspace,
                focusedFloating,
                direction,
                w => w.IsFloating && w.IsVisible);
            if (floatingTarget != null)
                return BuildFocusContainerCommand(floatingTarget.Id);

            // 2. Prefer a visible tiling/fullscreen window on this workspace strictly in that direction
            WindowNode localDirectionalTarget = FindNearestWindowInDirection(
                currentWorkspace,
                focusedFloating,
                direction,
                w => (w.IsTiling || w.IsFullscreen) && w.IsVisible);
            if (localDirectionalTarget != null)
                return BuildFocusContainerCommand(localDirectionalTarget.Id);

            // 3. If another monitor exists in that direction, cross to it
            string crossMonitorCmd = DecideCrossMonitorCommand(tree, currentMonitor, direction);
            if (crossMonitorCmd != null)
                return crossMonitorCmd;

            // 4. Otherwise escape the floating overlay to the MRU tiling/fullscreen window behind it
            WindowNode backgroundTarget = PickMostRecentVisibleWindow(currentWorkspace, focusedFloating.Id, true);
            if (backgroundTarget != null)
                return BuildFocusContainerCommand(backgroundTarget.Id);

            // 5. If only stacked floating windows exist on this workspace, switch to the next visible one
            WindowNode otherFloating = PickMostRecentVisibleWindow(currentWorkspace, focusedFloating.Id, false);
            if (otherFloating != null)
                return BuildFocusContainerCommand(otherFloating.Id);

            return null;
        }

        private static string DecideCrossMonitorCommand(
            GlazeTree tree,
            MonitorNode originMonitor,
            FocusDirection direction)
        {
            MonitorNode targetMonitor = FindMonitorInDirection(tree, originMonitor, direction);
            if (targetMonitor == null)
                return null;

            WorkspaceNode targetWs = targetMonitor.GetDisplayedWorkspace();
            if (targetWs == null)
                return "command focus --workspace-in-direction " + SmartFocusOptions.DirectionToCliArg(direction);

            // Match GlazeWM workspace_focus_target priority, while never landing on a minimized window
            // when a visible window exists on the target workspace:
            // 1) Most-recently-focused fullscreen window
            WindowNode topFullscreen = PickMostRecentMatching(targetWs, w => w.IsFullscreen);
            if (topFullscreen != null)
                return BuildFocusContainerCommand(topFullscreen.Id);

            // 2) Tiling window closest to the entry edge (inverse of movement direction)
            WindowNode edgeTiling = PickEdgeTilingWindow(targetWs, direction);
            if (edgeTiling != null)
                return BuildFocusContainerCommand(edgeTiling.Id);

            // 3) Most-recently-focused visible floating window
            WindowNode topFloating = PickMostRecentMatching(targetWs, w => w.IsFloating && w.IsVisible);
            if (topFloating != null)
                return BuildFocusContainerCommand(topFloating.Id);

            // 4) Target workspace is empty or only contains minimized windows
            return "command focus --workspace-in-direction " + SmartFocusOptions.DirectionToCliArg(direction);
        }

        private static WindowNode FindNearestWindowInDirection(
            WorkspaceNode workspace,
            WindowNode origin,
            FocusDirection direction,
            Func<WindowNode, bool> predicate)
        {
            if (workspace == null || origin == null)
                return null;

            WindowNode best = null;
            float bestScore = float.MaxValue;
            int bestRank = int.MaxValue;

            for (int i = 0; i < workspace.Windows.Count; i++)
            {
                WindowNode cand = workspace.Windows[i];
                if (string.Equals(cand.Id, origin.Id, StringComparison.Ordinal))
                    continue;
                if (!predicate(cand))
                    continue;

                float dx = cand.CenterX - origin.CenterX;
                float dy = cand.CenterY - origin.CenterY;

                float primary;
                float secondary;
                switch (direction)
                {
                    case FocusDirection.Left:
                        primary = -dx;
                        secondary = Math.Abs(dy);
                        break;
                    case FocusDirection.Right:
                        primary = dx;
                        secondary = Math.Abs(dy);
                        break;
                    case FocusDirection.Up:
                        primary = -dy;
                        secondary = Math.Abs(dx);
                        break;
                    case FocusDirection.Down:
                        primary = dy;
                        secondary = Math.Abs(dx);
                        break;
                    default:
                        continue;
                }

                if (primary <= StrictDirectionalThresholdPx)
                    continue;

                float score = primary + secondary * 0.5f;
                int rank = workspace.GetFocusRank(cand.Id);
                if (best == null || score < bestScore - 1f || (Math.Abs(score - bestScore) <= 1f && rank < bestRank))
                {
                    best = cand;
                    bestScore = score;
                    bestRank = rank;
                }
            }

            return best;
        }

        private static WindowNode PickMostRecentVisibleWindow(
            WorkspaceNode workspace,
            string excludeWindowId,
            bool excludeFloating)
        {
            return PickMostRecentMatching(workspace, w =>
                !string.Equals(w.Id, excludeWindowId, StringComparison.Ordinal) &&
                w.IsVisible &&
                (!excludeFloating || !w.IsFloating));
        }

        private static WindowNode PickMostRecentMatching(WorkspaceNode workspace, Func<WindowNode, bool> predicate)
        {
            if (workspace == null)
                return null;

            WindowNode best = null;
            int bestRank = int.MaxValue;

            for (int i = 0; i < workspace.Windows.Count; i++)
            {
                WindowNode w = workspace.Windows[i];
                if (!predicate(w))
                    continue;

                int rank = workspace.GetFocusRank(w.Id);
                if (best == null || rank < bestRank)
                {
                    best = w;
                    bestRank = rank;
                }
            }

            return best;
        }

        private static WindowNode PickEdgeTilingWindow(WorkspaceNode workspace, FocusDirection movementDirection)
        {
            if (workspace == null)
                return null;

            WindowNode best = null;
            float bestEdgeMetric = float.MinValue;
            int bestRank = int.MaxValue;

            for (int i = 0; i < workspace.Windows.Count; i++)
            {
                WindowNode w = workspace.Windows[i];
                if (!w.IsTiling)
                    continue;

                // Coming from Left (moving Right) -> pick smallest X (left-most edge -> maximize -X)
                // Coming from Right (moving Left) -> pick largest Right (right-most edge)
                // Coming from Top (moving Down) -> pick smallest Y (top-most edge -> maximize -Y)
                // Coming from Bottom (moving Up) -> pick largest Bottom (bottom-most edge)
                float edgeMetric;
                switch (movementDirection)
                {
                    case FocusDirection.Left:
                        edgeMetric = w.Right;
                        break;
                    case FocusDirection.Right:
                        edgeMetric = -w.X;
                        break;
                    case FocusDirection.Up:
                        edgeMetric = w.Bottom;
                        break;
                    case FocusDirection.Down:
                        edgeMetric = -w.Y;
                        break;
                    default:
                        edgeMetric = 0f;
                        break;
                }

                int rank = workspace.GetFocusRank(w.Id);
                if (best == null || edgeMetric > bestEdgeMetric + 1f || (Math.Abs(edgeMetric - bestEdgeMetric) <= 1f && rank < bestRank))
                {
                    best = w;
                    bestEdgeMetric = edgeMetric;
                    bestRank = rank;
                }
            }

            return best;
        }

        private static MonitorNode FindMonitorInDirection(
            GlazeTree tree,
            MonitorNode origin,
            FocusDirection direction)
        {
            if (tree == null || origin == null)
                return null;

            MonitorNode closest = null;
            for (int i = 0; i < tree.Monitors.Count; i++)
            {
                MonitorNode cand = tree.Monitors[i];
                if (string.Equals(cand.Id, origin.Id, StringComparison.Ordinal))
                    continue;

                bool matches;
                switch (direction)
                {
                    case FocusDirection.Right:
                        matches = cand.X > origin.X && Overlap(cand.Y, cand.Bottom, origin.Y, origin.Bottom) > 0;
                        break;
                    case FocusDirection.Left:
                        matches = cand.X < origin.X && Overlap(cand.Y, cand.Bottom, origin.Y, origin.Bottom) > 0;
                        break;
                    case FocusDirection.Down:
                        matches = cand.Y > origin.Y && Overlap(cand.X, cand.Right, origin.X, origin.Right) > 0;
                        break;
                    case FocusDirection.Up:
                        matches = cand.Y < origin.Y && Overlap(cand.X, cand.Right, origin.X, origin.Right) > 0;
                        break;
                    default:
                        matches = false;
                        break;
                }

                if (!matches)
                    continue;

                if (closest == null || IsCloserMonitor(cand, closest, direction))
                {
                    closest = cand;
                }
            }

            return closest;
        }

        private static bool IsCloserMonitor(MonitorNode candidate, MonitorNode currentBest, FocusDirection direction)
        {
            switch (direction)
            {
                case FocusDirection.Right: return candidate.X < currentBest.X;
                case FocusDirection.Left: return candidate.X > currentBest.X;
                case FocusDirection.Down: return candidate.Y < currentBest.Y;
                case FocusDirection.Up: return candidate.Y > currentBest.Y;
                default: return false;
            }
        }

        private static int Overlap(int aStart, int aEnd, int bStart, int bEnd)
        {
            return Math.Min(aEnd, bEnd) - Math.Max(aStart, bStart);
        }

        private static string BuildFocusContainerCommand(string containerId)
        {
            return "command focus --container-id " + containerId;
        }
    }
}
