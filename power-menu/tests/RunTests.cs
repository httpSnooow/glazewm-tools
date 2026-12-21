using System;
using System.Collections.Generic;
using GlazePowerMenu;

namespace GlazePowerMenu.Tests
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

        private static void Test_DefaultCatalog_HasFiveRosePineActions()
        {
            PowerMenuController ctrl = new PowerMenuController();
            AssertEqual(5, ctrl.Items.Count, "Five power actions");

            AssertEqual(PowerActionId.Lock, ctrl.Items[0].Id, "Item 0 Lock");
            AssertEqual("L", ctrl.Items[0].ShortcutKey, "Lock key");
            AssertFalse(ctrl.Items[0].RequiresConfirmation, "Lock immediate");
            AssertEqual("#9ccfd8", ctrl.Items[0].AccentHex, "Lock foam accent");

            AssertEqual(PowerActionId.Sleep, ctrl.Items[1].Id, "Item 1 Sleep");
            AssertEqual("S", ctrl.Items[1].ShortcutKey, "Sleep key");
            AssertFalse(ctrl.Items[1].RequiresConfirmation, "Sleep immediate");
            AssertEqual("#c4a7e7", ctrl.Items[1].AccentHex, "Sleep iris accent");

            AssertEqual(PowerActionId.Reboot, ctrl.Items[2].Id, "Item 2 Reboot");
            AssertEqual("R", ctrl.Items[2].ShortcutKey, "Reboot key");
            AssertTrue(ctrl.Items[2].RequiresConfirmation, "Reboot requires confirmation");
            AssertEqual("#f6c177", ctrl.Items[2].AccentHex, "Reboot gold accent");

            AssertEqual(PowerActionId.Shutdown, ctrl.Items[3].Id, "Item 3 Shutdown");
            AssertEqual("P", ctrl.Items[3].ShortcutKey, "Shutdown key");
            AssertTrue(ctrl.Items[3].RequiresConfirmation, "Shutdown requires confirmation");
            AssertEqual("#eb6f92", ctrl.Items[3].AccentHex, "Shutdown love accent");

            AssertEqual(PowerActionId.ExitWm, ctrl.Items[4].Id, "Item 4 ExitWm");
            AssertEqual("E", ctrl.Items[4].ShortcutKey, "ExitWm key");
            AssertTrue(ctrl.Items[4].RequiresConfirmation, "ExitWm requires confirmation");
            AssertEqual("#bea3c7", ctrl.Items[4].AccentHex, "ExitWm rose accent");
        }

        private static void Test_NonDestructiveShortcuts_ExecuteImmediately()
        {
            PowerMenuController ctrl = new PowerMenuController();
            MenuOutcome lockRes = ctrl.HandleKey("l");
            AssertEqual(MenuOutcomeKind.Execute, lockRes.Kind, "L executes immediately");
            AssertEqual(PowerActionId.Lock, lockRes.Action.Id, "Executes Lock");
            AssertEqual("rundll32.exe", lockRes.Action.FileName, "Lock binary");
            AssertTrue(lockRes.Action.Arguments.Contains("LockWorkStation"), "Lock args");

            PowerMenuController ctrl2 = new PowerMenuController();
            MenuOutcome sleepRes = ctrl2.HandleKey("S");
            AssertEqual(MenuOutcomeKind.Execute, sleepRes.Kind, "S executes immediately");
            AssertEqual(PowerActionId.Sleep, sleepRes.Action.Id, "Executes Sleep");
        }

        private static void Test_DestructiveActions_RequireSecondConfirmation_AndEscBacksOut()
        {
            PowerMenuController ctrl = new PowerMenuController();

            // First press on P enters confirming state without executing
            MenuOutcome first = ctrl.HandleKey("p");
            AssertEqual(MenuOutcomeKind.None, first.Kind, "First P only arms confirmation");
            AssertEqual(3, ctrl.SelectedIndex, "Selection jumps to Shutdown card");
            AssertEqual(PowerActionId.Shutdown, ctrl.PendingConfirmAction.Value, "Pending confirm is Shutdown");

            // Esc cancels confirmation instead of closing immediately
            MenuOutcome cancelConfirm = ctrl.HandleKey("Escape");
            AssertEqual(MenuOutcomeKind.None, cancelConfirm.Kind, "First Esc cancels confirm");
            AssertFalse(ctrl.PendingConfirmAction.HasValue, "Confirm cleared");

            // Second Esc now closes the overlay
            MenuOutcome closeOverlay = ctrl.HandleKey("Escape");
            AssertEqual(MenuOutcomeKind.Close, closeOverlay.Kind, "Second Esc closes overlay");

            // Arming again and confirming via Enter executes Shutdown
            ctrl.HandleKey("p");
            MenuOutcome confirmed = ctrl.HandleKey("Enter");
            AssertEqual(MenuOutcomeKind.Execute, confirmed.Kind, "Enter confirms armed Shutdown");
            AssertEqual(PowerActionId.Shutdown, confirmed.Action.Id, "Shutdown executed");
            AssertEqual("shutdown.exe", confirmed.Action.FileName, "Shutdown exe");
            AssertEqual("/s /t 0", confirmed.Action.Arguments, "Shutdown args");
        }

        private static void Test_DestructiveRepeatKeyAndClick_ConfirmExecution()
        {
            PowerMenuController ctrl = new PowerMenuController();
            AssertEqual(MenuOutcomeKind.None, ctrl.HandleKey("r").Kind, "First R arms Reboot");
            MenuOutcome secondR = ctrl.HandleKey("r");
            AssertEqual(MenuOutcomeKind.Execute, secondR.Kind, "Second R confirms Reboot");
            AssertEqual(PowerActionId.Reboot, secondR.Action.Id, "Reboot executed");

            PowerMenuController ctrlClick = new PowerMenuController();
            AssertEqual(MenuOutcomeKind.None, ctrlClick.HandleCardClick(4).Kind, "First click on ExitWm arms");
            AssertEqual(PowerActionId.ExitWm, ctrlClick.PendingConfirmAction.Value, "Armed ExitWm");
            MenuOutcome secondClick = ctrlClick.HandleCardClick(4);
            AssertEqual(MenuOutcomeKind.Execute, secondClick.Kind, "Second click confirms ExitWm");
            AssertEqual(PowerActionId.ExitWm, secondClick.Action.Id, "ExitWm executed");
            AssertTrue(secondClick.Action.Arguments.Contains("wm-exit"), "ExitWm uses wm-exit");
        }

        private static void Test_Navigation_WrapsAndClearsPendingConfirmation()
        {
            PowerMenuController ctrl = new PowerMenuController();
            AssertEqual(0, ctrl.SelectedIndex, "Starts at index 0");

            ctrl.HandleKey("Left");
            AssertEqual(4, ctrl.SelectedIndex, "Left wraps from 0 to 4");

            ctrl.HandleKey("l"); // wait: L is Lock shortcut, check Right/H/Tab!
            // Verify H moves left and Right/Tab moves right without triggering L shortcut
            PowerMenuController nav = new PowerMenuController();
            nav.HandleKey("Right");
            AssertEqual(1, nav.SelectedIndex, "Right moves to 1");
            nav.HandleKey("Tab");
            AssertEqual(2, nav.SelectedIndex, "Tab moves to 2");
            nav.HandleKey("Enter"); // arms Reboot (index 2)
            AssertTrue(nav.PendingConfirmAction.HasValue, "Reboot armed via Enter");

            nav.HandleKey("h");
            AssertEqual(1, nav.SelectedIndex, "H moves left to 1");
            AssertFalse(nav.PendingConfirmAction.HasValue, "Moving clears pending confirmation");

            nav.HandleKey("ShiftTab");
            AssertEqual(0, nav.SelectedIndex, "ShiftTab moves left to 0");
        }

        private static void Test_LayoutGrid_CenteredMultiplesOf8AndResponsive()
        {
            IList<CardBox> fullHd = PowerMenuLayout.ComputeCardBoxes(1920, 1200, 5);
            AssertEqual(5, fullHd.Count, "5 card boxes");
            AssertEqual(144, fullHd[0].Width, "Standard 8px-grid card width");
            AssertEqual(168, fullHd[0].Height, "Standard 8px-grid card height");
            AssertEqual(16, fullHd[1].X - (fullHd[0].X + fullHd[0].Width), "16px gap between cards");
            AssertTrue(fullHd[0].X > 0 && (fullHd[4].X + fullHd[4].Width) < 1920, "Centered horizontally");
            AssertTrue(fullHd[0].Y > 0 && (fullHd[0].Y + fullHd[0].Height) < 1200, "Centered vertically");

            // Narrow viewport scales down cleanly without clipping
            IList<CardBox> narrow = PowerMenuLayout.ComputeCardBoxes(640, 480, 5);
            AssertEqual(5, narrow.Count, "5 boxes on narrow screen");
            AssertTrue(narrow[0].X >= 16, "Left margin preserved on narrow screen");
            AssertTrue(narrow[4].X + narrow[4].Width <= 624, "Right margin preserved on narrow screen");
            AssertTrue(narrow[0].Width >= 88 && narrow[0].Height >= 96, "Usable hit target on narrow screen");
        }

        private static void Test_CliArgs_DryRunAndAutoClose()
        {
            PowerMenuOptions def = PowerMenuOptions.ParseArgs(new string[0]);
            AssertFalse(def.DryRun, "DryRun default false");
            AssertEqual(0, def.AutoCloseMs, "AutoCloseMs default 0");

            PowerMenuOptions parsed = PowerMenuOptions.ParseArgs(new[] { "--dry-run", "--auto-close-ms", "450" });
            AssertTrue(parsed.DryRun, "DryRun parsed");
            AssertEqual(450, parsed.AutoCloseMs, "AutoCloseMs parsed");
        }

        private static void Test_Theme_LoadFullPartialCorruptAndController()
        {
            PowerMenuTheme full = PowerMenuTheme.LoadFromJson(
                "{\"base\":\"#111111\",\"surface\":\"#222222\",\"overlay\":\"#333333\",\"muted\":\"#444444\",\"subtle\":\"#555555\",\"text\":\"#eeeeee\",\"rose\":\"#abcdef\",\"lock\":\"#010203\",\"sleep\":\"#020304\",\"reboot\":\"#030405\",\"shutdown\":\"#040506\",\"exitWm\":\"#050607\"}");
            AssertEqual("#111111", full.BaseHex, "Full Base");
            AssertEqual("#010203", full.LockHex, "Full Lock");
            AssertEqual("#050607", full.ExitWmHex, "Full ExitWm");

            PowerMenuTheme partial = PowerMenuTheme.LoadFromJson("{\"base\":\"#101010\",\"lock\":\"#aabbcc\"}");
            AssertEqual("#101010", partial.BaseHex, "Partial Base");
            AssertEqual("#1a1720", partial.SurfaceHex, "Partial Surface fallback");
            AssertEqual("#aabbcc", partial.LockHex, "Partial Lock");
            AssertEqual("#eb6f92", partial.ShutdownHex, "Partial Shutdown fallback");

            PowerMenuTheme accentAlias = PowerMenuTheme.LoadFromJson("{\"accent\":\"#38c4e5\"}");
            AssertEqual("#38c4e5", accentAlias.RoseHex, "Accent alias maps to RoseHex");

            PowerMenuTheme corrupt = PowerMenuTheme.LoadFromJson("{broken json");
            AssertEqual("#0c0b0f", corrupt.BaseHex, "Corrupt fallback Base");
            AssertEqual("#bea3c7", corrupt.RoseHex, "Corrupt fallback Rose");

            PowerMenuController themedCtrl = new PowerMenuController(partial);
            AssertEqual("#aabbcc", themedCtrl.Items[0].AccentHex, "Controller uses theme Lock");
            AssertEqual("#eb6f92", themedCtrl.Items[3].AccentHex, "Controller uses theme Shutdown");
        }

        public static int Main()
        {
            Run("Test_DefaultCatalog_HasFiveRosePineActions", Test_DefaultCatalog_HasFiveRosePineActions);
            Run("Test_NonDestructiveShortcuts_ExecuteImmediately", Test_NonDestructiveShortcuts_ExecuteImmediately);
            Run("Test_DestructiveActions_RequireSecondConfirmation_AndEscBacksOut", Test_DestructiveActions_RequireSecondConfirmation_AndEscBacksOut);
            Run("Test_DestructiveRepeatKeyAndClick_ConfirmExecution", Test_DestructiveRepeatKeyAndClick_ConfirmExecution);
            Run("Test_Navigation_WrapsAndClearsPendingConfirmation", Test_Navigation_WrapsAndClearsPendingConfirmation);
            Run("Test_LayoutGrid_CenteredMultiplesOf8AndResponsive", Test_LayoutGrid_CenteredMultiplesOf8AndResponsive);
            Run("Test_CliArgs_DryRunAndAutoClose", Test_CliArgs_DryRunAndAutoClose);
            Run("Test_Theme_LoadFullPartialCorruptAndController", Test_Theme_LoadFullPartialCorruptAndController);

            Console.WriteLine(string.Format("Total: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
