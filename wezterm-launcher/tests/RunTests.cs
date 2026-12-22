using System;
using System.Collections.Generic;
using GlazeWezTermLauncher;

namespace GlazeWezTermLauncher.Tests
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
                throw new Exception(string.Format("{0}: expected <{1}>, actual <{2}>", label, expected, actual));
        }

        private static void AssertNull(object actual, string label)
        {
            if (actual != null)
                throw new Exception(string.Format("{0}: expected <null>, actual <{1}>", label, actual));
        }

        private static void Test_SocketResolver_SkipsDeadPidsAndPicksNewestLiveSocket()
        {
            DateTime t0 = new DateTime(2026, 12, 16, 18, 0, 0, DateTimeKind.Utc);
            List<SocketCandidate> candidates = new List<SocketCandidate>
            {
                new SocketCandidate("gui-sock-12400", @"C:\sock\gui-sock-12400", t0.AddMinutes(10)),
                new SocketCandidate("gui-sock-3824", @"C:\sock\gui-sock-3824", t0.AddMinutes(30)),
                new SocketCandidate("gui-sock-15748", @"C:\sock\gui-sock-15748", t0.AddMinutes(50)), // stale/dead, even though newest
                new SocketCandidate("gui-sock-notanumber", @"C:\sock\gui-sock-notanumber", t0.AddMinutes(60)),
                new SocketCandidate("wezterm-gui.exe-log-123.txt", @"C:\sock\wezterm-gui.exe-log-123.txt", t0.AddMinutes(70)),
                new SocketCandidate("gui-sock-0", @"C:\sock\gui-sock-0", t0.AddMinutes(80)),
                new SocketCandidate("gui-sock--5", @"C:\sock\gui-sock--5", t0.AddMinutes(90))
            };

            HashSet<int> alive = new HashSet<int> { 12400, 3824 };
            string selected = SocketResolver.FindLiveSocket(candidates, pid => alive.Contains(pid));

            AssertEqual(@"C:\sock\gui-sock-3824", selected, "selected live socket");
        }

        private static void Test_SocketResolver_ReturnsNullWhenNoLiveSocketExists()
        {
            DateTime t0 = new DateTime(2026, 12, 16, 18, 0, 0, DateTimeKind.Utc);
            List<SocketCandidate> candidates = new List<SocketCandidate>
            {
                new SocketCandidate("gui-sock-9999", @"C:\sock\gui-sock-9999", t0)
            };

            string selected = SocketResolver.FindLiveSocket(candidates, pid => false);
            AssertNull(selected, "no live socket");

            AssertNull(SocketResolver.FindLiveSocket(null, pid => true), "null candidates");
            AssertNull(SocketResolver.FindLiveSocket(new SocketCandidate[0], pid => true), "empty candidates");
        }

        private static void Test_LaunchPlanBuilder_UsesWarmCliSpawnWhenLiveSocketAvailable()
        {
            LaunchPlan plan = LaunchPlanBuilder.Build(
                @"C:\Users\dev\.local\share\wezterm\gui-sock-3824",
                @"C:\Program Files\WezTerm\wezterm.exe",
                @"C:\Program Files\WezTerm\wezterm-gui.exe",
                @"C:\Users\dev");

            AssertEqual(LaunchMode.WarmCliSpawn, plan.Mode, "mode");
            AssertEqual(@"C:\Program Files\WezTerm\wezterm.exe", plan.ExecutablePath, "exe");
            AssertTrue(plan.Arguments.Contains("-n cli spawn --new-window"), "uses -n cli spawn --new-window");
            AssertTrue(plan.Arguments.Contains("--cwd \"C:\\Users\\dev\""), "includes cwd");
            AssertEqual(@"C:\Users\dev\.local\share\wezterm\gui-sock-3824", plan.UnixSocketPath, "socket");
            AssertTrue(plan.CreateNoWindow, "hides console window for CLI");
        }

        private static void Test_LaunchPlanBuilder_FallsBackToColdGuiOffscreenWhenNoLiveSocket()
        {
            LaunchPlan plan = LaunchPlanBuilder.Build(
                null,
                @"C:\Program Files\WezTerm\wezterm.exe",
                @"C:\Program Files\WezTerm\wezterm-gui.exe",
                @"C:\Users\dev");

            AssertEqual(LaunchMode.ColdGui, plan.Mode, "mode");
            AssertEqual(@"C:\Program Files\WezTerm\wezterm-gui.exe", plan.ExecutablePath, "exe");
            AssertTrue(plan.Arguments.Contains("start --position=-32000,-32000"), "cold gui spawns offscreen to prevent center flash");
            AssertTrue(plan.Arguments.Contains("--cwd \"C:\\Users\\dev\""), "cold gui preserves cwd");
            AssertNull(plan.UnixSocketPath, "no socket for cold gui");
            AssertEqual(@"C:\Users\dev", plan.WorkingDirectory, "working dir");
        }

        private static void Test_LaunchPlanBuilder_EscapesTrailingBackslashInCwd()
        {
            LaunchPlan plan = LaunchPlanBuilder.Build(
                @"C:\sock\gui-sock-1",
                @"C:\wez\wezterm.exe",
                @"C:\wez\wezterm-gui.exe",
                @"C:\");

            AssertEqual("-n cli spawn --new-window --cwd \"C:\\\\\"", plan.Arguments, "escaped root backslash");
        }

        private static void Test_FlashGuard_CapturesOnCreate_CloaksAndHidesRegionOnFirstVisible_RevealsOnTileMove()
        {
            FlashGuardStateMachine sm = new FlashGuardStateMachine(maxHideAfterShowMs: 260, maxHideWithoutShowMs: 1400);
            WindowRect center96 = new WindowRect(550, 328, 820, 544);
            WindowRect center125 = new WindowRect(550, 328, 980, 664);
            WindowRect tiled = new WindowRect(12, 631, 1064, 557);

            // Stage 1: CREATE (non-blocking) -> capture hwnd + initial center rect without blocking on WebGpu init
            AssertEqual(GuardAction.CaptureOnly, sm.OnWindowCreated(center96, nowMs: 211, alreadyHidden: false), "capture on create");
            AssertTrue(sm.IsCaptured, "captured after create");
            AssertTrue(!sm.IsHidden, "not yet hidden before first visible");

            // Stage 2: First visible event (LOCCHANGE vis=True or SHOW) at center -> Cloak immediately + apply empty region + uncloak
            AssertEqual(GuardAction.CloakThenHideRegion, sm.OnWindowMoved(center96, isVisible: true, nowMs: 459), "cloak+region on first visible");
            sm.MarkRegionHidden();
            AssertTrue(sm.IsHidden, "hidden via empty region");

            // Subsequent SHOW at center does NOT re-trigger
            AssertEqual(GuardAction.None, sm.OnWindowShown(center96, nowMs: 462), "no duplicate hide on show");

            // WezTerm DPI resize at same top-left (550,328) -> stay hidden
            AssertEqual(GuardAction.None, sm.OnWindowMoved(center125, isVisible: true, nowMs: 474), "stay hidden on DPI resize");

            // Stage 3: GlazeWM moves window into tile -> reveal after 1 frame paint
            AssertEqual(GuardAction.RevealAfterPaint, sm.OnWindowMoved(tiled, isVisible: true, nowMs: 505), "reveal when tiled");
            sm.MarkRevealed();
            AssertTrue(!sm.IsHidden, "not hidden after reveal");

            // Subsequent moves do nothing
            AssertEqual(GuardAction.None, sm.OnWindowMoved(new WindowRect(12, 62, 1896, 1126), isVisible: true, nowMs: 700), "no-op after reveal");
        }

        private static void Test_FlashGuard_SkipsWindowAlreadyHiddenBySiblingLauncher()
        {
            FlashGuardStateMachine sm = new FlashGuardStateMachine(260, 1400);
            WindowRect center = new WindowRect(550, 328, 820, 544);

            AssertEqual(GuardAction.SkipWindow, sm.OnWindowCreated(center, nowMs: 100, alreadyHidden: true), "skip already claimed");
            AssertTrue(!sm.IsCaptured, "not captured when skipped");
        }

        private static void Test_FlashGuard_DoesNotHideIfAlreadyTiledAtFirstShow()
        {
            FlashGuardStateMachine sm = new FlashGuardStateMachine(260, 1400);
            WindowRect center = new WindowRect(550, 328, 820, 544);
            WindowRect tiled = new WindowRect(12, 62, 1896, 1126);

            AssertEqual(GuardAction.CaptureOnly, sm.OnWindowCreated(center, nowMs: 100, alreadyHidden: false), "capture on create");
            AssertEqual(GuardAction.None, sm.OnWindowShown(tiled, nowMs: 150), "already tiled -> no hide needed");
            AssertTrue(sm.IsRevealed, "marked complete when already tiled");
        }

        private static void Test_FlashGuard_SafetyTimeoutRevealsWhenGlazeWmPaused()
        {
            FlashGuardStateMachine sm = new FlashGuardStateMachine(maxHideAfterShowMs: 260, maxHideWithoutShowMs: 1400);
            WindowRect center = new WindowRect(550, 328, 820, 544);

            sm.OnWindowCreated(center, nowMs: 200, alreadyHidden: false);
            AssertEqual(GuardAction.CloakThenHideRegion, sm.OnWindowShown(center, nowMs: 500), "hide on show");
            sm.MarkRegionHidden();

            AssertEqual(GuardAction.None, sm.OnTick(nowMs: 759), "still waiting before 260ms timeout");
            AssertEqual(GuardAction.RevealNow, sm.OnTick(nowMs: 760), "safety timeout forces reveal");
        }

        private static void Test_FlashGuard_IgnoresInvisibleMovesBeforeShow()
        {
            FlashGuardStateMachine sm = new FlashGuardStateMachine(260, 1400);
            WindowRect center = new WindowRect(550, 328, 820, 544);
            WindowRect movedOff = new WindowRect(100, 100, 820, 544);

            sm.OnWindowCreated(center, nowMs: 100, alreadyHidden: false);
            AssertEqual(GuardAction.None, sm.OnWindowMoved(movedOff, isVisible: false, nowMs: 120), "ignore invisible moves");
            AssertEqual(GuardAction.CloakThenHideRegion, sm.OnWindowShown(center, nowMs: 150), "hide when shown at center");
        }

        private static void Test_FlashGuard_DetectsOffscreenColdWindow()
        {
            AssertTrue(FlashGuardStateMachine.IsOffscreen(new WindowRect(-32000, -32000, 820, 544)), "offscreen sentinel");
            AssertTrue(!FlashGuardStateMachine.IsOffscreen(new WindowRect(12, 62, 1896, 1126)), "normal primary monitor");
            AssertTrue(!FlashGuardStateMachine.IsOffscreen(new WindowRect(-1920, 0, 1920, 1080)), "negative secondary monitor on left is onscreen");
        }

        private static void Test_SocketResolver_MatchesExpectedExecutableCaseAndSlashInsensitive()
        {
            AssertTrue(
                SocketResolver.MatchesExpectedExecutable(
                    @"C:\Users\forro\AppData\Local\Programs\WezTerm\wezterm-gui.exe",
                    @"c:/Users/forro/AppData/Local/Programs/WezTerm/wezterm-gui.exe"),
                "same binary path matches regardless of case and slash");

            AssertTrue(
                !SocketResolver.MatchesExpectedExecutable(
                    @"C:\Program Files\WezTerm\wezterm-gui.exe",
                    @"C:\Users\forro\AppData\Local\Programs\WezTerm\wezterm-gui.exe"),
                "different install binary does not match");

            AssertTrue(
                !SocketResolver.MatchesExpectedExecutable(null, @"C:\Users\forro\AppData\Local\Programs\WezTerm\wezterm-gui.exe"),
                "null actual path fails when expected is set");
        }

        private static void Test_SocketResolver_PrefersLocalAppDataInstallOverProgramFiles()
        {
            string localDir = @"C:\Users\forro\AppData\Local\Programs\WezTerm";
            string pfDir = @"C:\Program Files\WezTerm";

            string bothExist = SocketResolver.SelectWezTermInstallDir(
                localDir,
                pfDir,
                new string[] { @"C:\custom\wezterm" },
                dir => dir == localDir || dir == pfDir);
            AssertEqual(localDir, bothExist, "prefers LocalAppData nightly when both exist");

            string onlyPf = SocketResolver.SelectWezTermInstallDir(
                localDir,
                pfDir,
                new string[] { @"C:\custom\wezterm" },
                dir => dir == pfDir);
            AssertEqual(pfDir, onlyPf, "falls back to Program Files when LocalAppData missing");

            string onlyPath = SocketResolver.SelectWezTermInstallDir(
                localDir,
                pfDir,
                new string[] { @"C:\other", @"C:\custom\wezterm" },
                dir => dir == @"C:\custom\wezterm");
            AssertEqual(@"C:\custom\wezterm", onlyPath, "falls back to PATH dir");
        }

        public static int Main()
        {
            Run("Test_SocketResolver_SkipsDeadPidsAndPicksNewestLiveSocket", Test_SocketResolver_SkipsDeadPidsAndPicksNewestLiveSocket);
            Run("Test_SocketResolver_ReturnsNullWhenNoLiveSocketExists", Test_SocketResolver_ReturnsNullWhenNoLiveSocketExists);
            Run("Test_LaunchPlanBuilder_UsesWarmCliSpawnWhenLiveSocketAvailable", Test_LaunchPlanBuilder_UsesWarmCliSpawnWhenLiveSocketAvailable);
            Run("Test_LaunchPlanBuilder_FallsBackToColdGuiOffscreenWhenNoLiveSocket", Test_LaunchPlanBuilder_FallsBackToColdGuiOffscreenWhenNoLiveSocket);
            Run("Test_LaunchPlanBuilder_EscapesTrailingBackslashInCwd", Test_LaunchPlanBuilder_EscapesTrailingBackslashInCwd);
            Run("Test_FlashGuard_CapturesOnCreate_CloaksAndHidesRegionOnFirstVisible_RevealsOnTileMove", Test_FlashGuard_CapturesOnCreate_CloaksAndHidesRegionOnFirstVisible_RevealsOnTileMove);
            Run("Test_FlashGuard_SkipsWindowAlreadyHiddenBySiblingLauncher", Test_FlashGuard_SkipsWindowAlreadyHiddenBySiblingLauncher);
            Run("Test_FlashGuard_DoesNotHideIfAlreadyTiledAtFirstShow", Test_FlashGuard_DoesNotHideIfAlreadyTiledAtFirstShow);
            Run("Test_FlashGuard_SafetyTimeoutRevealsWhenGlazeWmPaused", Test_FlashGuard_SafetyTimeoutRevealsWhenGlazeWmPaused);
            Run("Test_FlashGuard_IgnoresInvisibleMovesBeforeShow", Test_FlashGuard_IgnoresInvisibleMovesBeforeShow);
            Run("Test_FlashGuard_DetectsOffscreenColdWindow", Test_FlashGuard_DetectsOffscreenColdWindow);
            Run("Test_SocketResolver_MatchesExpectedExecutableCaseAndSlashInsensitive", Test_SocketResolver_MatchesExpectedExecutableCaseAndSlashInsensitive);
            Run("Test_SocketResolver_PrefersLocalAppDataInstallOverProgramFiles", Test_SocketResolver_PrefersLocalAppDataInstallOverProgramFiles);

            Console.WriteLine(string.Format("Total: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
