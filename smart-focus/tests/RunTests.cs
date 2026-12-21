using System;
using System.Collections.Generic;
using GlazeSmartFocus;

namespace GlazeSmartFocus.Tests
{
    internal static class RunTests
    {
        private static int _passed;
        private static int _failed;

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("PASS: " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("FAIL: " + name + " -> " + ex.Message);
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
                throw new Exception(message);
        }

        private static void AssertNull(object actual, string label)
        {
            if (actual != null)
                throw new Exception(string.Format("{0}: expected <null>, actual <{1}>", label, actual));
        }

        private static void AssertEqual<T>(T expected, T actual, string label)
        {
            if (!object.Equals(expected, actual))
                throw new Exception(string.Format("{0}: expected <{1}>, actual <{2}>", label, expected, actual));
        }

        private static WindowNode Win(
            string id,
            string stateType,
            bool hasFocus,
            int x,
            int y,
            int w,
            int h,
            string displayState = "shown")
        {
            return new WindowNode(id, stateType, hasFocus, x, y, w, h, displayState);
        }

        private static WorkspaceNode Ws(
            string id,
            string name,
            bool hasFocus,
            bool isDisplayed,
            string[] focusOrder,
            params WindowNode[] windows)
        {
            return new WorkspaceNode(
                id,
                name,
                hasFocus,
                isDisplayed,
                new List<string>(focusOrder ?? new string[0]),
                new List<WindowNode>(windows));
        }

        private static MonitorNode Mon(
            string id,
            bool hasFocus,
            int x,
            int y,
            int w,
            int h,
            params WorkspaceNode[] workspaces)
        {
            return new MonitorNode(id, hasFocus, x, y, w, h, new List<WorkspaceNode>(workspaces));
        }

        private static GlazeTree Tree(params MonitorNode[] monitors)
        {
            return new GlazeTree(new List<MonitorNode>(monitors));
        }

        private static void Test_ParseDirection_AllValuesAndInvalid()
        {
            FocusDirection dir;
            AssertTrue(SmartFocusOptions.TryParseDirection("left", out dir) && dir == FocusDirection.Left, "left");
            AssertTrue(SmartFocusOptions.TryParseDirection("RIGHT", out dir) && dir == FocusDirection.Right, "RIGHT");
            AssertTrue(SmartFocusOptions.TryParseDirection("Up", out dir) && dir == FocusDirection.Up, "Up");
            AssertTrue(SmartFocusOptions.TryParseDirection("down", out dir) && dir == FocusDirection.Down, "down");
            AssertTrue(!SmartFocusOptions.TryParseDirection("", out dir), "empty invalid");
            AssertTrue(!SmartFocusOptions.TryParseDirection("diag", out dir), "unknown invalid");
            AssertTrue(!SmartFocusOptions.TryParseDirection(null, out dir), "null invalid");
        }

