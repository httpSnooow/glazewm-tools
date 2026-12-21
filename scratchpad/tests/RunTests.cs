using System;
using System.Collections.Generic;
using GlazeScratchpad;

namespace GlazeScratchpad.Tests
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

        private static void AssertFalse(bool condition, string message)
        {
            if (condition)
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

        private static void AssertSequenceEqual(IList<string> expected, IList<string> actual, string label)
        {
            if (expected.Count != actual.Count)
            {
                throw new Exception(string.Format(
                    "{0}: expected count {1} [{2}], actual count {3} [{4}]",
                    label,
                    expected.Count,
                    string.Join(" | ", expected),
                    actual.Count,
                    string.Join(" | ", actual)));
            }

            for (int i = 0; i < expected.Count; i++)
            {
                if (!string.Equals(expected[i], actual[i], StringComparison.Ordinal))
                {
                    throw new Exception(string.Format(
                        "{0}[{1}]: expected <{2}>, actual <{3}>",
                        label, i, expected[i], actual[i]));
                }
            }
        }

        private static WindowSnapshot Win(
            string id,
            string wsName,
            string stateType = "tiling",
            bool hasFocus = false,
            string processName = "wezterm-gui",
            string displayState = "shown")
        {
            return new WindowSnapshot(id, wsName, stateType, hasFocus, processName, displayState);
        }

        private static WorkspaceSnapshot Ws(
            string name,
            bool hasFocus,
            bool isDisplayed,
            params WindowSnapshot[] windows)
        {
            return new WorkspaceSnapshot(name, hasFocus, isDisplayed, new List<WindowSnapshot>(windows));
        }

        private static GlazeTreeSnapshot Tree(params WorkspaceSnapshot[] workspaces)
        {
            return new GlazeTreeSnapshot(new List<WorkspaceSnapshot>(workspaces));
        }

        private static void Test_Parser_MonitorsWorkspacesNestedSplitsAndWindows()
        {
            string json = "{"
                + "\"messageType\":\"client_response\","
                + "\"clientMessage\":\"query monitors\","
                + "\"success\":true,"
                + "\"data\":{\"monitors\":["
                + "  {\"type\":\"monitor\",\"id\":\"m1\",\"hasFocus\":true,\"children\":["
                + "    {\"type\":\"workspace\",\"id\":\"ws1\",\"name\":\"1\",\"hasFocus\":true,\"isDisplayed\":true,\"children\":["
                + "      {\"type\":\"split\",\"id\":\"sp1\",\"children\":["
                + "        {\"type\":\"window\",\"id\":\"w1\",\"hasFocus\":true,\"state\":{\"type\":\"tiling\"},\"displayState\":\"shown\",\"processName\":\"wezterm-gui\"}"
                + "      ]},"
                + "      {\"type\":\"window\",\"id\":\"w2\",\"hasFocus\":false,\"state\":{\"type\":\"floating\"},\"displayState\":\"shown\",\"processName\":\"notepad\"}"
                + "    ]},"
                + "    {\"type\":\"workspace\",\"id\":\"wsS\",\"name\":\"S\",\"hasFocus\":false,\"isDisplayed\":false,\"children\":["
                + "      {\"type\":\"window\",\"id\":\"w3\",\"hasFocus\":false,\"state\":{\"type\":\"floating\"},\"displayState\":\"hidden\",\"processName\":\"wezterm-gui\"}"
                + "    ]}"
                + "  ]}"
                + "]}}";

            GlazeTreeSnapshot tree = GlazeTreeParser.ParseMonitorsResponse(json);
            AssertTrue(tree != null, "Tree parsed");
            AssertEqual(2, tree.Workspaces.Count, "Workspace count");
            AssertEqual("1", tree.Workspaces[0].Name, "First ws name");
            AssertTrue(tree.Workspaces[0].HasFocus, "First ws focused");
            AssertEqual(2, tree.Workspaces[0].Windows.Count, "Nested split + direct window count");
            AssertEqual("w1", tree.Workspaces[0].Windows[0].Id, "Nested window id");
            AssertEqual("tiling", tree.Workspaces[0].Windows[0].StateType, "Nested window state");
            AssertTrue(tree.Workspaces[0].Windows[0].HasFocus, "Nested window focused");
            AssertEqual("w2", tree.Workspaces[0].Windows[1].Id, "Direct floating window id");
            AssertEqual("S", tree.Workspaces[1].Name, "Scratch ws name");
            AssertEqual(1, tree.Workspaces[1].Windows.Count, "Scratch window count");
            AssertEqual("w3", tree.Workspaces[1].Windows[0].Id, "Scratch window id");

            AssertNull(GlazeTreeParser.ParseMonitorsResponse(null), "Null JSON");
            AssertNull(GlazeTreeParser.ParseMonitorsResponse("{bad json"), "Malformed JSON");
            AssertNull(GlazeTreeParser.ParseMonitorsResponse("{\"success\":false}"), "Unsuccessful response");
        }

        private static void Test_Stash_MovesFocusedWindowToScratchWorkspace_AndUpdatesStack()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", true, true,
                    Win("w-main", "1", "tiling", true, "wezterm-gui"),
                    Win("w-other", "1", "tiling", false, "zen")));

            ScratchpadState state = new ScratchpadState();
            ScratchpadOptions opts = ScratchpadOptions.CreateDefault();

            ScratchpadPlan plan = ScratchpadEngine.PlanStash(tree, state, opts);

            AssertSequenceEqual(
                new[] { "command --id w-main move --workspace S" },
                plan.Commands,
                "Stash commands");
            AssertFalse(plan.ShouldSpawn, "Stash never spawns");
            AssertNull(plan.NextState.ActiveWindowId, "No active popped window after stash");
            AssertSequenceEqual(new[] { "w-main" }, plan.NextState.Stack, "Stack contains stashed window");
        }

        private static void Test_Stash_EmptyWorkspaceOrAlreadyInScratch_IsNoOp()
        {
            ScratchpadOptions opts = ScratchpadOptions.CreateDefault();

            GlazeTreeSnapshot emptyTree = Tree(Ws("1", true, true));
            ScratchpadPlan emptyPlan = ScratchpadEngine.PlanStash(emptyTree, new ScratchpadState(), opts);
            AssertEqual(0, emptyPlan.Commands.Count, "Empty ws stash no-op");

            GlazeTreeSnapshot onScratchTree = Tree(
                Ws("S", true, true, Win("w-s", "S", "floating", true)));
            ScratchpadPlan scratchPlan = ScratchpadEngine.PlanStash(onScratchTree, new ScratchpadState(), opts);
            AssertEqual(0, scratchPlan.Commands.Count, "Already on S stash no-op");
        }

        private static void Test_Toggle_WhenWindowInScratch_PopsOutFloatingCenteredOnTopAndFocuses()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", true, true, Win("w-editor", "1", "tiling", true, "Code")),
                Ws("S", false, false, Win("w-term", "S", "tiling", false, "wezterm-gui")));

            ScratchpadState state = new ScratchpadState();
            state.Stack.Add("w-term");

            ScratchpadOptions opts = ScratchpadOptions.CreateDefault();
            ScratchpadPlan plan = ScratchpadEngine.PlanToggle(tree, state, opts);

            AssertSequenceEqual(
                new[]
                {
                    "command --id w-term move --workspace 1",
                    "command --id w-term set-floating --centered=true --shown-on-top=true --width 72% --height 75%",
                    "command focus --container-id w-term"
                },
                plan.Commands,
                "Pop-out commands");
            AssertFalse(plan.ShouldSpawn, "Should not spawn when S has window");
            AssertEqual("w-term", plan.NextState.ActiveWindowId, "ActiveWindowId set");
            AssertEqual("w-editor", plan.NextState.PreviousFocusId, "PreviousFocusId recorded");
            AssertSequenceEqual(new[] { "w-term" }, plan.NextState.Stack, "Stack keeps w-term at top");
        }

        private static void Test_Toggle_WhenActiveOnCurrentWorkspace_HidesBackToScratchAndRestoresFocus()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", true, true,
                    Win("w-editor", "1", "tiling", false, "Code"),
                    Win("w-term", "1", "floating", true, "wezterm-gui")));

            ScratchpadState state = new ScratchpadState
            {
                ActiveWindowId = "w-term",
                PreviousFocusId = "w-editor"
            };
            state.Stack.Add("w-term");

            ScratchpadOptions opts = ScratchpadOptions.CreateDefault();
            ScratchpadPlan plan = ScratchpadEngine.PlanToggle(tree, state, opts);

            AssertSequenceEqual(
                new[]
                {
                    "command --id w-term move --workspace S",
                    "command focus --container-id w-editor"
                },
                plan.Commands,
                "Hide commands");
            AssertNull(plan.NextState.ActiveWindowId, "ActiveWindowId cleared");
            AssertNull(plan.NextState.PreviousFocusId, "PreviousFocusId cleared");
            AssertSequenceEqual(new[] { "w-term" }, plan.NextState.Stack, "Stack preserves w-term");
        }

        private static void Test_Toggle_WhenActiveOnDifferentWorkspace_SummonsToCurrentWorkspace()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", false, false, Win("w-term", "1", "floating", false, "wezterm-gui")),
                Ws("2", true, true, Win("w-browser", "2", "tiling", true, "zen")));

            ScratchpadState state = new ScratchpadState
            {
                ActiveWindowId = "w-term",
                PreviousFocusId = "w-old"
            };
            state.Stack.Add("w-term");

            ScratchpadOptions opts = ScratchpadOptions.CreateDefault();
            ScratchpadPlan plan = ScratchpadEngine.PlanToggle(tree, state, opts);

            AssertSequenceEqual(
                new[]
                {
                    "command --id w-term move --workspace 2",
                    "command --id w-term set-floating --centered=true --shown-on-top=true --width 72% --height 75%",
                    "command focus --container-id w-term"
                },
                plan.Commands,
                "Summon across workspaces");
            AssertEqual("w-term", plan.NextState.ActiveWindowId, "ActiveWindowId remains w-term");
            AssertEqual("w-browser", plan.NextState.PreviousFocusId, "PreviousFocusId updated to ws2 window");
        }

        private static void Test_Toggle_WhenFocusedOnScratchWorkspaceItself_ReturnsToRecentWorkspace()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", false, false, Win("w-editor", "1", "tiling", false)),
                Ws("S", true, true, Win("w-term", "S", "floating", true)));

            ScratchpadOptions opts = ScratchpadOptions.CreateDefault();
            ScratchpadPlan plan = ScratchpadEngine.PlanToggle(tree, new ScratchpadState(), opts);

            AssertSequenceEqual(
                new[] { "command focus --recent-workspace" },
                plan.Commands,
                "Escape from scratch workspace");
            AssertFalse(plan.ShouldSpawn, "Must not spawn when escaping S");
        }

        private static void Test_Toggle_WhenScratchEmpty_RequestsSpawnOrRespectsNoSpawn()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", true, true, Win("w-editor", "1", "tiling", true, "Code")));

            ScratchpadOptions defaultOpts = ScratchpadOptions.CreateDefault();
            ScratchpadPlan spawnPlan = ScratchpadEngine.PlanToggle(tree, new ScratchpadState(), defaultOpts);
            AssertTrue(spawnPlan.ShouldSpawn, "Requests spawn when scratchpad is empty");
            AssertEqual("wezterm-gui", spawnPlan.SpawnCommand, "Default spawn command");
            AssertEqual("w-editor", spawnPlan.NextState.PreviousFocusId, "Saves previous focus before spawn");
            AssertEqual(0, spawnPlan.Commands.Count, "No premature IPC commands before spawn");

            ScratchpadOptions noSpawnOpts = ScratchpadOptions.CreateDefault();
            noSpawnOpts.SpawnCommand = null;
            ScratchpadPlan noSpawnPlan = ScratchpadEngine.PlanToggle(tree, new ScratchpadState(), noSpawnOpts);
            AssertFalse(noSpawnPlan.ShouldSpawn, "Respects --no-spawn");
            AssertEqual(0, noSpawnPlan.Commands.Count, "No commands when --no-spawn and empty");
        }

        private static void Test_Toggle_MultipleStashedWindows_UsesMruAndReconcilesDeadAndUntracked()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", true, true, Win("w-code", "1", "tiling", true, "Code")),
                Ws("S", false, false,
                    Win("w-untracked", "S", "tiling", false, "notepad"),
                    Win("w-mru", "S", "floating", false, "wezterm-gui")));

            ScratchpadState state = new ScratchpadState
            {
                ActiveWindowId = "w-dead-active"
            };
            state.Stack.Add("w-dead-1");
            state.Stack.Add("w-mru");

            ScratchpadOptions opts = ScratchpadOptions.CreateDefault();
            ScratchpadPlan plan = ScratchpadEngine.PlanToggle(tree, state, opts);

            AssertEqual("w-mru", plan.NextState.ActiveWindowId, "MRU window chosen over untracked");
            AssertSequenceEqual(new[] { "w-mru", "w-untracked" }, plan.NextState.Stack, "Dead IDs pruned, untracked adopted");
        }

        private static void Test_OnSpawnedWindowManaged_FloatsAndTracksNewWindow()
        {
            string eventJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"window_managed\",\"managedWindow\":{\"type\":\"window\",\"id\":\"w-spawned\",\"hasFocus\":true,\"state\":{\"type\":\"tiling\"},\"processName\":\"wezterm-gui\"}}}";

            string managedId = GlazeTreeParser.TryParseManagedWindowId(eventJson);
            AssertEqual("w-spawned", managedId, "Parsed managedWindow id");

            ScratchpadState preState = new ScratchpadState { PreviousFocusId = "w-editor" };
            ScratchpadOptions opts = ScratchpadOptions.CreateDefault();
            ScratchpadPlan postPlan = ScratchpadEngine.PlanPostSpawn("w-spawned", preState, opts);

            AssertSequenceEqual(
                new[]
                {
                    "command --id w-spawned set-floating --centered=true --shown-on-top=true --width 72% --height 75%",
                    "command focus --container-id w-spawned"
                },
                postPlan.Commands,
                "Post-spawn float and focus commands");
            AssertEqual("w-spawned", postPlan.NextState.ActiveWindowId, "Spawned window tracked as active");
            AssertEqual("w-editor", postPlan.NextState.PreviousFocusId, "PreviousFocusId preserved");
            AssertSequenceEqual(new[] { "w-spawned" }, postPlan.NextState.Stack, "Spawned window on top of stack");
        }

        private static void Test_StateSerialization_RoundTripAndCorruptInput()
        {
            ScratchpadState orig = new ScratchpadState
            {
                ActiveWindowId = "id-active",
                PreviousFocusId = "id-prev"
            };
            orig.Stack.Add("id-active");
            orig.Stack.Add("id-second");

            string json = ScratchpadStateCodec.Serialize(orig);
            ScratchpadState decoded = ScratchpadStateCodec.Deserialize(json);

            AssertEqual("id-active", decoded.ActiveWindowId, "Round-trip ActiveWindowId");
            AssertEqual("id-prev", decoded.PreviousFocusId, "Round-trip PreviousFocusId");
            AssertSequenceEqual(new[] { "id-active", "id-second" }, decoded.Stack, "Round-trip Stack");

            ScratchpadState corrupt = ScratchpadStateCodec.Deserialize("{broken");
            AssertNull(corrupt.ActiveWindowId, "Corrupt fallback ActiveWindowId");
            AssertEqual(0, corrupt.Stack.Count, "Corrupt fallback empty Stack");
        }

        private static void Test_CliArgParsing_AllFlagsAndDefaults()
        {
            ScratchpadOptions def = ScratchpadOptions.ParseArgs(new string[0]);
            AssertEqual(ScratchpadAction.Toggle, def.Action, "Default action toggle");
            AssertEqual("S", def.ScratchWorkspace, "Default workspace S");
            AssertEqual("72%", def.Width, "Default width");
            AssertEqual("75%", def.Height, "Default height");
            AssertEqual("wezterm-gui", def.SpawnCommand, "Default spawn");
            AssertEqual("ws://127.0.0.1:6123", def.IpcUri, "Default IPC URI");

            ScratchpadOptions custom = ScratchpadOptions.ParseArgs(new[]
            {
                "stash",
                "--workspace", "scratch",
                "--width", "80%",
                "--height", "85%",
                "--no-spawn",
                "--uri", "ws://127.0.0.1:6124"
            });
            AssertEqual(ScratchpadAction.Stash, custom.Action, "Parsed stash action");
            AssertEqual("scratch", custom.ScratchWorkspace, "Custom workspace");
            AssertEqual("80%", custom.Width, "Custom width");
            AssertEqual("85%", custom.Height, "Custom height");
            AssertNull(custom.SpawnCommand, "No-spawn clears SpawnCommand");
            AssertEqual("ws://127.0.0.1:6124", custom.IpcUri, "Custom URI");
        }

        private static void Test_Toggle_UnfocusedActiveOnCurrentWorkspace_HidesWithoutStealingFocus()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", true, true,
                    Win("w-editor", "1", "tiling", true, "Code"),
                    Win("w-term", "1", "floating", false, "wezterm-gui")));

            ScratchpadState state = new ScratchpadState
            {
                ActiveWindowId = "w-term",
                PreviousFocusId = "w-other"
            };
            state.Stack.Add("w-term");

            ScratchpadPlan plan = ScratchpadEngine.PlanToggle(tree, state, ScratchpadOptions.CreateDefault());

            AssertSequenceEqual(
                new[] { "command --id w-term move --workspace S" },
                plan.Commands,
                "Hides without overriding user focus");
            AssertNull(plan.NextState.ActiveWindowId, "ActiveWindowId cleared");
        }

        private static void Test_Toggle_DualMonitorDisplayedWorkspaces_SummonsToFocusedMonitor()
        {
            GlazeTreeSnapshot tree = Tree(
                Ws("1", false, true, Win("w-term", "1", "floating", false, "wezterm-gui")),
                Ws("6", true, true, Win("w-browser", "6", "tiling", true, "zen")));

            ScratchpadState state = new ScratchpadState
            {
                ActiveWindowId = "w-term"
            };
            state.Stack.Add("w-term");

            ScratchpadPlan plan = ScratchpadEngine.PlanToggle(tree, state, ScratchpadOptions.CreateDefault());

            AssertSequenceEqual(
                new[]
                {
                    "command --id w-term move --workspace 6",
                    "command --id w-term set-floating --centered=true --shown-on-top=true --width 72% --height 75%",
                    "command focus --container-id w-term"
                },
                plan.Commands,
                "Summons across displayed dual monitors");
            AssertEqual("w-browser", plan.NextState.PreviousFocusId, "Records focused window on second monitor");
        }

        public static int Main()
        {
            Run("Test_Parser_MonitorsWorkspacesNestedSplitsAndWindows", Test_Parser_MonitorsWorkspacesNestedSplitsAndWindows);
            Run("Test_Stash_MovesFocusedWindowToScratchWorkspace_AndUpdatesStack", Test_Stash_MovesFocusedWindowToScratchWorkspace_AndUpdatesStack);
            Run("Test_Stash_EmptyWorkspaceOrAlreadyInScratch_IsNoOp", Test_Stash_EmptyWorkspaceOrAlreadyInScratch_IsNoOp);
            Run("Test_Toggle_WhenWindowInScratch_PopsOutFloatingCenteredOnTopAndFocuses", Test_Toggle_WhenWindowInScratch_PopsOutFloatingCenteredOnTopAndFocuses);
            Run("Test_Toggle_WhenActiveOnCurrentWorkspace_HidesBackToScratchAndRestoresFocus", Test_Toggle_WhenActiveOnCurrentWorkspace_HidesBackToScratchAndRestoresFocus);
            Run("Test_Toggle_WhenActiveOnDifferentWorkspace_SummonsToCurrentWorkspace", Test_Toggle_WhenActiveOnDifferentWorkspace_SummonsToCurrentWorkspace);
            Run("Test_Toggle_WhenFocusedOnScratchWorkspaceItself_ReturnsToRecentWorkspace", Test_Toggle_WhenFocusedOnScratchWorkspaceItself_ReturnsToRecentWorkspace);
            Run("Test_Toggle_WhenScratchEmpty_RequestsSpawnOrRespectsNoSpawn", Test_Toggle_WhenScratchEmpty_RequestsSpawnOrRespectsNoSpawn);
            Run("Test_Toggle_MultipleStashedWindows_UsesMruAndReconcilesDeadAndUntracked", Test_Toggle_MultipleStashedWindows_UsesMruAndReconcilesDeadAndUntracked);
            Run("Test_OnSpawnedWindowManaged_FloatsAndTracksNewWindow", Test_OnSpawnedWindowManaged_FloatsAndTracksNewWindow);
            Run("Test_StateSerialization_RoundTripAndCorruptInput", Test_StateSerialization_RoundTripAndCorruptInput);
            Run("Test_CliArgParsing_AllFlagsAndDefaults", Test_CliArgParsing_AllFlagsAndDefaults);
            Run("Test_Toggle_UnfocusedActiveOnCurrentWorkspace_HidesWithoutStealingFocus", Test_Toggle_UnfocusedActiveOnCurrentWorkspace_HidesWithoutStealingFocus);
            Run("Test_Toggle_DualMonitorDisplayedWorkspaces_SummonsToFocusedMonitor", Test_Toggle_DualMonitorDisplayedWorkspaces_SummonsToFocusedMonitor);

            Console.WriteLine(string.Format("Total: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
