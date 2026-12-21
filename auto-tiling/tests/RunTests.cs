using System;
using GlazeAutoTiling;

namespace GlazeAutoTiling.Tests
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

        private static void AssertNotNull(object actual, string label)
        {
            if (actual == null)
                throw new Exception(string.Format("{0}: expected non-null, actual <null>", label));
        }

        private static void AssertEqual<T>(T expected, T actual, string label)
        {
            if (!object.Equals(expected, actual))
                throw new Exception(string.Format("{0}: expected <{1}>, actual <{2}>", label, expected, actual));
        }

        private static ContainerSnapshot TilingWin(string id, int width, int height, bool hasFocus = true)
        {
            return new ContainerSnapshot(id, "window", "tiling", hasFocus, width, height);
        }

        private static void Test_DwindleCascade_16x10_And_16x9()
        {
            AutoTilerEngine engine16x10 = new AutoTilerEngine();
            int[][] dims16x10 = new int[][]
            {
                new int[] { 1896, 1126 },
                new int[] { 943, 1126 },
                new int[] { 943, 558 },
                new int[] { 466, 558 },
                new int[] { 466, 274 }
            };
            TilingDirection[] expectedDirs = new TilingDirection[]
            {
                TilingDirection.Horizontal,
                TilingDirection.Vertical,
                TilingDirection.Horizontal,
                TilingDirection.Vertical,
                TilingDirection.Horizontal
            };

            for (int i = 0; i < dims16x10.Length; i++)
            {
                string id = "win-1610-" + i;
                TilingCommand cmd = engine16x10.Process(TilingWin(id, dims16x10[i][0], dims16x10[i][1]));
                AssertNotNull(cmd, "16x10 step " + i);
                AssertEqual(id, cmd.ContainerId, "16x10 id " + i);
                AssertEqual(expectedDirs[i], cmd.Direction, "16x10 dir " + i);
                string dirText = expectedDirs[i] == TilingDirection.Horizontal ? "horizontal" : "vertical";
                AssertEqual("command --id " + id + " set-tiling-direction " + dirText, cmd.ToIpcCommand(), "16x10 wire cmd " + i);
            }

            AutoTilerEngine engine16x9 = new AutoTilerEngine();
            int[][] dims16x9 = new int[][]
            {
                new int[] { 1896, 1006 },
                new int[] { 943, 1006 },
                new int[] { 943, 498 },
                new int[] { 466, 498 },
                new int[] { 466, 244 }
            };

            for (int i = 0; i < dims16x9.Length; i++)
            {
                string id = "win-1609-" + i;
                TilingCommand cmd = engine16x9.Process(TilingWin(id, dims16x9[i][0], dims16x9[i][1]));
                AssertNotNull(cmd, "16x9 step " + i);
                AssertEqual(expectedDirs[i], cmd.Direction, "16x9 dir " + i);
            }
        }

        private static void Test_SquareTieBreaksToHorizontal()
        {
            AutoTilerEngine engine = new AutoTilerEngine();
            TilingCommand cmd = engine.Process(TilingWin("sq-1", 500, 500));
            AssertNotNull(cmd, "Square command");
            AssertEqual(TilingDirection.Horizontal, cmd.Direction, "Square tie-break");
        }

        private static void Test_EmptyWorkspace_SetsHorizontalOrVertical()
        {
            AutoTilerEngine engine = new AutoTilerEngine();

            TilingCommand landscape = engine.Process(new ContainerSnapshot("ws-1", "workspace", null, true, 1896, 1126));
            AssertNotNull(landscape, "Landscape workspace");
            AssertEqual(TilingDirection.Horizontal, landscape.Direction, "Landscape workspace dir");
            AssertEqual("command --id ws-1 set-tiling-direction horizontal", landscape.ToIpcCommand(), "Landscape workspace cmd");

            TilingCommand portrait = engine.Process(new ContainerSnapshot("ws-2", "workspace", null, true, 1080, 1920));
            AssertNotNull(portrait, "Portrait workspace");
            AssertEqual(TilingDirection.Vertical, portrait.Direction, "Portrait workspace dir");
            AssertEqual("command --id ws-2 set-tiling-direction vertical", portrait.ToIpcCommand(), "Portrait workspace cmd");
        }

        private static void Test_DedupProtectsManualAltV_AndRecalculatesOnResizeOrFocusChange()
        {
            AutoTilerEngine engine = new AutoTilerEngine();

            TilingCommand first = engine.Process(TilingWin("w1", 943, 1126));
            AssertNotNull(first, "First w1");
            AssertEqual(TilingDirection.Vertical, first.Direction, "First w1 dir");

            // Duplicate event with identical (id, width, height) is suppressed (protects manual Alt+V)
            TilingCommand dup = engine.Process(TilingWin("w1", 943, 1126));
            AssertNull(dup, "Duplicate w1 suppressed");

            // Sibling closed -> w1 expands to full width -> must recalculate
            TilingCommand expanded = engine.Process(TilingWin("w1", 1896, 1126));
            AssertNotNull(expanded, "Expanded w1");
            AssertEqual(TilingDirection.Horizontal, expanded.Direction, "Expanded w1 dir");

            // Focus moves to w2 and back to w1 -> must recalculate w1
            TilingCommand w2 = engine.Process(TilingWin("w2", 943, 1126));
            AssertNotNull(w2, "Focus w2");
            AssertEqual(TilingDirection.Vertical, w2.Direction, "Focus w2 dir");

            TilingCommand backToW1 = engine.Process(TilingWin("w1", 1896, 1126));
            AssertNotNull(backToW1, "Back to w1");
            AssertEqual(TilingDirection.Horizontal, backToW1.Direction, "Back to w1 dir");
        }

        private static void Test_FloatingMinimizedFullscreen_IgnoredWithoutMutatingDedup()
        {
            AutoTilerEngine engine = new AutoTilerEngine();

            TilingCommand tiled = engine.Process(TilingWin("w1", 943, 1126));
            AssertNotNull(tiled, "Initial tiled");
            AssertEqual(TilingDirection.Vertical, tiled.Direction, "Initial tiled dir");

            AssertNull(engine.Process(new ContainerSnapshot("f1", "window", "floating", true, 800, 400)), "Floating ignored");
            AssertNull(engine.Process(new ContainerSnapshot("m1", "window", "minimized", false, 183, 26)), "Minimized ignored");
            AssertNull(engine.Process(new ContainerSnapshot("fs1", "window", "fullscreen", true, 1920, 1200)), "Fullscreen ignored");

            // Returning to same tiled window with unchanged geometry keeps dedup intact (protects manual Alt+V)
            AssertNull(engine.Process(TilingWin("w1", 943, 1126)), "Dedup preserved across floating/minimized/fullscreen");
        }

        private static void Test_ResetClearsDedupCache_ForReconnect()
        {
            AutoTilerEngine engine = new AutoTilerEngine();

            TilingCommand first = engine.Process(TilingWin("w1", 943, 1126));
            AssertNotNull(first, "Before reset");

            AssertNull(engine.Process(TilingWin("w1", 943, 1126)), "Deduped before reset");

            engine.Reset();

            TilingCommand afterReset = engine.Process(TilingWin("w1", 943, 1126));
            AssertNotNull(afterReset, "Re-emitted after reset");
            AssertEqual(TilingDirection.Vertical, afterReset.Direction, "Dir after reset");
        }

        private static void Test_Parser_EventsAndQueryFocused()
        {
            string focusChangedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focus_changed\",\"focusedContainer\":{\"type\":\"window\",\"id\":\"w-focus\",\"hasFocus\":true,\"width\":624,\"height\":1126,\"state\":{\"type\":\"tiling\"}}}}";
            IpcParsedMessage focusMsg = IpcMessageParser.Parse(focusChangedJson);
            AssertEqual(IpcMessageKind.EvaluateContainer, focusMsg.Kind, "focus_changed kind");
            AssertNotNull(focusMsg.Container, "focus_changed container");
            AssertEqual("w-focus", focusMsg.Container.Id, "focus_changed id");
            AssertEqual("window", focusMsg.Container.Type, "focus_changed type");
            AssertEqual("tiling", focusMsg.Container.StateType, "focus_changed state");
            AssertEqual(624, focusMsg.Container.Width, "focus_changed width");
            AssertEqual(1126, focusMsg.Container.Height, "focus_changed height");

            string movedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focused_container_moved\",\"focusedContainer\":{\"type\":\"window\",\"id\":\"w-moved\",\"hasFocus\":true,\"width\":943,\"height\":558,\"state\":{\"type\":\"tiling\"}}}}";
            IpcParsedMessage movedMsg = IpcMessageParser.Parse(movedJson);
            AssertEqual(IpcMessageKind.EvaluateContainer, movedMsg.Kind, "focused_container_moved kind");
            AssertEqual("w-moved", movedMsg.Container.Id, "focused_container_moved id");
            AssertEqual(943, movedMsg.Container.Width, "focused_container_moved width");
            AssertEqual(558, movedMsg.Container.Height, "focused_container_moved height");

            string managedFocusedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"window_managed\",\"managedWindow\":{\"type\":\"window\",\"id\":\"w-new\",\"hasFocus\":true,\"width\":943,\"height\":1126,\"state\":{\"type\":\"tiling\"}}}}";
            IpcParsedMessage managedFocused = IpcMessageParser.Parse(managedFocusedJson);
            AssertEqual(IpcMessageKind.EvaluateContainer, managedFocused.Kind, "window_managed focused kind");
            AssertEqual("w-new", managedFocused.Container.Id, "window_managed focused id");

            string managedBgJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"window_managed\",\"managedWindow\":{\"type\":\"window\",\"id\":\"w-bg\",\"hasFocus\":false,\"width\":943,\"height\":1126,\"state\":{\"type\":\"tiling\"}}}}";
            IpcParsedMessage managedBg = IpcMessageParser.Parse(managedBgJson);
            AssertEqual(IpcMessageKind.QueryFocused, managedBg.Kind, "window_managed unfocused tiling triggers query focused");

            string managedFloatingJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"window_managed\",\"managedWindow\":{\"type\":\"window\",\"id\":\"w-flt\",\"hasFocus\":true,\"width\":500,\"height\":300,\"state\":{\"type\":\"floating\"}}}}";
            IpcParsedMessage managedFloating = IpcMessageParser.Parse(managedFloatingJson);
            AssertEqual(IpcMessageKind.Ignore, managedFloating.Kind, "window_managed floating ignored");

            string unmanagedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"window_unmanaged\",\"unmanagedId\":\"w-old\",\"unmanagedHandle\":12345}}";
            IpcParsedMessage unmanagedMsg = IpcMessageParser.Parse(unmanagedJson);
            AssertEqual(IpcMessageKind.QueryFocused, unmanagedMsg.Kind, "window_unmanaged triggers query focused");

            string wsActivatedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"workspace_activated\",\"activatedWorkspace\":{\"type\":\"workspace\",\"id\":\"ws-1\",\"width\":1896,\"height\":1126}}}";
            IpcParsedMessage wsActivatedMsg = IpcMessageParser.Parse(wsActivatedJson);
            AssertEqual(IpcMessageKind.QueryFocused, wsActivatedMsg.Kind, "workspace_activated triggers query focused");

            string tilingDirChangedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"tiling_direction_changed\",\"newTilingDirection\":\"vertical\"}}";
            IpcParsedMessage dirChangedMsg = IpcMessageParser.Parse(tilingDirChangedJson);
            AssertEqual(IpcMessageKind.Ignore, dirChangedMsg.Kind, "tiling_direction_changed ignored");

            string queryFocusedResp = "{\"messageType\":\"client_response\",\"clientMessage\":\"query focused\",\"data\":{\"focused\":{\"type\":\"workspace\",\"id\":\"ws-empty\",\"hasFocus\":true,\"width\":1896,\"height\":1126}},\"error\":null,\"success\":true}";
            IpcParsedMessage queryRespMsg = IpcMessageParser.Parse(queryFocusedResp);
            AssertEqual(IpcMessageKind.EvaluateContainer, queryRespMsg.Kind, "query focused response kind");
            AssertEqual("ws-empty", queryRespMsg.Container.Id, "query focused id");
            AssertEqual("workspace", queryRespMsg.Container.Type, "query focused type");

            string subResp = "{\"messageType\":\"client_response\",\"clientMessage\":\"sub -e focus_changed\",\"data\":{\"subscriptionId\":\"sub-1\"},\"error\":null,\"success\":true}";
            AssertEqual(IpcMessageKind.Ignore, IpcMessageParser.Parse(subResp).Kind, "sub response ignored");

            string cmdResp = "{\"messageType\":\"client_response\",\"clientMessage\":\"command --id w1 set-tiling-direction vertical\",\"data\":{},\"error\":null,\"success\":true}";
            AssertEqual(IpcMessageKind.Ignore, IpcMessageParser.Parse(cmdResp).Kind, "command response ignored");
        }

        private static void Test_InvalidInputs_MalformedJsonNullStateZeroDimensions()
        {
            AssertEqual(IpcMessageKind.Ignore, IpcMessageParser.Parse(null).Kind, "null json");
            AssertEqual(IpcMessageKind.Ignore, IpcMessageParser.Parse("").Kind, "empty json");
            AssertEqual(IpcMessageKind.Ignore, IpcMessageParser.Parse("{not valid json").Kind, "malformed json");

            string missingStateJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focus_changed\",\"focusedContainer\":{\"type\":\"window\",\"id\":\"w-nostate\",\"hasFocus\":true,\"width\":900,\"height\":500}}}";
            IpcParsedMessage missingState = IpcMessageParser.Parse(missingStateJson);

            AutoTilerEngine engine = new AutoTilerEngine();
            if (missingState.Kind == IpcMessageKind.EvaluateContainer)
            {
                AssertNull(engine.Process(missingState.Container), "Window missing state ignored by engine");
            }
            else
            {
                AssertEqual(IpcMessageKind.Ignore, missingState.Kind, "Window missing state ignored by parser");
            }

            AssertNull(engine.Process(null), "null snapshot");
            AssertNull(engine.Process(TilingWin("", 800, 600)), "empty id");
            AssertNull(engine.Process(TilingWin("w-zero-w", 0, 600)), "zero width");
            AssertNull(engine.Process(TilingWin("w-neg-h", 800, -10)), "negative height");
            AssertNull(engine.Process(new ContainerSnapshot("mon-1", "monitor", null, true, 1920, 1200)), "monitor ignored");
            AssertNull(engine.Process(new ContainerSnapshot("split-1", "split", null, true, 1920, 1200)), "split ignored");
        }

        private static void Test_WorkspaceUpdated_And_MonitorUpdated_TriggerQueryFocused()
        {
            string wsUpdatedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"workspace_updated\",\"updatedWorkspace\":{\"type\":\"workspace\",\"id\":\"ws-1\",\"width\":1896,\"height\":1126}}}";
            IpcParsedMessage wsMsg = IpcMessageParser.Parse(wsUpdatedJson);
            AssertEqual(IpcMessageKind.QueryFocused, wsMsg.Kind, "workspace_updated triggers query focused");

            string monUpdatedJson = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"monitor_updated\",\"updatedMonitor\":{\"type\":\"monitor\",\"id\":\"mon-1\",\"width\":1920,\"height\":1200}}}";
            IpcParsedMessage monMsg = IpcMessageParser.Parse(monUpdatedJson);
            AssertEqual(IpcMessageKind.QueryFocused, monMsg.Kind, "monitor_updated triggers query focused");

            AssertTrue(
                GlazeAutoTilingIpcClient.SubscribeCommand.Contains("workspace_updated"),
                "SubscribeCommand must include workspace_updated");
            AssertTrue(
                GlazeAutoTilingIpcClient.SubscribeCommand.Contains("monitor_updated"),
                "SubscribeCommand must include monitor_updated");
        }

        public static int Main()
        {
            Run("Test_DwindleCascade_16x10_And_16x9", Test_DwindleCascade_16x10_And_16x9);
            Run("Test_SquareTieBreaksToHorizontal", Test_SquareTieBreaksToHorizontal);
            Run("Test_EmptyWorkspace_SetsHorizontalOrVertical", Test_EmptyWorkspace_SetsHorizontalOrVertical);
            Run("Test_DedupProtectsManualAltV_AndRecalculatesOnResizeOrFocusChange", Test_DedupProtectsManualAltV_AndRecalculatesOnResizeOrFocusChange);
            Run("Test_FloatingMinimizedFullscreen_IgnoredWithoutMutatingDedup", Test_FloatingMinimizedFullscreen_IgnoredWithoutMutatingDedup);
            Run("Test_ResetClearsDedupCache_ForReconnect", Test_ResetClearsDedupCache_ForReconnect);
            Run("Test_Parser_EventsAndQueryFocused", Test_Parser_EventsAndQueryFocused);
            Run("Test_InvalidInputs_MalformedJsonNullStateZeroDimensions", Test_InvalidInputs_MalformedJsonNullStateZeroDimensions);
            Run("Test_WorkspaceUpdated_And_MonitorUpdated_TriggerQueryFocused", Test_WorkspaceUpdated_And_MonitorUpdated_TriggerQueryFocused);

            Console.WriteLine(string.Format("Total: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