        private static void Test_Parser_MonitorsWorkspacesNestedSplitsAndFocusOrder()
        {
            string json = "{"
                + "\"messageType\":\"client_response\","
                + "\"clientMessage\":\"query monitors\","
                + "\"success\":true,"
                + "\"data\":{\"monitors\":["
                + "  {\"type\":\"monitor\",\"id\":\"m0\",\"hasFocus\":false,\"x\":0,\"y\":0,\"width\":1920,\"height\":1200,\"children\":["
                + "    {\"type\":\"workspace\",\"id\":\"ws1\",\"name\":\"1\",\"hasFocus\":false,\"isDisplayed\":true,\"childFocusOrder\":[\"sp1\"],\"children\":["
                + "      {\"type\":\"split\",\"id\":\"sp1\",\"childFocusOrder\":[\"w2\",\"w1\"],\"children\":["
                + "        {\"type\":\"window\",\"id\":\"w1\",\"hasFocus\":false,\"x\":12,\"y\":62,\"width\":940,\"height\":1126,\"state\":{\"type\":\"tiling\"},\"displayState\":\"shown\"},"
                + "        {\"type\":\"window\",\"id\":\"w2\",\"hasFocus\":false,\"x\":962,\"y\":62,\"width\":940,\"height\":1126,\"state\":{\"type\":\"tiling\"},\"displayState\":\"shown\"}"
                + "      ]}"
                + "    ]}"
                + "  ]},"
                + "  {\"type\":\"monitor\",\"id\":\"m1\",\"hasFocus\":true,\"x\":1920,\"y\":0,\"width\":1920,\"height\":1080,\"children\":["
                + "    {\"type\":\"workspace\",\"id\":\"ws2\",\"name\":\"2\",\"hasFocus\":true,\"isDisplayed\":true,\"childFocusOrder\":[\"w3\"],\"children\":["
                + "      {\"type\":\"window\",\"id\":\"w3\",\"hasFocus\":true,\"x\":1932,\"y\":62,\"width\":1896,\"height\":1006,\"state\":{\"type\":\"minimized\"},\"displayState\":\"shown\"}"
                + "    ]}"
                + "  ]}"
                + "]}}";

            GlazeTree tree = GlazeMonitorsParser.Parse(json);
            AssertTrue(tree != null, "Parsed tree");
            AssertEqual(2, tree.Monitors.Count, "Monitor count");
            AssertEqual(0, tree.Monitors[0].X, "Monitor 0 X");
            AssertEqual(1920, tree.Monitors[1].X, "Monitor 1 X");
            AssertEqual(2, tree.Monitors[0].Workspaces[0].Windows.Count, "Flattened nested split windows");
            AssertEqual("w2", tree.Monitors[0].Workspaces[0].FocusOrder[0], "Nested split focus order flattened");
            AssertEqual("w1", tree.Monitors[0].Workspaces[0].FocusOrder[1], "Nested split second focus order");
            AssertEqual("minimized", tree.Monitors[1].Workspaces[0].Windows[0].StateType, "Minimized state parsed");

            AssertNull(GlazeMonitorsParser.Parse(null), "Null json");
            AssertNull(GlazeMonitorsParser.Parse("{broken"), "Malformed json");
            AssertNull(GlazeMonitorsParser.Parse("{\"success\":false}"), "Unsuccessful json");
        }

