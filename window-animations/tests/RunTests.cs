using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GlazeWindowAnimations;

namespace GlazeWindowAnimations.Tests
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

        private static void AssertEqual<T>(T expected, T actual, string label)
        {
            if (!object.Equals(expected, actual))
                throw new Exception(string.Format(CultureInfo.InvariantCulture, "{0}: expected <{1}>, actual <{2}>", label, expected, actual));
        }

        private static void AssertNear(double expected, double actual, double epsilon, string label)
        {
            if (Math.Abs(expected - actual) > epsilon || double.IsNaN(actual))
                throw new Exception(string.Format(CultureInfo.InvariantCulture, "{0}: expected <{1}> (+/-{2}), actual <{3}>", label, expected, epsilon, actual));
        }

        public static int Main()
        {
            Run("Config_Defaults_MatchSpec", delegate
            {
                AnimationConfig cfg = AnimationConfig.CreateDefault();
                AssertEqual(180, cfg.DurationMs, "DurationMs");
                AssertNear(0.05, cfg.BezierX1, 1e-6, "BezierX1");
                AssertNear(0.90, cfg.BezierY1, 1e-6, "BezierY1");
                AssertNear(0.10, cfg.BezierX2, 1e-6, "BezierX2");
                AssertNear(1.05, cfg.BezierY2, 1e-6, "BezierY2");
                AssertEqual(10, cfg.TriggerThresholdPx, "TriggerThresholdPx");
                AssertEqual(true, cfg.RoundedCorners, "RoundedCorners");
                AssertEqual(true, cfg.UseVsync, "UseVsync");
                AssertEqual(144, cfg.FallbackFps, "FallbackFps");
                AssertEqual(2, cfg.HandoffDelayFrames, "HandoffDelayFrames");
                AssertEqual(StretchMode.Halftone, cfg.StretchMode, "StretchMode");
                AssertEqual(true, cfg.FocusedOnTop, "FocusedOnTop");
                AssertEqual("ws://127.0.0.1:6123", cfg.IpcUri, "IpcUri");
            });

            Run("Config_PartialJsonAndClamping_HandlesExtremesAndMalformed", delegate
            {
                AnimationConfig clamped = AnimationConfig.LoadFromJson(
                    "{\"durationMs\":-5,\"bezier\":[-2,5,3,-4],\"handoffDelayFrames\":99,\"stretchMode\":\"fast\",\"skipProcesses\":[\"WezTerm-Gui\"]}");
                AssertEqual(40, clamped.DurationMs, "DurationMs clamped min");
                AssertNear(0.0, clamped.BezierX1, 1e-6, "X1 clamped");
                AssertNear(2.0, clamped.BezierY1, 1e-6, "Y1 clamped");
                AssertNear(1.0, clamped.BezierX2, 1e-6, "X2 clamped");
                AssertNear(-1.0, clamped.BezierY2, 1e-6, "Y2 clamped");
                AssertEqual(10, clamped.HandoffDelayFrames, "HandoffDelayFrames clamped");
                AssertEqual(StretchMode.Fast, clamped.StretchMode, "StretchMode fast");
                AssertTrue(clamped.SkipProcesses.Contains("wezterm-gui"), "SkipProcesses case-insensitive");

                AnimationConfig malformed = AnimationConfig.LoadFromJson("{not valid json!!!");
                AssertEqual(180, malformed.DurationMs, "Malformed JSON falls back to defaults");
            });

            Run("CliOptions_ParsesModesAndDirections", delegate
            {
                CliOptions dir = CliOptions.ParseArgs(new string[] { "right", "--uri", "ws://127.0.0.1:7000" }, "c.json");
                AssertEqual(false, dir.DaemonMode, "dir disables daemon");
                AssertTrue(dir.Direction.HasValue, "direction has value");
                AssertEqual(MoveDirection.Right, dir.Direction.Value, "direction right");
                AssertEqual("ws://127.0.0.1:7000", dir.IpcUriOverride, "uri override");

                CliOptions demo = CliOptions.ParseArgs(new string[] { "--demo", "--config", "custom.json" }, "c.json");
                AssertEqual(true, demo.DemoMode, "demo");
                AssertEqual("custom.json", demo.ConfigPath, "config path");

                CliOptions stop = CliOptions.ParseArgs(new string[] { "--stop" }, "c.json");
                AssertEqual(true, stop.StopMode, "stop");

                CliOptions restore = CliOptions.ParseArgs(new string[] { "--restore" }, "c.json");
                AssertEqual(true, restore.RestoreMode, "restore");
            });

            Run("CubicBezier_EndpointsAndLinear", delegate
            {
                AssertNear(0.0, AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 0.0), 1e-6, "t=0");
                AssertNear(1.0, AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 1.0), 1e-6, "t=1");
                AssertNear(0.5, AnimationMath.EvaluateCubicBezier(0.0, 0.0, 1.0, 1.0, 0.5), 1e-4, "linear mid");
            });

            Run("CubicBezier_HyprlandOvershoot_ExceedsOneAndSettles", delegate
            {
                double early = AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 0.25);
                double peak = AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 0.65);
                double end = AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 1.0);
                AssertTrue(early > 0.70, "fast initial acceleration");
                AssertTrue(peak > 1.005, "subtle overshoot above 1.0");
                AssertNear(1.0, end, 1e-6, "settles at 1.0");
            });

            Run("LerpRect_NegativeMultiMonitorAndOvershoot", delegate
            {
                IntRect a = new IntRect(-1920, 50, 960, 1030);
                IntRect b = new IntRect(10, 50, 940, 1140);
                AssertEqual(a, AnimationMath.LerpRect(a, b, 0.0), "t=0 exact");
                AssertEqual(b, AnimationMath.LerpRect(a, b, 1.0), "t=1 exact");
                IntRect mid = AnimationMath.LerpRect(a, b, 0.5);
                AssertEqual(-955, mid.X, "mid X across negative/positive monitors");
                AssertEqual(950, mid.Width, "mid Width");
                AssertEqual(1085, mid.Height, "mid Height");
                IntRect clampedSize = AnimationMath.LerpRect(new IntRect(0, 0, 100, 100), new IntRect(0, 0, 10, 10), 2.0);
                AssertTrue(clampedSize.Width >= 1 && clampedSize.Height >= 1, "min size 1px under overshoot");
            });

            Run("IntRect_IntersectsAndManhattanDelta", delegate
            {
                IntRect a = new IntRect(-1000, 100, 500, 500);
                IntRect b = new IntRect(-600, 200, 300, 300);
                IntRect c = new IntRect(-500, 100, 300, 300);
                AssertTrue(a.IntersectsWith(b), "overlapping negative rects");
                AssertTrue(!a.IntersectsWith(c), "touching edge is not overlap");
                AssertEqual(400 + 100 + 200 + 200, AnimationMath.ManhattanDelta(a, b), "manhattan");
            });

            Run("GlazeMonitorsParser_ParsesDualMonitorNestedSplitsAndHandles", delegate
            {
                string json =
                    "{\"messageType\":\"client_response\",\"data\":{\"monitors\":[" +
                    "{\"id\":\"m1\",\"hasFocus\":true,\"x\":0,\"y\":0,\"width\":1920,\"height\":1200,\"children\":[" +
                    "{\"type\":\"workspace\",\"id\":\"ws1\",\"name\":\"1\",\"hasFocus\":true,\"isDisplayed\":true,\"children\":[" +
                    "{\"type\":\"split\",\"id\":\"sp1\",\"children\":[" +
                    "{\"type\":\"window\",\"id\":\"w1\",\"handle\":459666,\"processName\":\"wezterm-gui\",\"hasFocus\":true,\"displayState\":\"shown\",\"state\":{\"type\":\"tiling\"},\"x\":10,\"y\":50,\"width\":945,\"height\":1140}," +
                    "{\"type\":\"window\",\"id\":\"w2\",\"handle\":512000,\"processName\":\"Code\",\"hasFocus\":false,\"displayState\":\"shown\",\"state\":{\"type\":\"tiling\"},\"x\":965,\"y\":50,\"width\":945,\"height\":1140}" +
                    "]}," +
                    "{\"type\":\"window\",\"id\":\"w3\",\"handle\":600100,\"processName\":\"Taskmgr\",\"hasFocus\":false,\"displayState\":\"shown\",\"state\":{\"type\":\"floating\"},\"x\":400,\"y\":300,\"width\":800,\"height\":600}," +
                    "{\"type\":\"window\",\"id\":\"w4\",\"handle\":700200,\"processName\":\"stremio\",\"hasFocus\":false,\"displayState\":\"shown\",\"state\":{\"type\":\"minimized\"},\"x\":0,\"y\":0,\"width\":180,\"height\":34}" +
                    "]}]}," +
                    "{\"id\":\"m2\",\"hasFocus\":false,\"x\":1920,\"y\":0,\"width\":1920,\"height\":1080,\"children\":[" +
                    "{\"type\":\"workspace\",\"id\":\"ws6\",\"name\":\"6\",\"hasFocus\":false,\"isDisplayed\":true,\"children\":[" +
                    "{\"type\":\"window\",\"id\":\"w5\",\"handle\":800300,\"processName\":\"zen\",\"hasFocus\":false,\"displayState\":\"shown\",\"state\":{\"type\":\"tiling\"},\"x\":1930,\"y\":50,\"width\":1900,\"height\":1020}" +
                    "]}]}" +
                    "]}}";

                GlazeTree tree = GlazeMonitorsParser.Parse(json);
                AssertEqual(2, tree.Monitors.Count, "monitor count");
                MonitorNode fm = tree.FindFocusedMonitor();
                AssertTrue(fm != null && fm.Id == "m1", "focused monitor m1");
                WorkspaceNode ws = fm.FindDisplayedWorkspace();
                AssertTrue(ws != null && ws.Name == "1", "displayed workspace 1");
                AssertEqual(4, ws.Windows.Count, "ws1 window count");

                WindowNode w1 = tree.FindWindowByHandle(new IntPtr(459666));
                AssertTrue(w1 != null, "found w1 by handle");
                AssertEqual("wezterm-gui", w1.ProcessName, "w1 process");
                AssertTrue(w1.IsTiling && w1.IsShown && w1.HasFocus, "w1 flags");
                AssertEqual(new IntRect(10, 50, 945, 1140), w1.Bounds, "w1 bounds");

                WindowNode w3 = tree.FindWindowById("w3");
                AssertTrue(w3 != null && w3.IsFloating, "w3 floating");
                WindowNode w4 = tree.FindWindowById("w4");
                AssertTrue(w4 != null && w4.IsMinimized, "w4 minimized");

                GlazeTree empty = GlazeMonitorsParser.Parse("{bad json");
                AssertEqual(0, empty.Monitors.Count, "malformed returns empty tree");
            });

            Run("Planner_BypassesWhenFloatingWindowOverlapsTiled", delegate
            {
                AnimationConfig cfg = AnimationConfig.CreateDefault();
                WindowNode w1 = new WindowNode("w1", new IntPtr(101), "wezterm", "tiling", "shown", true, new IntRect(10, 50, 940, 1140));
                WindowNode w2 = new WindowNode("w2", new IntPtr(102), "code", "tiling", "shown", false, new IntRect(960, 50, 940, 1140));
                WindowNode flt = new WindowNode("f1", new IntPtr(103), "calc", "floating", "shown", false, new IntRect(400, 300, 400, 400));

                MonitorNode m1 = new MonitorNode("m1", true, new IntRect(0, 0, 1920, 1200), new List<WorkspaceNode> {
                    new WorkspaceNode("ws1", "1", true, true, new List<WindowNode> { w1, w2, flt })
                });
                CaptureScope occluded = AnimationPlanner.SelectCaptureScope(new GlazeTree(new List<MonitorNode> { m1 }), MoveDirection.Right, cfg);
                AssertEqual(true, occluded.ShouldBypass, "floating overlap causes bypass");

                // Floating window on OTHER non-edge monitor must NOT bypass same-monitor move
                MonitorNode m1Clean = new MonitorNode("m1", true, new IntRect(0, 0, 1920, 1200), new List<WorkspaceNode> {
                    new WorkspaceNode("ws1", "1", true, true, new List<WindowNode> { w1, w2 })
                });
                WindowNode m2Win = new WindowNode("w3", new IntPtr(201), "zen", "tiling", "shown", false, new IntRect(1930, 50, 1900, 1020));
                WindowNode m2Flt = new WindowNode("f2", new IntPtr(202), "calc", "floating", "shown", false, new IntRect(2200, 200, 400, 400));
                MonitorNode m2 = new MonitorNode("m2", false, new IntRect(1920, 0, 1920, 1080), new List<WorkspaceNode> {
                    new WorkspaceNode("ws6", "6", false, true, new List<WindowNode> { m2Win, m2Flt })
                });
                CaptureScope clean = AnimationPlanner.SelectCaptureScope(new GlazeTree(new List<MonitorNode> { m1Clean, m2 }), MoveDirection.Right, cfg);
                AssertEqual(false, clean.ShouldBypass, "non-edge move ignores other monitor floating");
                AssertEqual(2, clean.Candidates.Count, "only m1 windows included");
            });

            Run("Planner_CrossMonitorEdge_IncludesAdjacentMonitor_IncludingNegativeCoords", delegate
            {
                AnimationConfig cfg = AnimationConfig.CreateDefault();
                WindowNode leftWin = new WindowNode("w1", new IntPtr(101), "wezterm", "tiling", "shown", true, new IntRect(-1910, 50, 1900, 1020));
                WindowNode rightWin = new WindowNode("w2", new IntPtr(201), "code", "tiling", "shown", false, new IntRect(10, 50, 1900, 1140));
                MonitorNode mLeft = new MonitorNode("mLeft", true, new IntRect(-1920, 0, 1920, 1080), new List<WorkspaceNode> {
                    new WorkspaceNode("ws1", "1", true, true, new List<WindowNode> { leftWin })
                });
                MonitorNode mRight = new MonitorNode("mRight", false, new IntRect(0, 0, 1920, 1200), new List<WorkspaceNode> {
                    new WorkspaceNode("ws2", "2", false, true, new List<WindowNode> { rightWin })
                });
                CaptureScope edgeScope = AnimationPlanner.SelectCaptureScope(new GlazeTree(new List<MonitorNode> { mLeft, mRight }), MoveDirection.Right, cfg);
                AssertEqual(false, edgeScope.ShouldBypass, "edge move not bypassed");
                AssertEqual(2, edgeScope.Candidates.Count, "both monitors included on edge move");
            });

            Run("Planner_DiffPlan_FiltersThresholdAndOrdersFocusedLast", delegate
            {
                AnimationConfig cfg = AnimationConfig.CreateDefault();
                WindowNode w1Pre = new WindowNode("w1", new IntPtr(101), "wezterm", "tiling", "shown", true, new IntRect(10, 50, 600, 1140));
                WindowNode w2Pre = new WindowNode("w2", new IntPtr(102), "code", "tiling", "shown", false, new IntRect(620, 50, 600, 1140));
                WindowNode w3Pre = new WindowNode("w3", new IntPtr(103), "zen", "tiling", "shown", false, new IntRect(1230, 50, 680, 1140));

                WindowNode w1Post = new WindowNode("w1", new IntPtr(101), "wezterm", "tiling", "shown", true, new IntRect(620, 50, 600, 1140));
                WindowNode w2Post = new WindowNode("w2", new IntPtr(102), "code", "tiling", "shown", false, new IntRect(10, 50, 600, 1140));
                WindowNode w3Post = new WindowNode("w3", new IntPtr(103), "zen", "tiling", "shown", false, new IntRect(1232, 50, 678, 1140)); // delta = 4 <= 10

                GlazeTree postTree = new GlazeTree(new List<MonitorNode> {
                    new MonitorNode("m1", true, new IntRect(0, 0, 1920, 1200), new List<WorkspaceNode> {
                        new WorkspaceNode("ws1", "1", true, true, new List<WindowNode> { w1Post, w2Post, w3Post })
                    })
                });

                List<WindowNode> candidates = new List<WindowNode> { w1Pre, w2Pre, w3Pre };
                Dictionary<IntPtr, IntRect> preRects = new Dictionary<IntPtr, IntRect> {
                    { w1Pre.Handle, w1Pre.Bounds },
                    { w2Pre.Handle, w2Pre.Bounds },
                    { w3Pre.Handle, w3Pre.Bounds }
                };

                DiffPlan plan = AnimationPlanner.BuildDiffPlan(candidates, preRects, new Dictionary<IntPtr, ActiveWindowAnimation>(), postTree, 1000, cfg);
                AssertEqual(2, plan.Animations.Count, "2 moved windows");
                AssertEqual(1, plan.UnchangedHandles.Count, "1 unchanged window");
                AssertEqual(w3Pre.Handle, plan.UnchangedHandles[0], "w3 unchanged");
                AssertEqual(w2Pre.Handle, plan.Animations[0].Handle, "non-focused first");
                AssertEqual(w1Pre.Handle, plan.Animations[1].Handle, "focused last (topmost)");
            });

            Run("Planner_MidFlightRetarget_BackAndForthAnimatesFromCurrentRect", delegate
            {
                AnimationConfig cfg = AnimationConfig.CreateDefault();
                cfg.DurationMs = 200;
                cfg.BezierX1 = 0.0; cfg.BezierY1 = 0.0; cfg.BezierX2 = 1.0; cfg.BezierY2 = 1.0; // linear for deterministic mid-rect

                ActiveWindowAnimation midFlight = new ActiveWindowAnimation(
                    "w1", new IntPtr(101),
                    new IntRect(0, 50, 960, 1140),
                    new IntRect(960, 50, 960, 1140),
                    1000, true);

                // User reverses back to x=0 at t=1100 (progress=0.5 -> current X=480)
                WindowNode w1Post = new WindowNode("w1", new IntPtr(101), "wezterm", "tiling", "shown", true, new IntRect(0, 50, 960, 1140));
                GlazeTree postTree = new GlazeTree(new List<MonitorNode> {
                    new MonitorNode("m1", true, new IntRect(0, 0, 1920, 1200), new List<WorkspaceNode> {
                        new WorkspaceNode("ws1", "1", true, true, new List<WindowNode> { w1Post })
                    })
                });

                Dictionary<IntPtr, ActiveWindowAnimation> active = new Dictionary<IntPtr, ActiveWindowAnimation> {
                    { new IntPtr(101), midFlight }
                };
                DiffPlan plan = AnimationPlanner.BuildDiffPlan(
                    new List<WindowNode>(),
                    new Dictionary<IntPtr, IntRect>(),
                    active,
                    postTree,
                    1100,
                    cfg);

                AssertEqual(1, plan.Animations.Count, "mid-flight reverse still animates");
                AssertEqual(480, plan.Animations[0].StartRect.X, "starts from mid-flight X");
                AssertEqual(0, plan.Animations[0].TargetRect.X, "targets reversed X=0");
            });

            Run("Planner_SkipProcesses_ExcludesConfiguredApp", delegate
            {
                AnimationConfig cfg = AnimationConfig.CreateDefault();
                cfg.SkipProcesses.Add("wezterm-gui");
                WindowNode w1 = new WindowNode("w1", new IntPtr(101), "wezterm-gui", "tiling", "shown", true, new IntRect(10, 50, 940, 1140));
                WindowNode w2 = new WindowNode("w2", new IntPtr(102), "code", "tiling", "shown", false, new IntRect(960, 50, 940, 1140));
                MonitorNode m1 = new MonitorNode("m1", true, new IntRect(0, 0, 1920, 1200), new List<WorkspaceNode> {
                    new WorkspaceNode("ws1", "1", true, true, new List<WindowNode> { w1, w2 })
                });
                CaptureScope scope = AnimationPlanner.SelectCaptureScope(new GlazeTree(new List<MonitorNode> { m1 }), MoveDirection.Right, cfg);
                AssertEqual(1, scope.Candidates.Count, "skipped process excluded");
                AssertEqual(new IntPtr(102), scope.Candidates[0].Handle, "only code included");
            });

            Run("WindowHider_NormalWindow_AddsLayeredSetsAlphaZeroAndStripsOnRestore", delegate
            {
                FakeStyleBackend backend = new FakeStyleBackend();
                IntPtr h = new IntPtr(1001);
                backend.Register(h, 0x00000100L, false, 0, 255, 0);
                string journal = Path.Combine(Path.GetTempPath(), "test-wa-journal-1.txt");
                try
                {
                    using (WindowHider hider = new WindowHider(backend, journal))
                    {
                        AssertTrue(hider.TryHide(h), "TryHide succeeds");
                        AssertEqual(1, hider.HiddenCount, "HiddenCount 1");
                        AssertTrue((backend.GetExStyle(h) & 0x00080000L) != 0, "WS_EX_LAYERED added");
                        AssertEqual((byte)0, backend.Alphas[h], "alpha set to 0");
                        AssertTrue(File.Exists(journal), "journal written");

                        hider.RestoreAll();
                        AssertEqual(0, hider.HiddenCount, "HiddenCount 0");
                        AssertEqual(0x00000100L, backend.GetExStyle(h), "WS_EX_LAYERED stripped back to orig");
                        AssertEqual((byte)255, backend.Alphas[h], "alpha restored to 255 before strip");
                        AssertTrue(!File.Exists(journal), "journal deleted");
                    }
                }
                finally { if (File.Exists(journal)) File.Delete(journal); }
            });

            Run("WindowHider_ExistingLwaWindow_PreservesLayeredAndOriginalAlpha", delegate
            {
                FakeStyleBackend backend = new FakeStyleBackend();
                IntPtr h = new IntPtr(1002);
                backend.Register(h, 0x00080100L, true, 0, 200, 0x02);
                string journal = Path.Combine(Path.GetTempPath(), "test-wa-journal-2.txt");
                try
                {
                    using (WindowHider hider = new WindowHider(backend, journal))
                    {
                        AssertTrue(hider.TryHide(h), "TryHide succeeds");
                        AssertEqual((byte)0, backend.Alphas[h], "alpha hidden to 0");
                        hider.Restore(h);
                        AssertEqual(0x00080100L, backend.GetExStyle(h), "WS_EX_LAYERED preserved");
                        AssertEqual((byte)200, backend.Alphas[h], "original alpha 200 restored");
                    }
                }
                finally { if (File.Exists(journal)) File.Delete(journal); }
            });

            Run("WindowHider_UpdateLayeredWindow_IsSkippedWithoutMutation", delegate
            {
                FakeStyleBackend backend = new FakeStyleBackend();
                IntPtr h = new IntPtr(1003);
                // WS_EX_LAYERED set, but TryGetLayeredAttributes returns false (UpdateLayeredWindow)
                backend.Register(h, 0x00080000L, false, 0, 255, 0);
                string journal = Path.Combine(Path.GetTempPath(), "test-wa-journal-3.txt");
                try
                {
                    using (WindowHider hider = new WindowHider(backend, journal))
                    {
                        AssertTrue(!hider.TryHide(h), "UpdateLayeredWindow skipped");
                        AssertEqual(0, hider.HiddenCount, "not tracked");
                        AssertEqual(0, backend.SetExStyleCalls, "no SetExStyle call");
                        AssertEqual(0, backend.SetLwaCalls, "no SetLwa call");
                    }
                }
                finally { if (File.Exists(journal)) File.Delete(journal); }
            });

            Run("WindowHider_UipiFailure_RollsBackAndDoesNotTrack", delegate
            {
                FakeStyleBackend backend = new FakeStyleBackend();
                IntPtr h = new IntPtr(1004);
                backend.Register(h, 0x00000100L, false, 0, 255, 0);
                backend.FailSetLwaHandles.Add(h);
                string journal = Path.Combine(Path.GetTempPath(), "test-wa-journal-4.txt");
                try
                {
                    using (WindowHider hider = new WindowHider(backend, journal))
                    {
                        AssertTrue(!hider.TryHide(h), "UIPI failure returns false");
                        AssertEqual(0, hider.HiddenCount, "not tracked");
                        AssertEqual(0x00000100L, backend.GetExStyle(h), "ExStyle rolled back");
                    }
                }
                finally { if (File.Exists(journal)) File.Delete(journal); }
            });

            Run("WindowHider_JournalRecovery_RestoresValidAndSkipsCorruptLines", delegate
            {
                FakeStyleBackend backend = new FakeStyleBackend();
                IntPtr hAlive = new IntPtr(2001);
                backend.Register(hAlive, 0x00080100L, true, 0, 0, 0x02);
                string journal = Path.Combine(Path.GetTempPath(), "test-wa-journal-5.txt");
                File.WriteAllText(journal,
                    "2001|0|256|0|0|255|0\r\n" +
                    "CORRUPT_TRUNCATED_LINE\r\n" +
                    "999999|0|256|0|0|255|0\r\n");
                try
                {
                    using (WindowHider hider = new WindowHider(backend, journal))
                    {
                        int restored = hider.RecoverFromJournal();
                        AssertEqual(1, restored, "restored 1 live window");
                        AssertEqual(256L, backend.GetExStyle(hAlive), "ExStyle restored from journal");
                        AssertEqual((byte)255, backend.Alphas[hAlive], "alpha restored from journal");
                        AssertTrue(!File.Exists(journal), "journal deleted after recovery");
                    }
                }
                finally { if (File.Exists(journal)) File.Delete(journal); }
            });

            Run("WindowHider_JournalRejectsCorruptUpdateLayeredLine", delegate
            {
                HiddenWindowSnapshot parsed;
                AssertTrue(!HiddenWindowSnapshot.TryParseLine("3001|1|524288|0|0|255|0", out parsed), "hadLayered=1,hadLwa=0 rejected");

                FakeStyleBackend backend = new FakeStyleBackend();
                IntPtr ulwHwnd = new IntPtr(3001);
                backend.Register(ulwHwnd, 0x00080000L, false, 0, 255, 0);
                string journal = Path.Combine(Path.GetTempPath(), "test-wa-journal-6.txt");
                File.WriteAllText(journal, "3001|1|524288|0|0|255|0\r\n");
                try
                {
                    using (WindowHider hider = new WindowHider(backend, journal))
                    {
                        int restored = hider.RecoverFromJournal();
                        AssertEqual(0, restored, "corrupt ULW line not restored");
                        AssertEqual(0, backend.SetLwaCalls, "ULW window never mutated");
                    }
                }
                finally { if (File.Exists(journal)) File.Delete(journal); }
            });

            Run("WindowHider_JournalAtomicWrite_LeavesNoTempFile", delegate
            {
                FakeStyleBackend backend = new FakeStyleBackend();
                IntPtr h1 = new IntPtr(4001);
                IntPtr h2 = new IntPtr(4002);
                backend.Register(h1, 0x00000100L, false, 0, 255, 0);
                backend.Register(h2, 0x00000100L, false, 0, 255, 0);
                string journal = Path.Combine(Path.GetTempPath(), "test-wa-journal-7.txt");
                string tmp = journal + ".tmp";
                try
                {
                    using (WindowHider hider = new WindowHider(backend, journal))
                    {
                        AssertTrue(hider.TryHide(h1), "hide h1");
                        AssertTrue(hider.TryHide(h2), "hide h2");
                        AssertTrue(File.Exists(journal), "journal exists");
                        AssertTrue(!File.Exists(tmp), "atomic tmp cleaned up");
                        string[] lines = File.ReadAllLines(journal);
                        AssertEqual(2, lines.Length, "both handles persisted");
                    }
                }
                finally
                {
                    if (File.Exists(journal)) File.Delete(journal);
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
            });

            Run("Planner_MidFlightRetarget_SeparatesEvalTimeFromStartTime", delegate
            {
                AnimationConfig cfg = AnimationConfig.CreateDefault();
                cfg.DurationMs = 200;
                cfg.BezierX1 = 0.0; cfg.BezierY1 = 0.0; cfg.BezierX2 = 1.0; cfg.BezierY2 = 1.0;

                ActiveWindowAnimation midFlight = new ActiveWindowAnimation(
                    "w1", new IntPtr(101),
                    new IntRect(0, 50, 960, 1140),
                    new IntRect(960, 50, 960, 1140),
                    1000, true);

                WindowNode w1Post = new WindowNode("w1", new IntPtr(101), "wezterm", "tiling", "shown", true, new IntRect(0, 50, 960, 1140));
                GlazeTree postTree = new GlazeTree(new List<MonitorNode> {
                    new MonitorNode("m1", true, new IntRect(0, 0, 1920, 1200), new List<WorkspaceNode> {
                        new WorkspaceNode("ws1", "1", true, true, new List<WindowNode> { w1Post })
                    })
                });

                Dictionary<IntPtr, ActiveWindowAnimation> active = new Dictionary<IntPtr, ActiveWindowAnimation> {
                    { new IntPtr(101), midFlight }
                };

                // Pre-IPC eval at 1050ms (X=240), post-IPC start at 1065ms (new curve starts cleanly at 1065ms)
                DiffPlan plan = AnimationPlanner.BuildDiffPlan(
                    new List<WindowNode>(),
                    new Dictionary<IntPtr, IntRect>(),
                    active,
                    postTree,
                    1050,
                    1065,
                    cfg);

                AssertEqual(1, plan.Animations.Count, "retargeted animation count");
                AssertEqual(240, plan.Animations[0].StartRect.X, "starts at pre-IPC displayed X=240");
                AssertEqual(1065L, plan.Animations[0].StartTimeMs, "starts new clock at post-IPC 1065ms");
            });

            Run("IpcClient_RetryPolicy_NeverRetriesSentMutatingCommand", delegate
            {
                AssertTrue(GlazeIpcClient.ShouldRetry(true, true), "read query may retry after send");
                AssertTrue(GlazeIpcClient.ShouldRetry(false, false), "mutating command may retry if not sent yet");
                AssertTrue(!GlazeIpcClient.ShouldRetry(false, true), "mutating command MUST NOT retry after send");
            });

            Run("Config_ParsesResizeModeCornerRadiusAndProcessOpacity", delegate
            {
                AnimationConfig def = AnimationConfig.CreateDefault();
                AssertEqual(ResizeMode.Crop, def.ResizeMode, "default resizeMode is Crop");
                AssertEqual(8, def.CornerRadiusPx, "default cornerRadiusPx is 8");
                AssertNear(0.7, def.GetProcessOpacity("wezterm-gui"), 1e-6, "default wezterm opacity 0.7");
                AssertNear(1.0, def.GetProcessOpacity("Code"), 1e-6, "default opaque app 1.0");

                AnimationConfig custom = AnimationConfig.LoadFromJson(
                    "{\"resizeMode\":\"stretch\",\"cornerRadiusPx\":12,\"processOpacity\":{\"WindowsTerminal\":0.85,\"wezterm-gui\":0.65}}");
                AssertEqual(ResizeMode.Stretch, custom.ResizeMode, "stretch override");
                AssertEqual(12, custom.CornerRadiusPx, "cornerRadius override");
                AssertNear(0.85, custom.GetProcessOpacity("windowsterminal"), 1e-6, "case-insensitive processOpacity");
                AssertNear(0.65, custom.GetProcessOpacity("wezterm-gui"), 1e-6, "wezterm override");
            });

            Run("PixelSurface_ReconstructsPremultipliedAlphaAndRoundedCorners", delegate
            {
                int w = 40;
                int h = 40;
                int bgRgb = unchecked((int)0xFF060E13);
                int textRgb = unchecked((int)0xFFE8F6F7);
                int[] pixels = new int[w * h];
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = bgRgb;
                pixels[20 * w + 20] = textRgb;

                uint sampledBg = PixelSurfaceOps.SampleBackgroundPremul(pixels, w, h, 0.7);
                PixelSurfaceOps.ApplyPremultipliedOpacity(pixels, w, h, sampledBg, 0.7);
                PixelSurfaceOps.ApplyRoundedCornerMask(pixels, w, h, 8);

                // Background interior pixel gets ~70% alpha (179) and keeps premultiplied RGB
                int interior = pixels[15 * w + 15];
                int interiorA = (interior >> 24) & 0xFF;
                AssertTrue(interiorA >= 177 && interiorA <= 181, "bg alpha ~179, got " + interiorA);

                // Bright text pixel stays fully opaque (255)
                int textPx = pixels[20 * w + 20];
                AssertEqual(255, (textPx >> 24) & 0xFF, "text pixel stays opaque");

                // Premultiplied invariant: R,G,B <= A for every pixel
                for (int i = 0; i < pixels.Length; i++)
                {
                    int p = pixels[i];
                    int a = (p >> 24) & 0xFF;
                    int r = (p >> 16) & 0xFF;
                    int g = (p >> 8) & 0xFF;
                    int b = p & 0xFF;
                    AssertTrue(r <= a && g <= a && b <= a, "premultiplied invariant at " + i);
                }

                // Extreme outer corners are fully transparent (zero wallpaper bleed)
                AssertEqual(0, (pixels[0] >> 24) & 0xFF, "top-left corner alpha 0");
                AssertEqual(0, (pixels[w - 1] >> 24) & 0xFF, "top-right corner alpha 0");
                AssertEqual(0, (pixels[(h - 1) * w] >> 24) & 0xFF, "bottom-left corner alpha 0");
                AssertEqual(0, (pixels[h * w - 1] >> 24) & 0xFF, "bottom-right corner alpha 0");
            });

            Run("PixelSurface_CropAndPad_Preserves1To1PixelsWithoutStretching", delegate
            {
                int srcW = 20;
                int srcH = 20;
                int[] src = new int[srcW * srcH];
                int bg = unchecked((int)0xB3060E13);
                int marker = unchecked((int)0xFFE8F6F7);
                for (int i = 0; i < src.Length; i++) src[i] = bg;
                src[5 * srcW + 7] = marker;

                // Shrink: 20x20 -> 12x12 keeps marker at exact (7, 5) with 1:1 scale
                int[] shrunk = new int[12 * 12];
                PixelSurfaceOps.BlitCropOrPad(src, srcW, srcH, shrunk, 12, 12, (uint)bg);
                AssertEqual(marker, shrunk[5 * 12 + 7], "shrink preserves 1:1 pixel coordinates");

                // Grow: 20x20 -> 30x25 keeps marker at exact (7, 5) and pads new area with bg
                int[] grown = new int[30 * 25];
                PixelSurfaceOps.BlitCropOrPad(src, srcW, srcH, grown, 30, 25, (uint)bg);
                AssertEqual(marker, grown[5 * 30 + 7], "grow preserves 1:1 pixel coordinates");
                AssertEqual(bg, grown[24 * 30 + 29], "expanded area filled with sampled premul bg");
            });

            Run("Config_ParsesBorderConfigAndDefaults", delegate
            {
                AnimationConfig def = AnimationConfig.CreateDefault();
                AssertEqual(true, def.BorderEnabled, "BorderEnabled default true");
                AssertEqual(3, def.BorderWidthPx, "BorderWidthPx default 3");
                AssertEqual(0xFF0E5A6Cu, def.ActiveBorderStartArgb, "active start #0e5a6c");
                AssertEqual(0xFF1132AAu, def.ActiveBorderEndArgb, "active end #1132aa");
                AssertEqual(0x881B313Cu, def.InactiveBorderArgb, "inactive #1b313c88");

                AnimationConfig custom = AnimationConfig.LoadFromJson(
                    "{\"border\":{\"enabled\":false,\"widthPx\":2,\"activeColors\":[\"#ff0000\",\"#0000ff\"],\"inactiveColor\":\"#22334466\"}}");
                AssertEqual(false, custom.BorderEnabled, "BorderEnabled override");
                AssertEqual(2, custom.BorderWidthPx, "BorderWidthPx override");
                AssertEqual(0xFFFF0000u, custom.ActiveBorderStartArgb, "custom start");
                AssertEqual(0xFF0000FFu, custom.ActiveBorderEndArgb, "custom end");
                AssertEqual(0x66223344u, custom.InactiveBorderArgb, "custom inactive");
            });

            Run("PixelSurface_GridBackgroundSampling_IgnoresBusyTuiEdges", delegate
            {
                int w = 64, h = 64;
                int bg = unchecked((int)0xFF060E13);
                int bar = unchecked((int)0xFF93A8F4);
                int[] px = new int[w * h];
                for (int i = 0; i < px.Length; i++) px[i] = bg;
                // Fill top and bottom 18 rows with bright TUI bars (defeats naive edge/corner sampling)
                for (int y = 0; y < 18; y++)
                    for (int x = 0; x < w; x++) px[y * w + x] = bar;
                for (int y = h - 18; y < h; y++)
                    for (int x = 0; x < w; x++) px[y * w + x] = bar;

                uint sampled = PixelSurfaceOps.SampleBackgroundPremul(px, w, h, 0.7);
                int sr = (int)((sampled >> 16) & 0xFF);
                int sg = (int)((sampled >> 8) & 0xFF);
                int sb = (int)(sampled & 0xFF);
                AssertTrue(Math.Abs(sr - 6) <= 4 && Math.Abs(sg - 14) <= 4 && Math.Abs(sb - 19) <= 4,
                    "grid mode still finds true #060E13 bg, got " + sampled.ToString("X8"));
            });

            Run("PixelSurface_DrawRoundedBorder_DrawsGradientAndKeepsPremulInvariant", delegate
            {
                int w = 48, h = 48;
                int bg = unchecked((int)0xB3060E13);
                int[] px = new int[w * h];
                for (int i = 0; i < px.Length; i++) px[i] = bg;

                PixelSurfaceOps.DrawRoundedBorder(px, w, h, 8, 3, 0xFF0E5A6Cu, 0xFF1132AAu);
                PixelSurfaceOps.ApplyRoundedCornerMask(px, w, h, 8);

                // Center interior pixel stays untouched
                AssertEqual(bg, px[24 * w + 24], "center untouched");
                // Mid-top edge pixel (x=24, y=1) painted with opaque border gradient
                int topEdge = px[1 * w + 24];
                AssertEqual(255, (topEdge >> 24) & 0xFF, "top border edge opaque");
                AssertTrue(topEdge != bg, "top border edge changed from bg");
                // Outer corner (0,0) remains transparent
                AssertEqual(0, (px[0] >> 24) & 0xFF, "corner stays transparent");

                for (int i = 0; i < px.Length; i++)
                {
                    int p = px[i];
                    int a = (p >> 24) & 0xFF;
                    int r = (p >> 16) & 0xFF;
                    int g = (p >> 8) & 0xFF;
                    int b = p & 0xFF;
                    AssertTrue(r <= a && g <= a && b <= a, "premul invariant at " + i);
                }
            });

            Run("ScreenCapture_ResolveEffectiveOpacity_RespectsAcrylicBackdrop", delegate
            {
                // Clear WezTerm (backdrop=0 or 1): preserves configured 0.7 opacity
                AssertNear(0.7, ScreenCapture.ResolveEffectiveOpacity(0.7, 0), 1e-6, "backdrop 0 keeps 0.7");
                AssertNear(0.7, ScreenCapture.ResolveEffectiveOpacity(0.7, 1), 1e-6, "backdrop 1 keeps 0.7");
                // Acrylic / Mica WezTerm (Ctrl+Shift+Alt+E -> backdrop=3): already frosted by DWM -> 1.0
                AssertNear(1.0, ScreenCapture.ResolveEffectiveOpacity(0.7, 3), 1e-6, "acrylic backdrop uses 1.0");
                AssertNear(1.0, ScreenCapture.ResolveEffectiveOpacity(0.7, 2), 1e-6, "mica backdrop uses 1.0");
            });

            Run("PixelSurface_StridedCropBorderAndCorners_FastPathMatchesSpec", delegate
            {
                int srcW = 30, srcH = 30;
                int[] src = new int[srcW * srcH];
                int bg = unchecked((int)0xB3060E13);
                int marker = unchecked((int)0xFFE8F6F7);
                for (int i = 0; i < src.Length; i++) src[i] = bg;
                src[10 * srcW + 12] = marker;

                int dstW = 48, dstH = 44, stride = 64;
                int[] dst = new int[dstH * stride];

                PixelSurfaceOps.BlitCropOrPadStrided(src, srcW, srcH, dst, dstW, dstH, stride, (uint)bg);
                PixelSurfaceOps.DrawRoundedBorderStrided(dst, dstW, dstH, stride, 8, 3, 0xFF0E5A6Cu, 0xFF1132AAu);
                PixelSurfaceOps.ApplyRoundedCornerMaskStrided(dst, dstW, dstH, stride, 8);

                AssertEqual(marker, dst[10 * stride + 12], "1:1 pixel preserved with stride");
                AssertEqual(bg, dst[35 * stride + 40], "padded interior has bg");
                AssertEqual(255, (dst[1 * stride + 24] >> 24) & 0xFF, "top straight border opaque");
                AssertEqual(255, (dst[22 * stride + 1] >> 24) & 0xFF, "left straight border opaque");
                AssertEqual(255, (dst[22 * stride + (dstW - 2)] >> 24) & 0xFF, "right straight border opaque");
                AssertEqual(0, (dst[0] >> 24) & 0xFF, "top-left corner transparent");
                AssertEqual(0, (dst[(dstH - 1) * stride + (dstW - 1)] >> 24) & 0xFF, "bottom-right corner transparent");

                for (int y = 0; y < dstH; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < dstW; x++)
                    {
                        int p = dst[row + x];
                        int a = (p >> 24) & 0xFF;
                        int r = (p >> 16) & 0xFF;
                        int g = (p >> 8) & 0xFF;
                        int b = p & 0xFF;
                        AssertTrue(r <= a && g <= a && b <= a, "premul invariant at " + x + "," + y);
                    }
                }
            });

            Run("WindowHider_BatchMode_FlushesJournalOnceAtomically", delegate
            {
                FakeStyleBackend backend = new FakeStyleBackend();
                IntPtr h1 = new IntPtr(5001);
                IntPtr h2 = new IntPtr(5002);
                IntPtr h3 = new IntPtr(5003);
                backend.Register(h1, 0x00000100L, false, 0, 255, 0);
                backend.Register(h2, 0x00000100L, false, 0, 255, 0);
                backend.Register(h3, 0x00000100L, false, 0, 255, 0);
                string journal = Path.Combine(Path.GetTempPath(), "test-wa-batch-journal.txt");
                string tmp = journal + ".tmp";
                try
                {
                    using (WindowHider hider = new WindowHider(backend, journal))
                    {
                        hider.BeginBatch();
                        AssertTrue(hider.TryHide(h1), "hide h1");
                        AssertTrue(hider.TryHide(h2), "hide h2");
                        AssertTrue(hider.TryHide(h3), "hide h3");
                        AssertTrue(!File.Exists(journal), "journal deferred during batch");
                        hider.EndBatch();

                        AssertTrue(File.Exists(journal), "journal flushed on EndBatch");
                        AssertTrue(!File.Exists(tmp), "no tmp leftover");
                        AssertEqual(3, File.ReadAllLines(journal).Length, "all 3 handles in single flush");
                    }
                }
                finally
                {
                    if (File.Exists(journal)) File.Delete(journal);
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
            });

            Run("ActiveWindowAnimation_WithStartTime_RebasesClockCleanly", delegate
            {
                AnimationConfig cfg = AnimationConfig.CreateDefault();
                cfg.DurationMs = 180;
                ActiveWindowAnimation anim = new ActiveWindowAnimation(
                    "w1", new IntPtr(101),
                    new IntRect(12, 631, 622, 557),
                    new IntRect(646, 631, 622, 557),
                    100, true);
                ActiveWindowAnimation rebased = anim.WithStartTime(145);
                AssertEqual(145L, rebased.StartTimeMs, "rebased StartTimeMs");
                AssertNear(0.0, rebased.ComputeRawProgress(145, cfg), 1e-6, "0 progress at exact rebase");
                AssertTrue(rebased.ComputeRawProgress(161, cfg) < 0.12, "first 16ms frame stays near start");
            });

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "\nSummary: {0} passed, {1} failed.", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }

    internal sealed class FakeStyleBackend : IWindowStyleBackend
    {
        public Dictionary<IntPtr, long> ExStyles = new Dictionary<IntPtr, long>();
        public Dictionary<IntPtr, bool> HasLwa = new Dictionary<IntPtr, bool>();
        public Dictionary<IntPtr, uint> ColorKeys = new Dictionary<IntPtr, uint>();
        public Dictionary<IntPtr, byte> Alphas = new Dictionary<IntPtr, byte>();
        public Dictionary<IntPtr, uint> LwaFlags = new Dictionary<IntPtr, uint>();
        public HashSet<IntPtr> CloakedHandles = new HashSet<IntPtr>();
        public HashSet<IntPtr> FailSetLwaHandles = new HashSet<IntPtr>();
        public int SetExStyleCalls;
        public int SetLwaCalls;

        public void Register(IntPtr hwnd, long exStyle, bool hasLwa, uint colorKey, byte alpha, uint lwaFlags)
        {
            ExStyles[hwnd] = exStyle;
            HasLwa[hwnd] = hasLwa;
            ColorKeys[hwnd] = colorKey;
            Alphas[hwnd] = alpha;
            LwaFlags[hwnd] = lwaFlags;
        }

        public bool IsWindow(IntPtr hwnd) { return ExStyles.ContainsKey(hwnd); }
        public bool IsWindowCloaked(IntPtr hwnd) { return CloakedHandles.Contains(hwnd); }
        public long GetExStyle(IntPtr hwnd) { return ExStyles.ContainsKey(hwnd) ? ExStyles[hwnd] : 0; }

        public bool SetExStyle(IntPtr hwnd, long exStyle)
        {
            SetExStyleCalls++;
            if (!ExStyles.ContainsKey(hwnd)) return false;
            ExStyles[hwnd] = exStyle;
            return true;
        }

        public bool TryGetLayeredAttributes(IntPtr hwnd, out uint colorKey, out byte alpha, out uint flags)
        {
            colorKey = 0; alpha = 255; flags = 0;
            if (!HasLwa.ContainsKey(hwnd) || !HasLwa[hwnd]) return false;
            colorKey = ColorKeys[hwnd];
            alpha = Alphas[hwnd];
            flags = LwaFlags[hwnd];
            return true;
        }

        public bool TrySetLayeredAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags)
        {
            SetLwaCalls++;
            if (!ExStyles.ContainsKey(hwnd) || FailSetLwaHandles.Contains(hwnd)) return false;
            HasLwa[hwnd] = true;
            ColorKeys[hwnd] = colorKey;
            Alphas[hwnd] = alpha;
            LwaFlags[hwnd] = flags;
            return true;
        }
    }
}
