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

        private static void Test_CliArgParsing_LauncherGuardOptions()
        {
            SmartFocusOptions def = SmartFocusOptions.ParseArgs(new string[0]);
            AssertTrue(!def.DisableLauncherGuard, "Launcher guard enabled by default");
            AssertEqual(1, def.LauncherProcesses.Count, "Default launcher process count");
            AssertEqual("Flow.Launcher", def.LauncherProcesses[0], "Default launcher process");

            SmartFocusOptions custom = SmartFocusOptions.ParseArgs(new[]
            {
                "--daemon",
                "--launcher-process", "Flow.Launcher.exe, PowerToys.Run.EXE",
                "--launcher-process", "keypirinha",
                "--launcher-process", "flow.launcher"
            });
            AssertTrue(!custom.DisableLauncherGuard, "Custom guard enabled");
            AssertEqual(3, custom.LauncherProcesses.Count, "Deduplicated custom launcher processes");
            AssertEqual("Flow.Launcher", custom.LauncherProcesses[0], "Stripped .exe first");
            AssertEqual("PowerToys.Run", custom.LauncherProcesses[1], "Stripped .EXE second");
            AssertEqual("keypirinha", custom.LauncherProcesses[2], "Appended third");

            SmartFocusOptions disabled = SmartFocusOptions.ParseArgs(new[] { "--no-launcher-guard" });
            AssertTrue(disabled.DisableLauncherGuard, "Guard disabled via flag");
        }

        private static void Test_LauncherGuard_EmptyWorkspace_HideBeforeForeground_RestoresAndEntersPendingSpawn()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.SyncFromTree(Tree(
                Mon("m0", false, 0, 0, 1920, 1200,
                    Ws("ws1", "1", false, true, new[] { "w1" },
                        Win("w1", "tiling", false, 12, 62, 1896, 1126))),
                Mon("m1", true, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", true, true, new string[0]))));

            IntPtr launcherHwnd = new IntPtr(0x1234);
            string[] onFg = engine.OnLauncherForeground(launcherHwnd, 500, 1000);
            AssertEqual(0, onFg.Length, "No command on launcher open");
            AssertEqual(LauncherGuardState.Armed, engine.State, "Armed on empty workspace");
            AssertEqual("6", engine.TargetWorkspaceName, "Target workspace is 6");
            AssertEqual(launcherHwnd, engine.ArmedLauncherHwnd, "Armed hwnd tracked");
            AssertEqual((uint)500, engine.ArmedLauncherPid, "Armed pid tracked");

            string[] onHide = engine.OnLauncherHidden(launcherHwnd, 1400, false);
            AssertEqual(1, onHide.Length, "Restores workspace immediately on hide");
            AssertEqual("command focus --workspace 6", onHide[0], "Restore focus command");
            AssertEqual(LauncherGuardState.PendingSpawn, engine.State, "Entered PendingSpawn");
            AssertEqual(IntPtr.Zero, engine.ArmedLauncherHwnd, "Cleared armed hwnd");

            // Subsequent Win32 Z-order fallback foreground event must not duplicate restore or disarm
            string[] onFallbackFg = engine.OnOtherForeground(new IntPtr(0x9999), 1402, false);
            AssertEqual(0, onFallbackFg.Length, "No duplicate restore on fallback foreground");
            AssertEqual(LauncherGuardState.PendingSpawn, engine.State, "Still PendingSpawn waiting for app");
        }

        private static void Test_LauncherGuard_PendingSpawn_WindowLandsOnTarget_DisarmsWithNoExtraCommand()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);

            IntPtr launcherHwnd = new IntPtr(0x1234);
            engine.OnLauncherForeground(launcherHwnd, 500, 200);
            engine.OnLauncherHidden(launcherHwnd, 500, false);

            string[] cmds = engine.OnWindowManaged(new ManagedWindowEvent("w-new", "ws6", "tiling"), 750);
            AssertEqual(0, cmds.Length, "Window already on target workspace needs no move");
            AssertEqual(LauncherGuardState.Idle, engine.State, "Disarmed after target spawn");
        }

        private static void Test_LauncherGuard_PendingSpawn_WindowLandsOnWrongWorkspaceBeforeRestoreConfirmed_MovesAndFocuses()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);

            IntPtr launcherHwnd = new IntPtr(0x1234);
            engine.OnLauncherForeground(launcherHwnd, 500, 200);
            engine.OnLauncherHidden(launcherHwnd, 500, false);

            // Window spawned in split/workspace on Monitor 1 before focus --workspace 6 settled (_restoreConfirmed == false)
            string[] cmds = engine.OnWindowManaged(new ManagedWindowEvent("w-new", "ws1", "tiling"), 620);
            AssertEqual(2, cmds.Length, "Safety net moves and focuses rescued window");
            AssertEqual("command --id w-new move --workspace 6", cmds[0], "Move window to ws 6");
            AssertEqual("command focus --container-id w-new", cmds[1], "Focus moved window");
            AssertEqual(LauncherGuardState.Idle, engine.State, "Disarmed after rescue");
        }

        private static void Test_LauncherGuard_PendingSpawn_WindowRuleAfterRestoreConfirmed_DoesNotOverride()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);

            IntPtr launcherHwnd = new IntPtr(0x1234);
            engine.OnLauncherForeground(launcherHwnd, 500, 200);
            engine.OnLauncherHidden(launcherHwnd, 500, false);

            // Preventive restore confirmed on ws6
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 504);

            // An app with an explicit GlazeWM window_rule (move --workspace 1) lands on ws1 -> must NOT be overridden
            string[] cmds = engine.OnWindowManaged(new ManagedWindowEvent("w-ruled", "ws1", "tiling"), 700);
            AssertEqual(0, cmds.Length, "Explicit window_rule is respected after restore confirmation");
            AssertEqual(LauncherGuardState.Idle, engine.State, "Disarms cleanly");
        }

        private static void Test_LauncherGuard_WindowWalkerForegroundBeforeHide_DisarmsWithoutRestoring()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);

            IntPtr launcherHwnd = new IntPtr(0x1234);
            engine.OnLauncherForeground(launcherHwnd, 500, 200);
            AssertEqual(LauncherGuardState.Armed, engine.State, "Armed");

            // Window Walker calls SetForegroundWindow(target) before Hide(): EVENT_SYSTEM_FOREGROUND arrives first
            // even if Hide() cleared WS_VISIBLE microseconds later
            string[] cmds = engine.OnOtherForeground(new IntPtr(0xABCD), 500, false);
            AssertEqual(0, cmds.Length, "No restore when foreground changed before launcher hid");
            AssertEqual(LauncherGuardState.Idle, engine.State, "Disarmed to respect Window Walker");

            // Late hide after deactivation does nothing
            string[] lateHide = engine.OnLauncherHidden(launcherHwnd, 505, false);
            AssertEqual(0, lateHide.Length, "No restore on late hide after disarm");
        }

        private static void Test_LauncherGuard_MouseClickDismiss_DisarmsWithoutRestoring()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);

            IntPtr launcherHwnd = new IntPtr(0x1234);
            engine.OnLauncherForeground(launcherHwnd, 500, 200);

            string[] cmds = engine.OnLauncherHidden(launcherHwnd, 500, true);
            AssertEqual(0, cmds.Length, "Mouse click dismiss must not restore");
            AssertEqual(LauncherGuardState.Idle, engine.State, "Disarmed on mouse click");
        }

        private static void Test_LauncherGuard_RestoreBeatsFallback_RetriesOnceOnZOrderFocusChanged()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);

            IntPtr launcherHwnd = new IntPtr(0x1234);
            engine.OnLauncherForeground(launcherHwnd, 500, 200);

            // Hide emits first focus --workspace 6 (may arrive at GlazeWM while ws6 is still focused -> no-op)
            string[] hideCmds = engine.OnLauncherHidden(launcherHwnd, 400, false);
            AssertEqual(1, hideCmds.Length, "Initial restore emitted on hide");
            AssertEqual("command focus --workspace 6", hideCmds[0], "Initial restore command");

            // 3ms later GlazeWM processes Windows Z-order fallback and shifts to Monitor 1 window
            string[] retryCmds = engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot(null, null, false, false), 403);
            AssertEqual(1, retryCmds.Length, "Follow-up restore emitted once when fallback arrives before confirmation");
            AssertEqual("command focus --workspace 6", retryCmds[0], "Follow-up restore command");
            AssertEqual(LauncherGuardState.PendingSpawn, engine.State, "Stays PendingSpawn");

            // A second fallback within grace does not spam retries
            string[] noSpam = engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot(null, null, false, false), 410);
            AssertEqual(0, noSpam.Length, "Retry fires at most once");
        }

        private static void Test_LauncherGuard_FocusChangedWhileArmed_WaitsForOrderedWinEvent()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);

            IntPtr launcherHwnd = new IntPtr(0x1234);
            engine.OnLauncherForeground(launcherHwnd, 500, 200);

            // Async IPC focus_changed arrives before STA WinEvent: must NOT disarm or restore prematurely
            string[] ipcCmds = engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot(null, null, false, false), 500);
            AssertEqual(0, ipcCmds.Length, "Async IPC does not prematurely restore while Armed");
            AssertEqual(LauncherGuardState.Armed, engine.State, "Remains Armed until ordered WinEvent decides");

            // STA EVENT_OBJECT_HIDE arrives next -> triggers single restore
            string[] hideCmds = engine.OnLauncherHidden(launcherHwnd, 501, false);
            AssertEqual(1, hideCmds.Length, "Ordered hide triggers restore");
            AssertEqual("command focus --workspace 6", hideCmds[0], "Restored target ws 6");
            AssertEqual(LauncherGuardState.PendingSpawn, engine.State, "Transitioned to PendingSpawn");
        }

        private static void Test_LauncherGuard_SecondaryLauncherWindowSamePid_PreservesPrimaryArmedHwnd()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);

            IntPtr mainHwnd = new IntPtr(0x1234);
            IntPtr childDialogHwnd = new IntPtr(0x5678);
            engine.OnLauncherForeground(mainHwnd, 500, 200);
            engine.OnLauncherForeground(childDialogHwnd, 500, 250);

            AssertEqual(mainHwnd, engine.ArmedLauncherHwnd, "Preserves original armed launcher HWND for same PID");
            string[] childHide = engine.OnLauncherHidden(childDialogHwnd, 300, false);
            AssertEqual(0, childHide.Length, "Hiding secondary dialog does not trigger restore");
            AssertEqual(LauncherGuardState.Armed, engine.State, "Still Armed on primary launcher HWND");
        }

        private static void Test_LauncherGuard_NonEmptyWorkspace_NeverArms()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.SyncFromTree(Tree(
                Mon("m0", true, 0, 0, 1920, 1200,
                    Ws("ws1", "1", true, true, new[] { "w1" },
                        Win("w1", "tiling", true, 12, 62, 1896, 1126)))));

            string[] cmds = engine.OnLauncherForeground(new IntPtr(0x1234), 500, 200);
            AssertEqual(0, cmds.Length, "No commands");
            AssertEqual(LauncherGuardState.Idle, engine.State, "Never arms on occupied workspace");
        }

        private static void Test_LauncherGuard_PendingSpawn_ExpiresLazilyAndDisarmsOnManualSmartFocus()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);
            IntPtr launcherHwnd = new IntPtr(0x1234);

            // Expiry check
            engine.OnLauncherForeground(launcherHwnd, 500, 200);
            engine.OnLauncherHidden(launcherHwnd, 500, false);
            string[] expiredCmds = engine.OnWindowManaged(new ManagedWindowEvent("w-late", "ws1", "tiling"), 4500);
            AssertEqual(0, expiredCmds.Length, "Expired PendingSpawn does not move unrelated late window");
            AssertEqual(LauncherGuardState.Idle, engine.State, "Lazily expired to Idle");

            // Manual smart-focus direction check
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 5000);
            engine.OnLauncherForeground(launcherHwnd, 500, 5100);
            engine.OnLauncherHidden(launcherHwnd, 5200, false);
            engine.OnManualSmartFocusDirection();
            AssertEqual(LauncherGuardState.Idle, engine.State, "Manual smart-focus disarms PendingSpawn");
        }

        private static void Test_LauncherGuard_EscThenSwitchToDisplayedMonitor_DisarmsBeforeNextSpawn()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 100);
            IntPtr launcherHwnd = new IntPtr(0x1234);

            engine.OnLauncherForeground(launcherHwnd, 500, 200);
            engine.OnLauncherHidden(launcherHwnd, 400, false);

            // t+2ms: Win32 Z-order fallback arrives before our focus --workspace 6 settles -> stay PendingSpawn (+ follow-up)
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot(null, null, false, false), 402);
            AssertEqual(LauncherGuardState.PendingSpawn, engine.State, "Z-order fallback before restore confirmation stays PendingSpawn");

            // t+5ms: our focus --workspace 6 settles
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 405);
            AssertEqual(LauncherGuardState.PendingSpawn, engine.State, "Confirmed restore stays PendingSpawn for app launch");

            // t+800ms: user pressed Alt+1 to jump to already-displayed workspace 1 on Monitor 1
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot(null, null, false, false), 1200);
            AssertEqual(LauncherGuardState.Idle, engine.State, "Intentional focus shift after restore confirmation disarms PendingSpawn");

            // t+1000ms: new window opened on Monitor 1 must NOT be yanked back to ws6
            string[] cmds = engine.OnWindowManaged(new ManagedWindowEvent("w-m1", "ws1", "tiling"), 1400);
            AssertEqual(0, cmds.Length, "Window opened after Alt+1 stays on Monitor 1");
        }

        private static void Test_LauncherGuard_MinimizedOnlyWorkspace_CountsAsEmptyAndArms()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.SyncFromTree(Tree(
                Mon("m0", false, 0, 0, 1920, 1200,
                    Ws("ws1", "1", false, true, new[] { "w1" },
                        Win("w1", "tiling", false, 12, 62, 1896, 1126))),
                Mon("m1", true, 1920, 0, 1920, 1080,
                    Ws("ws6", "6", true, true, new[] { "w-min" },
                        Win("w-min", "minimized", true, 1932, 62, 1896, 1006)))));

            engine.OnLauncherForeground(new IntPtr(0x1234), 500, 200);
            AssertEqual(LauncherGuardState.Armed, engine.State, "Minimized-only workspace arms guard");
            AssertEqual("6", engine.TargetWorkspaceName, "Target workspace is 6");
        }

        private static void Test_LauncherGuard_InvalidIdsAndWorkspaceNames_SafeFormatting()
        {
            LauncherGuardEngine engine = new LauncherGuardEngine(3500);
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws-named", "work space", true, false), 100);
            IntPtr launcherHwnd = new IntPtr(0x1234);
            engine.OnLauncherForeground(launcherHwnd, 500, 200);

            string[] hideCmds = engine.OnLauncherHidden(launcherHwnd, 400, false);
            AssertEqual(1, hideCmds.Length, "Quotes workspace name containing whitespace");
            AssertEqual("command focus --workspace \"work space\"", hideCmds[0], "Quoted workspace name");

            string[] badIdCmds = engine.OnWindowManaged(new ManagedWindowEvent("bad id", "ws1", "tiling"), 500);
            AssertEqual(0, badIdCmds.Length, "Rejects container id with whitespace");

            // Reject flag injection and shell-word metacharacters
            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws-flag", "--recent-workspace", true, false), 600);
            engine.OnLauncherForeground(launcherHwnd, 500, 610);
            AssertEqual(LauncherGuardState.Idle, engine.State, "Rejects workspace name starting with dash");

            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws-bs", "foo\\", true, false), 700);
            engine.OnLauncherForeground(launcherHwnd, 500, 710);
            AssertEqual(LauncherGuardState.Idle, engine.State, "Rejects workspace name containing backslash");

            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws-q", "a'b", true, false), 800);
            engine.OnLauncherForeground(launcherHwnd, 500, 810);
            AssertEqual(LauncherGuardState.Idle, engine.State, "Rejects workspace name containing single quote");

            engine.OnGlazeFocusChanged(new WorkspaceFocusSnapshot("ws6", "6", true, false), 900);
            engine.OnLauncherForeground(launcherHwnd, 500, 910);
            engine.OnLauncherHidden(launcherHwnd, 920, false);
            string[] dashIdCmds = engine.OnWindowManaged(new ManagedWindowEvent("--evil", "ws1", "tiling"), 930);
            AssertEqual(0, dashIdCmds.Length, "Rejects container id starting with dash");
        }

        private static void Test_LauncherIpcParser_FocusChangedWorkspaceAndWindowAndManagedWindow()
        {
            string wsFocusJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focus_changed\",\"focusedContainer\":{\"type\":\"workspace\",\"id\":\"ws6\",\"name\":\"6\",\"children\":[]}}}";
            LauncherIpcEvent wsEvt = LauncherIpcParser.Parse(wsFocusJson);
            AssertEqual(LauncherIpcEventKind.FocusChanged, wsEvt.Kind, "Workspace focus_changed parsed");
            AssertTrue(wsEvt.Focus != null && wsEvt.Focus.IsEmpty, "Empty workspace flagged empty");
            AssertEqual("ws6", wsEvt.Focus.WorkspaceId, "Workspace id");
            AssertEqual("6", wsEvt.Focus.WorkspaceName, "Workspace name");

            string winFocusJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focus_changed\",\"focusedContainer\":{\"type\":\"window\",\"id\":\"w1\",\"parentId\":\"ws1\",\"state\":{\"type\":\"tiling\"}}}}";
            LauncherIpcEvent winEvt = LauncherIpcParser.Parse(winFocusJson);
            AssertEqual(LauncherIpcEventKind.FocusChanged, winEvt.Kind, "Window focus_changed parsed");
            AssertTrue(winEvt.Focus != null && !winEvt.Focus.IsEmpty && !winEvt.Focus.NeedsTreeSync, "Tiling window not empty");

            string minFocusJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focus_changed\",\"focusedContainer\":{\"type\":\"window\",\"id\":\"w2\",\"parentId\":\"ws6\",\"state\":{\"type\":\"minimized\"}}}}";
            LauncherIpcEvent minEvt = LauncherIpcParser.Parse(minFocusJson);
            AssertEqual(LauncherIpcEventKind.FocusChanged, minEvt.Kind, "Minimized window focus_changed parsed");
            AssertTrue(minEvt.Focus != null && minEvt.Focus.NeedsTreeSync, "Minimized window requests tree sync");

            string managedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"window_managed\",\"managedWindow\":{\"type\":\"window\",\"id\":\"w99\",\"parentId\":\"ws1\",\"state\":{\"type\":\"tiling\"}}}}";
            LauncherIpcEvent manEvt = LauncherIpcParser.Parse(managedJson);
            AssertEqual(LauncherIpcEventKind.WindowManaged, manEvt.Kind, "window_managed parsed");
            AssertEqual("w99", manEvt.ManagedWindow.WindowId, "Managed window id");
            AssertEqual("ws1", manEvt.ManagedWindow.ParentId, "Managed window parentId");

            string ignoredCmdAck = "{\"messageType\":\"client_response\",\"clientMessage\":\"command focus --workspace 6\",\"success\":true}";
            AssertEqual(LauncherIpcEventKind.Ignore, LauncherIpcParser.Parse(ignoredCmdAck).Kind, "Command response ignored fast");
        }

        private static void Test_LauncherProcessMatcher_NormalizeAndBoundedCache()
        {
            LauncherProcessMatcher matcher = new LauncherProcessMatcher(new[] { "Flow.Launcher.exe", "PowerToys.Run" }, 4, 30000);
            AssertTrue(matcher.IsTargetImagePath(@"C:\Users\forro\scoop\apps\flow-launcher\current\app-2.1.4\Flow.Launcher.exe"), "Matches full path");
            AssertTrue(matcher.IsTargetImagePath("flow.launcher"), "Matches case-insensitive without ext");
            AssertTrue(!matcher.IsTargetImagePath(@"C:\Windows\System32\notepad.exe"), "Rejects unrelated exe");
            AssertNull(SmartFocusOptions.NormalizeProcessName(".exe"), "Literal .exe normalized to null");
            AssertNull(SmartFocusOptions.NormalizeProcessName(@"C:\dir\"), "Trailing slash normalized to null");

            bool cached;
            AssertTrue(!matcher.TryGetCached(100, 1000, out cached), "Cache miss initially");
            matcher.SetCached(100, true, 1000);
            AssertTrue(matcher.TryGetCached(100, 15000, out cached) && cached, "Cache hit before TTL");
            AssertTrue(!matcher.TryGetCached(100, 31001, out cached), "Cache miss after TTL expires");

            // Fill past capacity (4) -> evicts/resets cleanly without unbounded growth
            matcher.SetCached(101, false, 32000);
            matcher.SetCached(102, false, 32000);
            matcher.SetCached(103, false, 32000);
            matcher.SetCached(104, true, 32000);
            matcher.SetCached(105, false, 32000);
            AssertTrue(matcher.CacheCount <= 4, "Cache stays bounded");
            AssertTrue(matcher.TryGetCached(105, 32100, out cached) && !cached, "Latest entry cached after eviction");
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
            Run("Test_CliArgParsing_LauncherGuardOptions", Test_CliArgParsing_LauncherGuardOptions);
            Run("Test_LauncherGuard_EmptyWorkspace_HideBeforeForeground_RestoresAndEntersPendingSpawn", Test_LauncherGuard_EmptyWorkspace_HideBeforeForeground_RestoresAndEntersPendingSpawn);
            Run("Test_LauncherGuard_PendingSpawn_WindowLandsOnTarget_DisarmsWithNoExtraCommand", Test_LauncherGuard_PendingSpawn_WindowLandsOnTarget_DisarmsWithNoExtraCommand);
            Run("Test_LauncherGuard_PendingSpawn_WindowLandsOnWrongWorkspaceBeforeRestoreConfirmed_MovesAndFocuses", Test_LauncherGuard_PendingSpawn_WindowLandsOnWrongWorkspaceBeforeRestoreConfirmed_MovesAndFocuses);
            Run("Test_LauncherGuard_PendingSpawn_WindowRuleAfterRestoreConfirmed_DoesNotOverride", Test_LauncherGuard_PendingSpawn_WindowRuleAfterRestoreConfirmed_DoesNotOverride);
            Run("Test_LauncherGuard_WindowWalkerForegroundBeforeHide_DisarmsWithoutRestoring", Test_LauncherGuard_WindowWalkerForegroundBeforeHide_DisarmsWithoutRestoring);
            Run("Test_LauncherGuard_MouseClickDismiss_DisarmsWithoutRestoring", Test_LauncherGuard_MouseClickDismiss_DisarmsWithoutRestoring);
            Run("Test_LauncherGuard_RestoreBeatsFallback_RetriesOnceOnZOrderFocusChanged", Test_LauncherGuard_RestoreBeatsFallback_RetriesOnceOnZOrderFocusChanged);
            Run("Test_LauncherGuard_FocusChangedWhileArmed_WaitsForOrderedWinEvent", Test_LauncherGuard_FocusChangedWhileArmed_WaitsForOrderedWinEvent);
            Run("Test_LauncherGuard_SecondaryLauncherWindowSamePid_PreservesPrimaryArmedHwnd", Test_LauncherGuard_SecondaryLauncherWindowSamePid_PreservesPrimaryArmedHwnd);
            Run("Test_LauncherGuard_NonEmptyWorkspace_NeverArms", Test_LauncherGuard_NonEmptyWorkspace_NeverArms);
            Run("Test_LauncherGuard_PendingSpawn_ExpiresLazilyAndDisarmsOnManualSmartFocus", Test_LauncherGuard_PendingSpawn_ExpiresLazilyAndDisarmsOnManualSmartFocus);
            Run("Test_LauncherGuard_EscThenSwitchToDisplayedMonitor_DisarmsBeforeNextSpawn", Test_LauncherGuard_EscThenSwitchToDisplayedMonitor_DisarmsBeforeNextSpawn);
            Run("Test_LauncherGuard_MinimizedOnlyWorkspace_CountsAsEmptyAndArms", Test_LauncherGuard_MinimizedOnlyWorkspace_CountsAsEmptyAndArms);
            Run("Test_LauncherGuard_InvalidIdsAndWorkspaceNames_SafeFormatting", Test_LauncherGuard_InvalidIdsAndWorkspaceNames_SafeFormatting);
            Run("Test_LauncherIpcParser_FocusChangedWorkspaceAndWindowAndManagedWindow", Test_LauncherIpcParser_FocusChangedWorkspaceAndWindowAndManagedWindow);
            Run("Test_LauncherProcessMatcher_NormalizeAndBoundedCache", Test_LauncherProcessMatcher_NormalizeAndBoundedCache);

            Console.WriteLine(string.Format("Total: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
