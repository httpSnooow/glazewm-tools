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

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "\nSummary: {0} passed, {1} failed.", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
