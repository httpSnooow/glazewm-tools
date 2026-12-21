using System;
using System.Collections.Generic;
using System.Globalization;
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

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "\nSummary: {0} passed, {1} failed.", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