        private static void Test_TilingFocused_DelegatesToNativeFocusDirection()
        {
            GlazeTree tree = Tree(
                Mon("m0", true, 0, 0, 1920, 1200,
                    Ws("ws1", "1", true, true, new[] { "w1", "w2" },
                        Win("w1", "tiling", true, 12, 62, 940, 1126),
                        Win("w2", "tiling", false, 962, 62, 940, 1126))),
                Mon("m1", false, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", false, true, new string[0])));

            AssertEqual(
                "command focus --direction right",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Tiling delegates right");
            AssertEqual(
                "command focus --direction left",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Tiling delegates left");
        }

        private static void Test_MinimizedOnlyMonitor_EscapesLeftToNearestEdgeTilingWindow()
        {
            GlazeTree tree = Tree(
                Mon("m0", false, 0, 0, 1920, 1200,
                    Ws("ws1", "1", false, true, new[] { "w-left", "w-right" },
                        Win("w-left", "tiling", false, 12, 62, 940, 1126),
                        Win("w-right", "tiling", false, 962, 62, 940, 1126))),
                Mon("m1", true, 1920, 0, 1920, 1080,
                    Ws("ws2", "2", true, true, new[] { "w-min" },
                        Win("w-min", "minimized", true, 1932, 62, 1896, 1006))));

            // Coming from right monitor -> left picks right-most tiling window on m0 (GlazeWM parity)
            AssertEqual(
                "command focus --container-id w-right",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Escape minimized-only monitor to right-most tiling window on m0");

            // No monitor to the right -> clean no-op
            AssertNull(
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "No monitor to right from m1");
        }

        private static void Test_MinimizedOnlyMonitor_EscapesToEmptyOtherMonitorViaWorkspaceInDirection()
        {
            GlazeTree tree = Tree(
                Mon("m0", false, 0, 0, 1920, 1200,
                    Ws("ws1", "1", false, true, new string[0])),
                Mon("m1", true, 1920, 0, 1920, 1080,
                    Ws("ws2", "2", true, true, new[] { "w-min" },
                        Win("w-min", "minimized", true, 1932, 62, 1896, 1006))));

            AssertEqual(
                "command focus --workspace-in-direction left",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Escape to empty monitor uses workspace-in-direction");
        }

        private static void Test_MinimizedFocusedWithVisibleWindowOnSameWorkspace_FocusesVisibleWindow()
        {
            GlazeTree tree = Tree(
                Mon("m0", false, 0, 0, 1920, 1200,
                    Ws("ws1", "1", false, true, new[] { "w0" },
                        Win("w0", "tiling", false, 12, 62, 1896, 1126))),
                Mon("m1", true, 1920, 0, 1920, 1080,
                    Ws("ws2", "2", true, true, new[] { "w-min", "w-vis" },
                        Win("w-min", "minimized", true, 1932, 62, 1896, 1006),
                        Win("w-vis", "tiling", false, 1932, 62, 1896, 1006))));

            AssertEqual(
                "command focus --container-id w-vis",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Minimized with visible sibling rescues to visible sibling when no monitor in direction");

            // Pressing left toward m0 while minimized window is focused -> still prefers rescuing visible sibling on current ws?
            // Wait: if current ws has a visible window, focusing it immediately gets user out of broken minimized focus!
            AssertEqual(
                "command focus --container-id w-vis",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Minimized with visible sibling rescues to visible sibling");
        }

        private static void Test_ScratchpadFloatingCenteredOverSingleTilingWindow_DualMonitor()
        {
            // Scratchpad centered (72% x 75%) on m0 over single full-width tiling window w-bg
            GlazeTree tree = Tree(
                Mon("m0", true, 0, 0, 1920, 1200,
                    Ws("ws1", "1", true, true, new[] { "w-scratch", "w-bg" },
                        Win("w-bg", "tiling", false, 12, 62, 1896, 1126),
                        Win("w-scratch", "floating", true, 268, 150, 1382, 900))),
                Mon("m1", false, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", false, true, new[] { "w-yt" },
                        Win("w-yt", "tiling", false, 1932, 62, 1896, 1006))));

            // Right -> goes to monitor 1 (w-yt), because w-bg is directly behind, not strictly to the right
            AssertEqual(
                "command focus --container-id w-yt",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Scratchpad right crosses to monitor 1");

            // Left / Up / Down -> no monitor in that direction -> escapes scratchpad to w-bg behind it
            AssertEqual(
                "command focus --container-id w-bg",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Scratchpad left falls back to background tiling window");
            AssertEqual(
                "command focus --container-id w-bg",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Down),
                "Scratchpad down falls back to background tiling window");
            AssertEqual(
                "command focus --container-id w-bg",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Up),
                "Scratchpad up falls back to background tiling window");
        }

        private static void Test_ScratchpadFloatingCenteredOverTwoSplitTilingWindows()
        {
            GlazeTree tree = Tree(
                Mon("m0", true, 0, 0, 1920, 1200,
                    Ws("ws1", "1", true, true, new[] { "w-scratch", "w-right", "w-left" },
                        Win("w-left", "tiling", false, 12, 62, 940, 1126),
                        Win("w-right", "tiling", false, 962, 62, 940, 1126),
                        Win("w-scratch", "floating", true, 268, 150, 1382, 900))),
                Mon("m1", false, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", false, true, new[] { "w-yt" },
                        Win("w-yt", "tiling", false, 1932, 62, 1896, 1006))));

            AssertEqual(
                "command focus --container-id w-left",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Scratchpad left focuses left tiling split");
            AssertEqual(
                "command focus --container-id w-right",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Scratchpad right focuses right tiling split before jumping monitor");
            AssertEqual(
                "command focus --container-id w-right",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Down),
                "Scratchpad down falls back to MRU tiling window on workspace");
        }

        private static void Test_ScratchpadFloatingAloneOnSecondMonitor_EscapesToFirstMonitor()
        {
            GlazeTree tree = Tree(
                Mon("m0", false, 0, 0, 1920, 1200,
                    Ws("ws1", "1", false, true, new[] { "w-term" },
                        Win("w-term", "tiling", false, 12, 62, 1896, 1126))),
                Mon("m1", true, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", true, true, new[] { "w-scratch" },
                        Win("w-scratch", "floating", true, 2188, 135, 1382, 810))));

            AssertEqual(
                "command focus --container-id w-term",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Lone floating scratchpad on m1 escapes left to m0");
            AssertNull(
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Lone floating scratchpad on m1 right is no-op");
        }

        private static void Test_TwoFloatingWindows_PrefersFloatingInDirection()
        {
            GlazeTree tree = Tree(
                Mon("m0", true, 0, 0, 1920, 1200,
                    Ws("ws1", "1", true, true, new[] { "f-left", "f-right", "w-bg" },
                        Win("w-bg", "tiling", false, 12, 62, 1896, 1126),
                        Win("f-left", "floating", true, 100, 200, 500, 400),
                        Win("f-right", "floating", false, 1100, 200, 500, 400))));

            AssertEqual(
                "command focus --container-id f-right",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Floating focuses floating sibling strictly to the right");
            AssertEqual(
                "command focus --container-id w-bg",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Floating with no floating to left falls back to background tiling window");
        }

        private static void Test_EmptyWorkspace_CrossesMonitorAndSkipsHiddenScratchWorkspace()
        {
            GlazeTree tree = Tree(
                Mon("m0", false, 0, 0, 1920, 1200,
                    Ws("ws1", "1", false, true, new[] { "w-fs" },
                        Win("w-fs", "fullscreen", false, 0, 0, 1920, 1200)),
                    Ws("wsS", "S", false, false, new[] { "w-stashed" },
                        Win("w-stashed", "floating", false, 200, 200, 800, 600, "hidden"))),
                Mon("m1", true, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", true, true, new string[0])));

            // Target monitor's displayed workspace has fullscreen window -> picks fullscreen, ignores hidden ws S
            AssertEqual(
                "command focus --container-id w-fs",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Empty workspace crosses left to fullscreen window on m0");
            AssertNull(
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Empty workspace right with no monitor is no-op");
        }

        private static void Test_CrossMonitorTarget_PrefersVisibleFloatingOverMinimized()
        {
            GlazeTree tree = Tree(
                Mon("m0", false, 0, 0, 1920, 1200,
                    Ws("ws1", "1", false, true, new[] { "w-min", "w-float" },
                        Win("w-min", "minimized", false, 12, 62, 1896, 1126),
                        Win("w-float", "floating", false, 300, 200, 800, 600))),
                Mon("m1", true, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", true, true, new string[0])));

            AssertEqual(
                "command focus --container-id w-float",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Cross-monitor picks visible floating window instead of minimized window");
        }

        private static void Test_VerticalMonitorLayout_FindsMonitorUpAndDown()
        {
            GlazeTree tree = Tree(
                Mon("m-top", false, 0, -1080, 1920, 1080,
                    Ws("ws-top", "6", false, true, new[] { "w-top-a", "w-top-b" },
                        Win("w-top-a", "tiling", false, 12, -1018, 1896, 480),
                        Win("w-top-b", "tiling", false, 12, -528, 1896, 480))),
                Mon("m-bot", true, 0, 0, 1920, 1200,
                    Ws("ws-bot", "1", true, true, new[] { "w-min" },
                        Win("w-min", "minimized", true, 12, 62, 1896, 1126))));

            // Going UP into top monitor enters from bottom edge -> picks bottom-most tiling window w-top-b
            AssertEqual(
                "command focus --container-id w-top-b",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Up),
                "Vertical monitor up picks bottom-most tiling window on top monitor");
            AssertNull(
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Down),
                "No monitor below bottom monitor");
        }

        private static void Test_FullscreenFocused_CrossesMonitorOrNoOp()
        {
            GlazeTree tree = Tree(
                Mon("m0", true, 0, 0, 1920, 1200,
                    Ws("ws1", "1", true, true, new[] { "w-fs", "w-behind" },
                        Win("w-fs", "fullscreen", true, 0, 0, 1920, 1200),
                        Win("w-behind", "tiling", false, 12, 62, 1896, 1126))),
                Mon("m1", false, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", false, true, new[] { "w-m1" },
                        Win("w-m1", "tiling", false, 1932, 62, 1896, 1006))));

            AssertEqual(
                "command focus --container-id w-m1",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Fullscreen crosses to right monitor");
            AssertNull(
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Fullscreen with no monitor left stays no-op");
        }

        private static void Test_NullOrEmptyTree_ReturnsNullSafely()
        {
            AssertNull(SmartFocusEngine.DecideCommand(null, FocusDirection.Left), "Null tree");
            AssertNull(SmartFocusEngine.DecideCommand(Tree(), FocusDirection.Left), "Empty monitors");
        }

        private static void Test_ScratchpadFloating_CrossesToEmptySecondMonitor()
        {
            GlazeTree tree = Tree(
                Mon("m0", true, 0, 0, 1920, 1200,
                    Ws("ws1", "1", true, true, new[] { "w-scratch", "w-bg" },
                        Win("w-bg", "tiling", false, 12, 62, 1896, 1126),
                        Win("w-scratch", "floating", true, 268, 150, 1382, 900))),
                Mon("m1", false, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", false, true, new string[0])));

            AssertEqual(
                "command focus --workspace-in-direction right",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Right),
                "Scratchpad right crosses into empty monitor 1");
        }

        private static void Test_TwoStackedFloatingWindowsOnEmptyWorkspace_FallsBackToOtherFloating()
        {
            GlazeTree tree = Tree(
                Mon("m0", true, 0, 0, 1920, 1200,
                    Ws("ws1", "1", true, true, new[] { "f1", "f2" },
                        Win("f1", "floating", true, 268, 150, 1382, 900),
                        Win("f2", "floating", false, 268, 150, 1382, 900))));

            AssertEqual(
                "command focus --container-id f2",
                SmartFocusEngine.DecideCommand(tree, FocusDirection.Left),
                "Stacked floating fallback focuses other floating window");
        }

        private static void Test_CliArgParsing_DaemonDirectionAndUri()
        {
            SmartFocusOptions def = SmartFocusOptions.ParseArgs(new string[0]);
            AssertTrue(def.DaemonMode, "Default is daemon mode");
            AssertNull(def.Direction, "Default direction null");
            AssertEqual("ws://127.0.0.1:6123", def.IpcUri, "Default URI");

            SmartFocusOptions oneShot = SmartFocusOptions.ParseArgs(new[] { "right", "--uri", "ws://127.0.0.1:6199" });
            AssertTrue(!oneShot.DaemonMode, "Direction disables daemon mode");
            AssertEqual(FocusDirection.Right, oneShot.Direction.Value, "Parsed direction");
            AssertEqual("ws://127.0.0.1:6199", oneShot.IpcUri, "Custom URI");
        }

        public static int Main()
        {
            Run("Test_ParseDirection_AllValuesAndInvalid", Test_ParseDirection_AllValuesAndInvalid);
            Run("Test_Parser_MonitorsWorkspacesNestedSplitsAndFocusOrder", Test_Parser_MonitorsWorkspacesNestedSplitsAndFocusOrder);
            Run("Test_TilingFocused_DelegatesToNativeFocusDirection", Test_TilingFocused_DelegatesToNativeFocusDirection);
            Run("Test_MinimizedOnlyMonitor_EscapesLeftToNearestEdgeTilingWindow", Test_MinimizedOnlyMonitor_EscapesLeftToNearestEdgeTilingWindow);
            Run("Test_MinimizedOnlyMonitor_EscapesToEmptyOtherMonitorViaWorkspaceInDirection", Test_MinimizedOnlyMonitor_EscapesToEmptyOtherMonitorViaWorkspaceInDirection);
            Run("Test_MinimizedFocusedWithVisibleWindowOnSameWorkspace_FocusesVisibleWindow", Test_MinimizedFocusedWithVisibleWindowOnSameWorkspace_FocusesVisibleWindow);
            Run("Test_ScratchpadFloatingCenteredOverSingleTilingWindow_DualMonitor", Test_ScratchpadFloatingCenteredOverSingleTilingWindow_DualMonitor);
            Run("Test_ScratchpadFloatingCenteredOverTwoSplitTilingWindows", Test_ScratchpadFloatingCenteredOverTwoSplitTilingWindows);
            Run("Test_ScratchpadFloatingAloneOnSecondMonitor_EscapesToFirstMonitor", Test_ScratchpadFloatingAloneOnSecondMonitor_EscapesToFirstMonitor);
            Run("Test_TwoFloatingWindows_PrefersFloatingInDirection", Test_TwoFloatingWindows_PrefersFloatingInDirection);
            Run("Test_EmptyWorkspace_CrossesMonitorAndSkipsHiddenScratchWorkspace", Test_EmptyWorkspace_CrossesMonitorAndSkipsHiddenScratchWorkspace);
            Run("Test_CrossMonitorTarget_PrefersVisibleFloatingOverMinimized", Test_CrossMonitorTarget_PrefersVisibleFloatingOverMinimized);
            Run("Test_VerticalMonitorLayout_FindsMonitorUpAndDown", Test_VerticalMonitorLayout_FindsMonitorUpAndDown);
            Run("Test_FullscreenFocused_CrossesMonitorOrNoOp", Test_FullscreenFocused_CrossesMonitorOrNoOp);
            Run("Test_NullOrEmptyTree_ReturnsNullSafely", Test_NullOrEmptyTree_ReturnsNullSafely);
            Run("Test_ScratchpadFloating_CrossesToEmptySecondMonitor", Test_ScratchpadFloating_CrossesToEmptySecondMonitor);
            Run("Test_TwoStackedFloatingWindowsOnEmptyWorkspace_FallsBackToOtherFloating", Test_TwoStackedFloatingWindowsOnEmptyWorkspace_FallsBackToOtherFloating);
            Run("Test_CliArgParsing_DaemonDirectionAndUri", Test_CliArgParsing_DaemonDirectionAndUri);

            Console.WriteLine(string.Format("Total: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
