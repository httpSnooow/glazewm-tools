using System;
using System.Drawing;
using FocusTrail;

namespace FocusTrail.Tests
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

        private static void AssertNear(float expected, float actual, float eps, string label)
        {
            if (Math.Abs(expected - actual) > eps)
                throw new Exception(string.Format("{0}: expected <{1}> +/- {2}, actual <{3}>", label, expected, eps, actual));
        }

        private static void Test_Config_Defaults()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            AssertEqual(Color.FromArgb(0x0B, 0x0B, 0x0B), cfg.Color, "Color");
            AssertEqual(Color.FromArgb(0x0B, 0x0B, 0x0B), cfg.CoreColor, "CoreColor");
            AssertEqual(Color.FromArgb(0xFF, 0xFF, 0xFF), cfg.OutlineColor, "OutlineColor");
            AssertNear(0.16f, cfg.OutlineOpacity, 0.001f, "OutlineOpacity");
            AssertEqual(170, cfg.DurationMs, "DurationMs");
            AssertNear(3.5f, cfg.HeadRadius, 0.001f, "HeadRadius");
            AssertNear(0f, cfg.GlowSize, 0.001f, "GlowSize");
            AssertNear(0.88f, cfg.Opacity, 0.001f, "Opacity");
            AssertNear(80f, cfg.MinJumpDistance, 0.001f, "MinJumpDistance");
            AssertEqual(60, cfg.Fps, "Fps");
            AssertEqual("ws://127.0.0.1:6123", cfg.IpcUri, "IpcUri");
            AssertEqual("action", cfg.Mode, "Default Mode");
        }

        private static void Test_Config_ValidJsonOverrides()
        {
            string json = "{\"mode\":\"cursor\",\"color\":\"#eb6f92\",\"coreColor\":\"#ffffff\",\"outlineColor\":\"#222222\",\"outlineOpacity\":0.5,\"durationMs\":180,\"headRadius\":9.5,\"glowSize\":20,\"opacity\":0.75,\"minJumpDistance\":100,\"fps\":120,\"ipcUri\":\"ws://127.0.0.1:9999\"}";
            TrailConfig cfg = TrailConfig.LoadFromJson(json);
            AssertEqual("cursor", cfg.Mode, "Mode override");
            AssertEqual(Color.FromArgb(0xEB, 0x6F, 0x92), cfg.Color, "Color");
            AssertEqual(Color.FromArgb(0xFF, 0xFF, 0xFF), cfg.CoreColor, "CoreColor");
            AssertEqual(Color.FromArgb(0x22, 0x22, 0x22), cfg.OutlineColor, "OutlineColor");
            AssertNear(0.5f, cfg.OutlineOpacity, 0.001f, "OutlineOpacity");
            AssertEqual(180, cfg.DurationMs, "DurationMs");
            AssertNear(9.5f, cfg.HeadRadius, 0.001f, "HeadRadius");
            AssertNear(20f, cfg.GlowSize, 0.001f, "GlowSize");
            AssertNear(0.75f, cfg.Opacity, 0.001f, "Opacity");
            AssertNear(100f, cfg.MinJumpDistance, 0.001f, "MinJumpDistance");
            AssertEqual(120, cfg.Fps, "Fps");
            AssertEqual("ws://127.0.0.1:9999", cfg.IpcUri, "IpcUri");
        }

        private static void Test_Config_MalformedAndOutOfRangeValuesFallbackSafely()
        {
            TrailConfig badJson = TrailConfig.LoadFromJson("{not valid json");
            AssertEqual(170, badJson.DurationMs, "BadJson DurationMs");
            AssertEqual(Color.FromArgb(0x0B, 0x0B, 0x0B), badJson.Color, "BadJson Color");

            string wildJson = "{\"color\":\"notacolor\",\"coreColor\":\"#12\",\"outlineColor\":\"zzz\",\"outlineOpacity\":2.5,\"durationMs\":-50,\"headRadius\":0,\"glowSize\":-5,\"opacity\":5.0,\"minJumpDistance\":-10,\"fps\":0,\"ipcUri\":\"\"}";
            TrailConfig clamped = TrailConfig.LoadFromJson(wildJson);
            AssertEqual(Color.FromArgb(0x0B, 0x0B, 0x0B), clamped.Color, "Fallback Color");
            AssertEqual(Color.FromArgb(0x0B, 0x0B, 0x0B), clamped.CoreColor, "Fallback CoreColor");
            AssertEqual(Color.FromArgb(0xFF, 0xFF, 0xFF), clamped.OutlineColor, "Fallback OutlineColor");
            AssertTrue(clamped.OutlineOpacity >= 0f && clamped.OutlineOpacity <= 1.0f, "OutlineOpacity clamped");
            AssertTrue(clamped.DurationMs >= 50 && clamped.DurationMs <= 2000, "DurationMs clamped");
            AssertTrue(clamped.HeadRadius >= 1f && clamped.HeadRadius <= 40f, "HeadRadius clamped");
            AssertTrue(clamped.GlowSize >= 0f && clamped.GlowSize <= 80f, "GlowSize clamped");
            AssertTrue(clamped.Opacity >= 0.05f && clamped.Opacity <= 1.0f, "Opacity clamped");
            AssertTrue(clamped.MinJumpDistance >= 1f && clamped.MinJumpDistance <= 2000f, "MinJumpDistance clamped");
            AssertTrue(clamped.Fps >= 15 && clamped.Fps <= 240, "Fps clamped");
            AssertEqual("ws://127.0.0.1:6123", clamped.IpcUri, "Fallback IpcUri");
            AssertEqual("action", TrailConfig.LoadFromJson("{\"mode\":\"bogus\"}").Mode, "Invalid mode falls back to action");
        }

        private static void Test_JumpDetector_KeyboardJumpTriggersFromPreJumpCursor()
        {
            JumpDetector detector = new JumpDetector(80f);
            detector.RecordCursor(0, 300f, 500f);
            detector.RecordCursor(25, 300f, 500f);
            detector.RecordCursor(50, 300f, 500f);
            detector.RecordCursor(75, 300f, 500f);

            FocusContainer target = new FocusContainer("win-2", "window", 960f, 50f, 880f, 900f);
            JumpDecision decision = detector.EvaluateFocusChange(target, target.Center, 90, null);

            AssertTrue(decision.ShouldTrigger, "Keyboard jump should trigger");
            AssertNear(300f, decision.Start.X, 0.01f, "Start.X");
            AssertNear(500f, decision.Start.Y, 0.01f, "Start.Y");
            AssertNear(target.Center.X, decision.End.X, 0.01f, "End.X");
            AssertNear(target.Center.Y, decision.End.Y, 0.01f, "End.Y");
        }

        private static void Test_JumpDetector_ManualMouseCrossingBorderDoesNotTrigger()
        {
            JumpDetector detector = new JumpDetector(80f);
            detector.RecordCursor(0, 930f, 500f);
            detector.RecordCursor(25, 950f, 500f);
            detector.RecordCursor(50, 970f, 500f);
            detector.RecordCursor(75, 985f, 500f);

            FocusContainer target = new FocusContainer("win-2", "window", 960f, 50f, 960f, 900f);
            JumpDecision decision = detector.EvaluateFocusChange(target, new PointF2(985f, 500f), 80, null);

            AssertTrue(!decision.ShouldTrigger, "Manual border crossing must not trigger");
        }

        private static void Test_JumpDetector_ManualFastMouseNearCenterWithoutTeleportDoesNotTrigger()
        {
            JumpDetector detector = new JumpDetector(80f);
            detector.RecordCursor(0, 1290f, 500f);
            detector.RecordCursor(25, 1340f, 500f);
            detector.RecordCursor(50, 1390f, 500f);
            detector.RecordCursor(75, 1440f, 500f);

            FocusContainer target = new FocusContainer("win-2", "window", 960f, 50f, 960f, 900f);
            JumpDecision decision = detector.EvaluateFocusChange(target, new PointF2(1440f, 500f), 85, null);

            AssertTrue(!decision.ShouldTrigger, "Smooth mouse movement to center must not trigger");
        }

        private static void Test_JumpDetector_SmallJumpBelowMinDistanceDoesNotTrigger()
        {
            JumpDetector detector = new JumpDetector(80f);
            detector.RecordCursor(0, 460f, 500f);
            detector.RecordCursor(25, 460f, 500f);

            FocusContainer target = new FocusContainer("win-near", "window", 400f, 400f, 200f, 200f);
            JumpDecision decision = detector.EvaluateFocusChange(target, new PointF2(500f, 500f), 40, null);

            AssertTrue(!decision.ShouldTrigger, "Jump shorter than minJumpDistance must not trigger");
        }

        private static void Test_JumpDetector_DuplicateAndInvalidContainersIgnored()
        {
            JumpDetector detector = new JumpDetector(80f);
            detector.RecordCursor(0, 100f, 100f);

            FocusContainer zero = new FocusContainer("zero", "window", 1000f, 500f, 0f, 500f);
            AssertTrue(!detector.EvaluateFocusChange(zero, new PointF2(1000f, 750f), 20, null).ShouldTrigger, "Zero-width ignored");

            FocusContainer win = new FocusContainer("win-1", "window", 1000f, 100f, 800f, 800f);
            AssertTrue(detector.EvaluateFocusChange(win, win.Center, 40, null).ShouldTrigger, "First focus triggers");
            detector.RecordCursor(60, 100f, 100f);
            AssertTrue(!detector.EvaluateFocusChange(win, win.Center, 80, null).ShouldTrigger, "Duplicate container ignored");

            FocusContainer ws = new FocusContainer("ws-2", "workspace", 1920f, 0f, 1920f, 1080f);
            AssertTrue(detector.EvaluateFocusChange(ws, ws.Center, 100, null).ShouldTrigger, "Workspace jump triggers");
        }

        private static void Test_JumpDetector_RapidChainedJumpUsesActiveHead()
        {
            JumpDetector detector = new JumpDetector(80f);
            detector.RecordCursor(0, 200f, 500f);
            FocusContainer win1 = new FocusContainer("win-1", "window", 1000f, 100f, 800f, 800f);
            AssertTrue(detector.EvaluateFocusChange(win1, win1.Center, 20, null).ShouldTrigger, "First jump triggers");
            detector.RecordCursor(30, win1.Center.X, win1.Center.Y);

            FocusContainer win2 = new FocusContainer("win-2", "window", 1920f, 0f, 1920f, 1080f);
            PointF2 activeHead = new PointF2(900f, 400f);
            JumpDecision chained = detector.EvaluateFocusChange(win2, win2.Center, 60, activeHead);

            AssertTrue(chained.ShouldTrigger, "Chained jump triggers");
            AssertNear(900f, chained.Start.X, 0.01f, "Chained Start.X");
            AssertNear(400f, chained.Start.Y, 0.01f, "Chained Start.Y");
            AssertNear(win2.Center.X, chained.End.X, 0.01f, "Chained End.X");
            AssertNear(win2.Center.Y, chained.End.Y, 0.01f, "Chained End.Y");
        }

        private static void Test_JumpDetector_JumpAlreadyLandedInLastSampleStillRecoversPreJumpOrigin()
        {
            JumpDetector detector = new JumpDetector(80f);
            detector.RecordCursor(25, 200f, 300f);
            detector.RecordCursor(50, 200f, 300f);
            detector.RecordCursor(75, 2500f, 500f);

            FocusContainer target = new FocusContainer("win-mon2", "window", 1920f, 0f, 1160f, 1000f);
            JumpDecision decision = detector.EvaluateFocusChange(target, new PointF2(2500f, 500f), 80, null);

            AssertTrue(decision.ShouldTrigger, "Pre-recorded jump should still trigger");
            AssertNear(200f, decision.Start.X, 0.01f, "Recovered Start.X");
            AssertNear(300f, decision.Start.Y, 0.01f, "Recovered Start.Y");
            AssertNear(2500f, decision.End.X, 0.01f, "End.X");
            AssertNear(500f, decision.End.Y, 0.01f, "End.Y");
        }

        private static void Test_Animator_HeadLeadsTailAndReachesEnd()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.DurationMs = 220;
            TrailAnimator animator = new TrailAnimator();
            animator.Start(new PointF2(0f, 0f), new PointF2(1000f, 0f), cfg, 1000);

            AssertTrue(animator.IsActive, "Animator active after Start");

            TrailFrame f0 = animator.Sample(1000);
            AssertTrue(!f0.IsFinished, "Not finished at t=0");
            AssertNear(0f, f0.Head.X, 0.01f, "Head.X at t=0");
            AssertNear(0f, f0.Tail.X, 0.01f, "Tail.X at t=0");

            TrailFrame f25 = animator.Sample(1055);
            AssertTrue(!f25.IsFinished, "Not finished at t=25%");
            AssertTrue(f25.Head.X > f25.Tail.X + 400f, "Strong elastic smear at t=25%");
            AssertTrue(f25.TaperedOutline != null && f25.TaperedOutline.Length >= 6, "Tapered polygon has vertices");

            TrailFrame f75 = animator.Sample(1165);
            AssertTrue(!f75.IsFinished, "Not finished at t=75%");
            AssertTrue(f75.Head.X > 990f, "Head near end at t=75%");
            AssertTrue(f75.Tail.X > 500f, "Tail catching up at t=75%");
            AssertTrue(f75.Alpha > 0f && f75.Alpha < cfg.Opacity, "Alpha fading smoothly at t=75%");

            TrailFrame f100 = animator.Sample(1220);
            AssertTrue(f100.IsFinished, "Finished at t=100%");
            AssertTrue(!animator.IsActive, "Inactive when finished");
        }

        private static void Test_Animator_CrossMonitorAndNegativeBounds()
        {
            IntRect cross = TrailAnimator.ComputeBoundingRect(new PointF2(1800f, 600f), new PointF2(2880f, 540f), 7f, 14f);
            AssertTrue(cross.X <= 1767 && cross.X + cross.Width >= 2913, "Cross-monitor X encloses padding");
            AssertTrue(cross.Y <= 507 && cross.Y + cross.Height >= 633, "Cross-monitor Y encloses padding");
            AssertTrue(cross.Width > 0 && cross.Height > 0, "Positive cross-monitor bounds");

            IntRect neg = TrailAnimator.ComputeBoundingRect(new PointF2(-1200f, -100f), new PointF2(400f, 500f), 7f, 14f);
            AssertTrue(neg.X <= -1233 && neg.X + neg.Width >= 433, "Negative X encloses padding");
            AssertTrue(neg.Y <= -133 && neg.Y + neg.Height >= 533, "Negative Y encloses padding");
            AssertTrue(neg.Width > 0 && neg.Height > 0, "Positive negative-origin bounds");
        }

        private static void Test_Animator_ZeroDistanceDoesNotNaNOrCrash()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            TrailAnimator animator = new TrailAnimator();
            animator.Start(new PointF2(500f, 500f), new PointF2(500f, 500f), cfg, 0);

            TrailFrame frame = animator.Sample(50);
            AssertTrue(!float.IsNaN(frame.Head.X) && !float.IsNaN(frame.Head.Y), "Head finite");
            AssertTrue(!float.IsNaN(frame.Tail.X) && !float.IsNaN(frame.Tail.Y), "Tail finite");
            AssertTrue(frame.TaperedOutline != null, "Outline non-null");
            for (int i = 0; i < frame.TaperedOutline.Length; i++)
            {
                AssertTrue(!float.IsNaN(frame.TaperedOutline[i].X) && !float.IsNaN(frame.TaperedOutline[i].Y), "Outline vertex finite");
            }
        }

        private static void Test_Animator_ChainedStartReplacesMidFlight()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            TrailAnimator animator = new TrailAnimator();
            animator.Start(new PointF2(100f, 500f), new PointF2(1100f, 500f), cfg, 0);
            animator.Sample(60);

            AssertTrue(animator.CurrentHead.HasValue, "CurrentHead present mid-flight");
            PointF2 midHead = animator.CurrentHead.Value;

            PointF2 nextTarget = new PointF2(2800f, 600f);
            animator.Start(midHead, nextTarget, cfg, 60);
            IntRect bounds = animator.CurrentBounds;

            AssertTrue(bounds.X <= (int)Math.Floor(midHead.X) && bounds.X + bounds.Width >= (int)Math.Ceiling(nextTarget.X), "Chained bounds cover midHead to nextTarget");
            AssertTrue(animator.IsActive, "Still active after chained restart");
        }

        private static void Test_IpcParser_ValidFocusChangedWindow()
        {
            string json = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focus_changed\",\"focusedContainer\":{\"type\":\"window\",\"id\":\"9d90dfd1\",\"x\":1932,\"y\":62,\"width\":1896,\"height\":1006,\"hasFocus\":true,\"handle\":854262,\"processName\":\"wezterm-gui\"}}}";
            FocusContainer container = FocusEventParser.TryParseFocusChanged(json);

            AssertTrue(container != null, "Window focus_changed parsed");
            AssertEqual("9d90dfd1", container.Id, "Id");
            AssertEqual("window", container.Type, "Type");
            AssertNear(1932f, container.X, 0.01f, "X");
            AssertNear(62f, container.Y, 0.01f, "Y");
            AssertNear(1896f, container.Width, 0.01f, "Width");
            AssertNear(1006f, container.Height, 0.01f, "Height");
            AssertEqual(new IntPtr(854262), container.Handle, "Handle");
            AssertEqual("wezterm-gui", container.ProcessName, "ProcessName");
        }

        private static void Test_IpcParser_ValidFocusChangedWorkspace()
        {
            string json = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focus_changed\",\"focusedContainer\":{\"type\":\"workspace\",\"id\":\"ws-1\",\"x\":0,\"y\":0,\"width\":1920,\"height\":1200}}}";
            FocusContainer container = FocusEventParser.TryParseFocusChanged(json);

            AssertTrue(container != null, "Workspace focus_changed parsed");
            AssertEqual("ws-1", container.Id, "Id");
            AssertEqual("workspace", container.Type, "Type");
            AssertNear(960f, container.Center.X, 0.01f, "Center.X");
            AssertNear(600f, container.Center.Y, 0.01f, "Center.Y");
        }

        private static void Test_IpcParser_IgnoresAckAndOtherEvents()
        {
            string ack = "{\"messageType\":\"client_response\",\"clientMessage\":\"sub -e focus_changed\",\"success\":true}";
            AssertTrue(FocusEventParser.TryParseFocusChanged(ack) == null, "Ack ignored");

            string other = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"workspace_activated\",\"activatedWorkspace\":{\"id\":\"ws-2\"}}}";
            AssertTrue(FocusEventParser.TryParseFocusChanged(other) == null, "Other event ignored");

            string missing = "{\"messageType\":\"event_subscription\",\"data\":{\"eventType\":\"focus_changed\"}}";
            AssertTrue(FocusEventParser.TryParseFocusChanged(missing) == null, "Missing focusedContainer ignored");
        }

        private static void Test_IpcParser_MalformedJsonReturnsNullSafely()
        {
            AssertTrue(FocusEventParser.TryParseFocusChanged("") == null, "Empty returns null");
            AssertTrue(FocusEventParser.TryParseFocusChanged("{\"data\":") == null, "Truncated returns null");
            AssertTrue(FocusEventParser.TryParseFocusChanged("{\"messageType\":\"event_subscription\",\"data\":\"bad\"}") == null, "Wrong type returns null");
        }

        private static void Test_Animator_GradientSpanCoversHeadCap()
        {
            GradientSpan span = TrailAnimator.ComputeGradientSpan(new PointF2(0f, 0f), new PointF2(100f, 0f), 21f);
            AssertTrue(span.End.X >= 121.9f, "Gradient end extends beyond head + capRadius + 1");
            AssertNear(0f, span.End.Y, 0.01f, "Gradient end Y aligned");
            AssertTrue(span.HeadStop > 0.7f && span.HeadStop < 0.9f, "HeadStop places full color at head and holds through cap");
        }

        private static void Test_Animator_GetHeadAtComputesLivePositionWithoutPriorSample()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.DurationMs = 220;
            TrailAnimator animator = new TrailAnimator();
            animator.Start(new PointF2(0f, 0f), new PointF2(1000f, 0f), cfg, 100);

            // Without calling Sample(122), GetHeadAt(122) must return live eased position (~344), not stale start (0)
            PointF2? live = animator.GetHeadAt(122);
            AssertTrue(live.HasValue, "Live head exists mid-flight");
            AssertTrue(live.Value.X > 300f && live.Value.X < 400f, "Live head reflects EaseOutQuart at 10%");
            AssertTrue(!animator.GetHeadAt(350).HasValue, "GetHeadAt returns null after duration");
        }

        private static void Test_JumpDetector_DelayedSettleDoesNotBurnContainerIdBeforeJumpLands()
        {
            JumpDetector detector = new JumpDetector(80f);
            detector.RecordCursor(0, 200f, 400f);
            detector.RecordCursor(25, 200f, 400f);

            FocusContainer target = new FocusContainer("win-slow", "window", 1920f, 0f, 1920f, 1080f);
            // Attempt 1 at t=35: cursor_jump hasn't landed yet, allowCommitWhenNotNearCenter=false
            JumpDecision early = detector.EvaluateFocusChange(target, new PointF2(200f, 400f), 35, null, false);
            AssertTrue(!early.ShouldTrigger, "Early check before jump must not trigger");

            // Attempt 2 at t=55: cursor_jump lands at target center — must still trigger (ID was NOT burned)
            JumpDecision landed = detector.EvaluateFocusChange(target, target.Center, 55, null, true);
            AssertTrue(landed.ShouldTrigger, "Delayed cursor_jump triggers once landed");
            AssertNear(200f, landed.Start.X, 0.01f, "Start.X preserved");
            AssertNear(target.Center.X, landed.End.X, 0.01f, "End.X at target center");
        }

        private static void Test_Config_TryLoadFromFileRejectsMalformedAndNumericEdgeCases()
        {
            TrailConfig parsed;
            AssertTrue(!TrailConfig.TryLoadFromFile("C:\\nonexistent_focus_trail_99999.json", out parsed), "Missing file returns false");

            // Boolean values and huge double overflow must not coerce to wrong bounds
            string weird = "{\"durationMs\":true,\"fps\":1e30,\"minJumpDistance\":0,\"outlineOpacity\":-1}";
            TrailConfig cfg = TrailConfig.LoadFromJson(weird);
            AssertEqual(170, cfg.DurationMs, "Boolean durationMs ignored -> default 170");
            AssertEqual(240, cfg.Fps, "Huge fps clamps to max 240, not min");
            AssertTrue(cfg.MinJumpDistance >= 1f, "MinJumpDistance clamped >= 1f");
            AssertNear(0f, cfg.OutlineOpacity, 0.001f, "Negative OutlineOpacity clamps to 0");
        }

        private static void Test_ActionTarget_WezTermCaretParseAndScreenMapping()
        {
            WezTermCaretData parsed;
            AssertTrue(WezTermCaretData.TryParse("{\"relX\":34.5,\"relY\":1042.0,\"pixelW\":1127,\"pixelH\":1126}", out parsed), "Valid WezTerm JSON");
            AssertNear(34.5f, parsed.RelX, 0.01f, "RelX");
            AssertNear(1042.0f, parsed.RelY, 0.01f, "RelY");

            FocusContainer term = new FocusContainer("t1", "window", 12f, 62f, 1127f, 1126f, new IntPtr(854262), "wezterm-gui");
            PointF2 screenPt;
            AssertTrue(ActionTargetMath.TryResolveWezTermScreenPoint(parsed, new PointF2(12f, 62f), term, out screenPt), "Maps valid caret to screen");
            AssertNear(46.5f, screenPt.X, 0.01f, "Screen X");
            AssertNear(1104.0f, screenPt.Y, 0.01f, "Screen Y");

            // Mismatched dimensions (stale file from a much narrower WezTerm window) rejected
            FocusContainer narrowTerm = new FocusContainer("t2", "window", 1151f, 62f, 757f, 1126f, new IntPtr(8783146), "wezterm-gui");
            AssertTrue(!ActionTargetMath.TryResolveWezTermScreenPoint(parsed, new PointF2(1151f, 62f), narrowTerm, out screenPt), "Rejects mismatched window size");

            // Malformed JSON rejected safely
            AssertTrue(!WezTermCaretData.TryParse("{bad", out parsed), "Malformed WezTerm JSON returns false");
        }

        private static void Test_ActionTarget_UiaElementSelectionRules()
        {
            FocusContainer zen = new FocusContainer("zen-1", "window", 1932f, 62f, 1896f, 1006f, new IntPtr(1049888), "zen");
            PointF2 pt;

            // Exact caret rect (narrow 2x20) inside container -> accepted
            AssertTrue(ActionTargetMath.TrySelectUiaElementPoint(2200f, 110f, 2f, 20f, true, zen, out pt), "Caret rect accepted");
            AssertNear(2201f, pt.X, 0.01f, "Caret X");
            AssertNear(120f, pt.Y, 0.01f, "Caret Y");

            // Focused address bar (600x34) inside container -> accepted at center
            AssertTrue(ActionTargetMath.TrySelectUiaElementPoint(2100f, 80f, 600f, 34f, false, zen, out pt), "Address bar accepted");
            AssertNear(2400f, pt.X, 0.01f, "Address bar center X");
            AssertNear(97f, pt.Y, 0.01f, "Address bar center Y");

            // Whole-window element (>85% width AND >85% height) -> rejected so fallback applies cleanly
            AssertTrue(!ActionTargetMath.TrySelectUiaElementPoint(1932f, 62f, 1896f, 1006f, false, zen, out pt), "Whole window UIA pane rejected");

            // Stale element from Monitor 1 outside Monitor 2 container -> rejected
            AssertTrue(!ActionTargetMath.TrySelectUiaElementPoint(300f, 400f, 200f, 30f, false, zen, out pt), "Out-of-container UIA element rejected");
        }

        private static void Test_ActionTrailState_TransitionsOutgoingAndChained()
        {
            ActionTrailState state = new ActionTrailState();
            FocusContainer term1 = new FocusContainer("t1", "window", 12f, 62f, 1127f, 1126f, new IntPtr(1), "wezterm-gui");
            FocusContainer term2 = new FocusContainer("t2", "window", 1151f, 62f, 757f, 1126f, new IntPtr(2), "wezterm-gui");
            FocusContainer zen = new FocusContainer("z1", "window", 1932f, 62f, 1896f, 1006f, new IntPtr(3), "zen");

            // 1. First focus seeds state without triggering jump from (0,0)
            JumpDecision first = state.EvaluateTransition(term1, new PointF2(60f, 200f), null, null, 80f);
            AssertTrue(!first.ShouldTrigger, "First focus seeds state without triggering");

            // 2. Switching to term2 with fresh outgoing WezTerm blur caret at line 38 (60, 1080) starts from line 38!
            JumpDecision second = state.EvaluateTransition(term2, new PointF2(1200f, 400f), new PointF2(60f, 1080f), null, 80f);
            AssertTrue(second.ShouldTrigger, "Second focus triggers");
            AssertNear(60f, second.Start.X, 0.01f, "Outgoing blur Start.X");
            AssertNear(1080f, second.Start.Y, 0.01f, "Outgoing blur Start.Y");
            AssertNear(1200f, second.End.X, 0.01f, "Target caret End.X");
            AssertNear(400f, second.End.Y, 0.01f, "Target caret End.Y");

            // 3. Duplicate focus on term2 ignored
            JumpDecision dup = state.EvaluateTransition(term2, new PointF2(1200f, 400f), null, null, 80f);
            AssertTrue(!dup.ShouldTrigger, "Duplicate container ignored");

            // 4. Rapid chained switch to zen uses live activeHead instead of stale last point
            JumpDecision chained = state.EvaluateTransition(zen, new PointF2(2400f, 97f), null, new PointF2(900f, 500f), 80f);
            AssertTrue(chained.ShouldTrigger, "Chained action transition triggers");
            AssertNear(900f, chained.Start.X, 0.01f, "Chained live head Start.X");
            AssertNear(500f, chained.Start.Y, 0.01f, "Chained live head Start.Y");
            AssertNear(2400f, chained.End.X, 0.01f, "Zen address bar End.X");
            AssertNear(97f, chained.End.Y, 0.01f, "Zen address bar End.Y");
        }

        private static void Test_IpcParser_QueryFocusedResponse()
        {
            string json = "{\"messageType\":\"client_response\",\"clientMessage\":\"query focused\",\"data\":{\"focused\":{\"type\":\"window\",\"id\":\"6028a682\",\"x\":12,\"y\":62,\"width\":1127,\"height\":1126,\"handle\":854262,\"processName\":\"wezterm-gui\"}},\"success\":true}";
            FocusContainer container = FocusEventParser.TryParseQueryFocused(json);
            AssertTrue(container != null, "query focused parsed");
            AssertEqual("6028a682", container.Id, "Id");
            AssertEqual("wezterm-gui", container.ProcessName, "ProcessName");
            AssertEqual(new IntPtr(854262), container.Handle, "Handle");
        }

        private static void Test_ActionTarget_WezTermScrollbackAndDeduplication()
        {
            WezTermCaretData d1, d2;
            AssertTrue(WezTermCaretData.TryParse("{\"relX\":40,\"relY\":993.5,\"pixelW\":940,\"pixelH\":1126,\"winId\":1,\"seq\":101}", out d1), "Parses winId and seq");
            AssertEqual(1L, d1.WinId, "WinId");
            AssertEqual(101L, d1.Seq, "Seq");

            // Same-size WezTerm -> WezTerm switch must reject re-reading identical (mtime, content) stamp
            AssertTrue(WezTermCaretData.TryParse("{\"relX\":40,\"relY\":993.5,\"pixelW\":940,\"pixelH\":1126,\"winId\":1,\"seq\":101}", out d2), "Second parse");
            AssertTrue(ActionTargetMath.IsDuplicateWezTermWrite(1000L, d1, 1000L, d2), "Identical stamp detected as stale duplicate");

            WezTermCaretData d3;
            AssertTrue(WezTermCaretData.TryParse("{\"relX\":40,\"relY\":993.5,\"pixelW\":940,\"pixelH\":1126,\"winId\":2,\"seq\":102}", out d3), "New window parse");
            AssertTrue(!ActionTargetMath.IsDuplicateWezTermWrite(1000L, d1, 1005L, d3), "New window write accepted");
        }

        private static void Test_ActionTarget_Win32CaretRequiresValidWindowHandle()
        {
            FocusContainer emptyWs = new FocusContainer("ws-2", "workspace", 1920f, 0f, 1920f, 1080f, IntPtr.Zero, null);
            AssertTrue(!ActionTargetMath.CanQueryWin32Caret(emptyWs), "Workspace must not query Win32 caret via GetForegroundWindow");

            FocusContainer winNoHandle = new FocusContainer("w-no", "window", 0f, 0f, 800f, 600f, IntPtr.Zero, "notepad");
            AssertTrue(!ActionTargetMath.CanQueryWin32Caret(winNoHandle), "Zero-handle window must not query fallback foreground window");

            FocusContainer validWin = new FocusContainer("w-ok", "window", 0f, 0f, 800f, 600f, new IntPtr(12345), "notepad");
            AssertTrue(ActionTargetMath.CanQueryWin32Caret(validWin), "Valid window with handle can query Win32 caret");
        }

        private static void Test_Config_NewAnimationOptionsParseAndClamp()
        {
            TrailConfig def = TrailConfig.CreateDefault();
            AssertEqual("hyprland", def.Easing, "Default Easing");
            AssertTrue(def.AdaptiveDuration, "Default AdaptiveDuration");
            AssertTrue(def.Vsync, "Default Vsync");
            AssertTrue(def.LandingPulse, "Default LandingPulse");
            AssertNear(0.32f, def.LandingPulseOpacity, 0.001f, "Default LandingPulseOpacity");
            AssertNear(0.30f, def.CurveStrength, 0.001f, "Default CurveStrength");

            string customJson = "{\"easing\":\"overshot\",\"adaptiveDuration\":false,\"vsync\":false,\"landingPulse\":false,\"landingPulseOpacity\":0.45,\"curveStrength\":0.5}";
            TrailConfig custom = TrailConfig.LoadFromJson(customJson);
            AssertEqual("overshot", custom.Easing, "Custom Easing");
            AssertTrue(!custom.AdaptiveDuration, "Custom AdaptiveDuration");
            AssertTrue(!custom.Vsync, "Custom Vsync");
            AssertTrue(!custom.LandingPulse, "Custom LandingPulse");
            AssertNear(0.45f, custom.LandingPulseOpacity, 0.001f, "Custom LandingPulseOpacity");
            AssertNear(0.5f, custom.CurveStrength, 0.001f, "Custom CurveStrength");

            string wildJson = "{\"easing\":\"unknown_curve\",\"landingPulseOpacity\":2.5,\"curveStrength\":-0.5}";
            TrailConfig clamped = TrailConfig.LoadFromJson(wildJson);
            AssertEqual("hyprland", clamped.Easing, "Invalid easing falls back to hyprland");
            AssertNear(1.0f, clamped.LandingPulseOpacity, 0.001f, "LandingPulseOpacity clamped to 1");
            AssertNear(0.0f, clamped.CurveStrength, 0.001f, "CurveStrength clamped to 0");
        }

        private static void Test_CubicBezier_HyprlandCurvesEndpointsMonotonicityAndOvershoot()
        {
            AssertNear(0f, TrailAnimator.EvaluateCubicBezier(0f, 0.23f, 1.0f, 0.32f, 1.0f), 0.001f, "t=0");
            AssertNear(1f, TrailAnimator.EvaluateCubicBezier(1f, 0.23f, 1.0f, 0.32f, 1.0f), 0.001f, "t=1");

            float y10 = TrailAnimator.EvaluateCubicBezier(0.10f, 0.23f, 1.0f, 0.32f, 1.0f);
            float y25 = TrailAnimator.EvaluateCubicBezier(0.25f, 0.23f, 1.0f, 0.32f, 1.0f);
            float y75 = TrailAnimator.EvaluateCubicBezier(0.75f, 0.23f, 1.0f, 0.32f, 1.0f);
            AssertTrue(y10 > 0.30f && y10 < 0.45f, "Hyprland easeOutQuint rapid launch at 10%");
            AssertTrue(y25 > 0.70f && y25 < 0.85f, "Hyprland easeOutQuint at 25%");
            AssertTrue(y75 > 0.98f && y75 <= 1.0f, "Hyprland easeOutQuint settled at 75%");

            float overMid = TrailAnimator.EvaluateCubicBezier(0.50f, 0.05f, 0.90f, 0.10f, 1.10f);
            float overEnd = TrailAnimator.EvaluateCubicBezier(1.0f, 0.05f, 0.90f, 0.10f, 1.10f);
            AssertTrue(overMid > 1.005f, "Overshot curve exceeds 1.0 mid-flight");
            AssertNear(1.0f, overEnd, 0.001f, "Overshot curve settles at 1.0");
        }

        private static void Test_Animator_AdaptiveDurationScalesWithDistance()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.DurationMs = 220;
            cfg.AdaptiveDuration = true;

            TrailAnimator shortAnim = new TrailAnimator();
            shortAnim.Start(new PointF2(0f, 0f), new PointF2(120f, 0f), cfg, 0);
            AssertTrue(shortAnim.Sample(180).IsFinished, "Short 120px jump finishes faster than 220ms base duration");

            TrailAnimator longAnim = new TrailAnimator();
            longAnim.Start(new PointF2(0f, 0f), new PointF2(2600f, 0f), cfg, 0);
            AssertTrue(!longAnim.Sample(230).IsFinished, "Long 2600px cross-monitor jump stays active beyond 220ms");
            AssertTrue(longAnim.Sample(320).IsFinished, "Long jump finishes under 320ms cap");

            cfg.AdaptiveDuration = false;
            TrailAnimator fixedAnim = new TrailAnimator();
            fixedAnim.Start(new PointF2(0f, 0f), new PointF2(120f, 0f), cfg, 0);
            AssertTrue(!fixedAnim.Sample(180).IsFinished, "With adaptiveDuration=false, short jump runs full 220ms");
            AssertTrue(fixedAnim.Sample(220).IsFinished, "With adaptiveDuration=false, finishes at exact 220ms");
        }

        private static void Test_Animator_ChainedJumpPreservesMomentumWithCurvedSpine()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.DurationMs = 220;
            cfg.CurveStrength = 0.35f;

            TrailAnimator animator = new TrailAnimator();
            animator.Start(new PointF2(0f, 500f), new PointF2(1000f, 500f), cfg, 0);
            TrailFrame fEarly = animator.Sample(35);
            PointF2 midHead = fEarly.Head;

            // Chain sharply downward while still carrying strong +X momentum
            PointF2 downTarget = new PointF2(midHead.X, 1200f);
            animator.Start(midHead, downTarget, cfg, 35);

            TrailFrame curved = animator.Sample(75);
            AssertTrue(!curved.IsFinished, "Chained curved jump active");
            AssertTrue(curved.Head.X > midHead.X + 8f, "Preserved +X momentum bends trajectory smoothly outward before curving down");
            AssertTrue(curved.TaperedOutline != null && curved.TaperedOutline.Length >= 24, "Curved ribbon has high-resolution outline vertices");
            for (int i = 0; i < curved.TaperedOutline.Length; i++)
            {
                AssertTrue(!float.IsNaN(curved.TaperedOutline[i].X) && !float.IsNaN(curved.TaperedOutline[i].Y), "Curved vertex finite");
            }
        }

        private static void Test_Animator_PerFrameBoundsShrinkAsTailCatchesUp()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.DurationMs = 220;
            cfg.AdaptiveDuration = false;

            TrailAnimator animator = new TrailAnimator();
            animator.Start(new PointF2(0f, 0f), new PointF2(1800f, 1000f), cfg, 0);
            IntRect fullBounds = animator.CurrentBounds;
            long fullArea = (long)fullBounds.Width * (long)fullBounds.Height;

            TrailFrame late = animator.Sample(185);
            AssertTrue(!late.IsFinished, "Active at 84%");
            long lateArea = (long)late.Bounds.Width * (long)late.Bounds.Height;
            AssertTrue(lateArea < fullArea / 4, "Late frame tight dirty bounds should be under 25% of full jump area");

            for (int i = 0; i < late.TaperedOutline.Length; i++)
            {
                PointF2 p = late.TaperedOutline[i];
                AssertTrue(p.X >= late.Bounds.X && p.X <= late.Bounds.X + late.Bounds.Width, "Outline X inside per-frame bounds");
                AssertTrue(p.Y >= late.Bounds.Y && p.Y <= late.Bounds.Y + late.Bounds.Height, "Outline Y inside per-frame bounds");
            }
        }

        private static void Test_Animator_LandingPulseBloomsAndFadesNearArrival()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.DurationMs = 220;
            cfg.AdaptiveDuration = false;
            cfg.HeadRadius = 6.5f;
            cfg.LandingPulse = true;
            cfg.LandingPulseOpacity = 0.35f;

            TrailAnimator animator = new TrailAnimator();
            PointF2 target = new PointF2(1000f, 500f);
            animator.Start(new PointF2(0f, 500f), target, cfg, 0);

            TrailFrame early = animator.Sample(30);
            AssertNear(0f, early.LandingAlpha, 0.001f, "No landing pulse early in flight");

            TrailFrame arrival = animator.Sample(155);
            AssertTrue(arrival.LandingAlpha > 0.05f, "Landing pulse visible on arrival");
            AssertTrue(arrival.LandingRadius > cfg.HeadRadius, "Landing pulse expands beyond headRadius");
            AssertNear(target.X, arrival.LandingCenter.X, 0.01f, "Landing center X");
            AssertNear(target.Y, arrival.LandingCenter.Y, 0.01f, "Landing center Y");

            TrailFrame fadeOut = animator.Sample(210);
            AssertTrue(fadeOut.LandingRadius > arrival.LandingRadius, "Landing pulse keeps expanding");
            AssertTrue(fadeOut.LandingAlpha < arrival.LandingAlpha, "Landing pulse fades smoothly");

            cfg.LandingPulse = false;
            TrailAnimator noPulse = new TrailAnimator();
            noPulse.Start(new PointF2(0f, 500f), target, cfg, 0);
            AssertNear(0f, noPulse.Sample(155).LandingAlpha, 0.001f, "Landing pulse disabled when config false");
        }

        private static void Test_Animator_SoftFadeInAndSmoothFadeOut()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.DurationMs = 220;
            cfg.AdaptiveDuration = false;
            cfg.Opacity = 0.90f;

            TrailAnimator animator = new TrailAnimator();
            animator.Start(new PointF2(0f, 0f), new PointF2(1000f, 0f), cfg, 0);

            TrailFrame f0 = animator.Sample(0);
            TrailFrame fMid = animator.Sample(60);
            TrailFrame fLate = animator.Sample(200);

            AssertTrue(f0.Alpha < cfg.Opacity * 0.5f, "Soft fade-in at t=0 avoids harsh pop");
            AssertNear(cfg.Opacity, fMid.Alpha, 0.02f, "Full opacity mid-flight");
            AssertTrue(fLate.Alpha > 0f && fLate.Alpha < cfg.Opacity * 0.35f, "Smooth fade-out near end");
        }

        private static void Test_Config_SmearStyleAndVisualOptions()
        {
            TrailConfig def = TrailConfig.CreateDefault();
            AssertEqual("smear", def.Style, "Default Style is smear");
            AssertNear(11f, def.CursorWidth, 0.01f, "Default CursorWidth");
            AssertNear(22f, def.CursorHeight, 0.01f, "Default CursorHeight");
            AssertNear(3.0f, def.CornerRadius, 0.01f, "Default CornerRadius");
            AssertNear(1.75f, def.BorderWidth, 0.01f, "Default BorderWidth");

            string json = "{\"style\":\"comet\",\"cursorWidth\":14,\"cursorHeight\":28,\"cornerRadius\":5,\"borderWidth\":2.5,\"pulseColor\":\"#bea3c7\"}";
            TrailConfig parsed = TrailConfig.LoadFromJson(json);
            AssertEqual("comet", parsed.Style, "Style override");
            AssertNear(14f, parsed.CursorWidth, 0.01f, "CursorWidth override");
            AssertNear(28f, parsed.CursorHeight, 0.01f, "CursorHeight override");
            AssertNear(5f, parsed.CornerRadius, 0.01f, "CornerRadius override");
            AssertNear(2.5f, parsed.BorderWidth, 0.01f, "BorderWidth override");
            AssertEqual(Color.FromArgb(0xBE, 0xA3, 0xC7), parsed.PulseColor, "PulseColor override");

            string bad = "{\"style\":\"invalid\",\"cursorWidth\":0,\"cursorHeight\":999,\"borderWidth\":-2}";
            TrailConfig clamped = TrailConfig.LoadFromJson(bad);
            AssertEqual("smear", clamped.Style, "Invalid style falls back to smear");
            AssertTrue(clamped.CursorWidth >= 4f && clamped.CursorWidth <= 60f, "CursorWidth clamped");
            AssertTrue(clamped.CursorHeight >= 4f && clamped.CursorHeight <= 100f, "CursorHeight clamped");
            AssertTrue(clamped.BorderWidth >= 0.5f && clamped.BorderWidth <= 6f, "BorderWidth clamped");
        }

        private static void Test_Smear_ConvexHullDiagonalHasSixVerticesAndNoSelfIntersection()
        {
            PointF2[] hull = TrailAnimator.BuildSmearHull(
                new PointF2(100f, 100f),
                new PointF2(600f, 400f),
                12f,
                24f,
                5f,
                10f);

            AssertTrue(hull != null && hull.Length == 6, "Diagonal block smear convex hull produces clean 6-vertex chamfered hexagon");

            // Verify consistent winding (strictly convex, zero bowtie self-intersection)
            float prevCross = 0f;
            for (int i = 0; i < hull.Length; i++)
            {
                PointF2 a = hull[i];
                PointF2 b = hull[(i + 1) % hull.Length];
                PointF2 c = hull[(i + 2) % hull.Length];
                float cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                AssertTrue(Math.Abs(cross) > 0.01f, "Non-degenerate hull corner");
                if (prevCross != 0f)
                {
                    AssertTrue((cross > 0f) == (prevCross > 0f), "Hull must remain strictly convex with zero self-intersection");
                }
                prevCross = cross;
            }
        }

        private static void Test_Smear_OvershootCappedOnCrossMonitorJump()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.Style = "smear";
            cfg.Easing = "overshot";
            cfg.DurationMs = 280;
            cfg.AdaptiveDuration = false;

            TrailAnimator animator = new TrailAnimator();
            PointF2 target = new PointF2(2600f, 500f);
            animator.Start(new PointF2(0f, 500f), target, cfg, 0);

            float maxX = 0f;
            for (int ms = 0; ms < 280; ms += 10)
            {
                TrailFrame f = animator.Sample(ms);
                if (!f.IsFinished && f.Head.X > maxX)
                    maxX = f.Head.X;
            }

            AssertTrue(maxX > target.X + 4f, "Overshot produces visible tactile overshoot past target");
            AssertTrue(maxX <= target.X + 30f, "Overshoot is physically capped so cross-monitor jumps never fly wildly past target");
        }

        private static void Test_Smear_FrameExposesCursorDimensionsAndContainsHeadBoxInBounds()
        {
            TrailConfig cfg = TrailConfig.CreateDefault();
            cfg.Style = "smear";
            cfg.Easing = "overshot";
            cfg.CursorWidth = 12f;
            cfg.CursorHeight = 24f;
            cfg.GlowSize = 6f;
            cfg.DurationMs = 260;
            cfg.AdaptiveDuration = false;

            TrailAnimator animator = new TrailAnimator();
            animator.Start(new PointF2(200f, 300f), new PointF2(1000f, 650f), cfg, 0);

            TrailFrame mid = animator.Sample(70);
            AssertTrue(!mid.IsFinished, "Mid smear active");
            AssertEqual("smear", mid.Style, "Frame carries smear style");
            AssertNear(12f, mid.CursorWidth, 0.01f, "Frame CursorWidth");
            AssertNear(24f, mid.CursorHeight, 0.01f, "Frame CursorHeight");
            AssertTrue(mid.TaperedOutline != null && mid.TaperedOutline.Length >= 4, "Smear outline present");
            AssertTrue(mid.Head.X - 6f >= mid.Bounds.X && mid.Head.X + 6f <= mid.Bounds.X + mid.Bounds.Width, "Head box X inside frame bounds");
            AssertTrue(mid.Head.Y - 12f >= mid.Bounds.Y && mid.Head.Y + 12f <= mid.Bounds.Y + mid.Bounds.Height, "Head box Y inside frame bounds");
        }

        private static void Test_Config_GlintColorParsesAndFallsBack()
        {
            TrailConfig def = TrailConfig.CreateDefault();
            AssertEqual(Color.FromArgb(0xF8, 0xF2, 0xF5), def.GlintColor, "Default GlintColor");

            TrailConfig parsed = TrailConfig.LoadFromJson("{\"glintColor\":\"#112233\"}");
            AssertEqual(Color.FromArgb(0x11, 0x22, 0x33), parsed.GlintColor, "Parsed GlintColor");

            TrailConfig bad = TrailConfig.LoadFromJson("{\"glintColor\":\"invalid\"}");
            AssertEqual(Color.FromArgb(0xF8, 0xF2, 0xF5), bad.GlintColor, "Fallback GlintColor");
        }

        private static void Test_WezTermPaneJump_ParseResolveAndChain()
        {
            string json = "{\"fromRelX\":120.5,\"fromRelY\":240.0,\"toRelX\":980.25,\"toRelY\":410.5,\"pixelW\":1600,\"pixelH\":900,\"winId\":3,\"seq\":42001}";
            WezTermPaneJumpData parsed;
            AssertTrue(WezTermPaneJumpData.TryParse(json, out parsed), "Valid pane jump JSON parses");
            AssertNear(120.5f, parsed.FromRelX, 0.01f, "FromRelX");
            AssertNear(240.0f, parsed.FromRelY, 0.01f, "FromRelY");
            AssertNear(980.25f, parsed.ToRelX, 0.01f, "ToRelX");
            AssertNear(410.5f, parsed.ToRelY, 0.01f, "ToRelY");
            AssertEqual(3L, parsed.WinId, "WinId");
            AssertEqual(42001L, parsed.Seq, "Seq");

            WezTermPaneJumpData bad;
            AssertTrue(!WezTermPaneJumpData.TryParse("{\"fromRelX\":10}", out bad), "Missing destination rejected");

            FocusContainer win = new FocusContainer("wez-1", "window", 100f, 50f, 1600f, 900f, new IntPtr(1234), "wezterm-gui");
            PointF2 origin = new PointF2(100f, 50f);

            JumpDecision decision;
            PointF2 target;
            AssertTrue(ActionTargetMath.TryResolveWezTermPaneJump(parsed, origin, win, null, 12f, out decision, out target), "Pane jump resolves");
            AssertTrue(decision.ShouldTrigger, "Pane jump triggers");
            AssertNear(220.5f, decision.Start.X, 0.01f, "Start.X");
            AssertNear(290.0f, decision.Start.Y, 0.01f, "Start.Y");
            AssertNear(1080.25f, decision.End.X, 0.01f, "End.X");
            AssertNear(460.5f, decision.End.Y, 0.01f, "End.Y");
            AssertNear(1080.25f, target.X, 0.01f, "Target.X");

            // Chained pane switch starts from live active head
            PointF2 midHead = new PointF2(600f, 350f);
            JumpDecision chained;
            AssertTrue(ActionTargetMath.TryResolveWezTermPaneJump(parsed, origin, win, midHead, 12f, out chained, out target), "Chained pane jump resolves");
            AssertNear(600f, chained.Start.X, 0.01f, "Chained Start.X");
            AssertNear(350f, chained.Start.Y, 0.01f, "Chained Start.Y");

            // Too short jump ignored
            WezTermPaneJumpData tiny = new WezTermPaneJumpData(100f, 100f, 104f, 102f, 1600f, 900f, 3, 42002);
            JumpDecision tinyDecision;
            AssertTrue(!ActionTargetMath.TryResolveWezTermPaneJump(tiny, origin, win, null, 12f, out tinyDecision, out target), "Sub-threshold jump ignored");

            // Deduplication by WinId + Seq even across different mtime ticks
            AssertTrue(ActionTargetMath.IsDuplicateWezTermPaneJump(1000, parsed, 2000, parsed), "Duplicate WinId+Seq rejected");
            AssertTrue(!ActionTargetMath.IsDuplicateWezTermPaneJump(1000, parsed, 2000, tiny), "New seq accepted");
        }

        public static int Main(string[] args)
        {
            Run("Config_Defaults", Test_Config_Defaults);
            Run("Config_ValidJsonOverrides", Test_Config_ValidJsonOverrides);
            Run("Config_MalformedAndOutOfRangeValuesFallbackSafely", Test_Config_MalformedAndOutOfRangeValuesFallbackSafely);
            Run("JumpDetector_KeyboardJumpTriggersFromPreJumpCursor", Test_JumpDetector_KeyboardJumpTriggersFromPreJumpCursor);
            Run("JumpDetector_ManualMouseCrossingBorderDoesNotTrigger", Test_JumpDetector_ManualMouseCrossingBorderDoesNotTrigger);
            Run("JumpDetector_ManualFastMouseNearCenterWithoutTeleportDoesNotTrigger", Test_JumpDetector_ManualFastMouseNearCenterWithoutTeleportDoesNotTrigger);
            Run("JumpDetector_SmallJumpBelowMinDistanceDoesNotTrigger", Test_JumpDetector_SmallJumpBelowMinDistanceDoesNotTrigger);
            Run("JumpDetector_DuplicateAndInvalidContainersIgnored", Test_JumpDetector_DuplicateAndInvalidContainersIgnored);
            Run("JumpDetector_RapidChainedJumpUsesActiveHead", Test_JumpDetector_RapidChainedJumpUsesActiveHead);
            Run("JumpDetector_JumpAlreadyLandedInLastSampleStillRecoversPreJumpOrigin", Test_JumpDetector_JumpAlreadyLandedInLastSampleStillRecoversPreJumpOrigin);
            Run("Animator_HeadLeadsTailAndReachesEnd", Test_Animator_HeadLeadsTailAndReachesEnd);
            Run("Animator_CrossMonitorAndNegativeBounds", Test_Animator_CrossMonitorAndNegativeBounds);
            Run("Animator_ZeroDistanceDoesNotNaNOrCrash", Test_Animator_ZeroDistanceDoesNotNaNOrCrash);
            Run("Animator_ChainedStartReplacesMidFlight", Test_Animator_ChainedStartReplacesMidFlight);
            Run("IpcParser_ValidFocusChangedWindow", Test_IpcParser_ValidFocusChangedWindow);
            Run("IpcParser_ValidFocusChangedWorkspace", Test_IpcParser_ValidFocusChangedWorkspace);
            Run("IpcParser_IgnoresAckAndOtherEvents", Test_IpcParser_IgnoresAckAndOtherEvents);
            Run("IpcParser_MalformedJsonReturnsNullSafely", Test_IpcParser_MalformedJsonReturnsNullSafely);
            Run("Animator_GradientSpanCoversHeadCap", Test_Animator_GradientSpanCoversHeadCap);
            Run("Animator_GetHeadAtComputesLivePositionWithoutPriorSample", Test_Animator_GetHeadAtComputesLivePositionWithoutPriorSample);
            Run("JumpDetector_DelayedSettleDoesNotBurnContainerIdBeforeJumpLands", Test_JumpDetector_DelayedSettleDoesNotBurnContainerIdBeforeJumpLands);
            Run("Config_TryLoadFromFileRejectsMalformedAndNumericEdgeCases", Test_Config_TryLoadFromFileRejectsMalformedAndNumericEdgeCases);
            Run("ActionTarget_WezTermCaretParseAndScreenMapping", Test_ActionTarget_WezTermCaretParseAndScreenMapping);
            Run("ActionTarget_UiaElementSelectionRules", Test_ActionTarget_UiaElementSelectionRules);
            Run("ActionTrailState_TransitionsOutgoingAndChained", Test_ActionTrailState_TransitionsOutgoingAndChained);
            Run("IpcParser_QueryFocusedResponse", Test_IpcParser_QueryFocusedResponse);
            Run("ActionTarget_WezTermScrollbackAndDeduplication", Test_ActionTarget_WezTermScrollbackAndDeduplication);
            Run("ActionTarget_Win32CaretRequiresValidWindowHandle", Test_ActionTarget_Win32CaretRequiresValidWindowHandle);
            Run("Config_NewAnimationOptionsParseAndClamp", Test_Config_NewAnimationOptionsParseAndClamp);
            Run("CubicBezier_HyprlandCurvesEndpointsMonotonicityAndOvershoot", Test_CubicBezier_HyprlandCurvesEndpointsMonotonicityAndOvershoot);
            Run("Animator_AdaptiveDurationScalesWithDistance", Test_Animator_AdaptiveDurationScalesWithDistance);
            Run("Animator_ChainedJumpPreservesMomentumWithCurvedSpine", Test_Animator_ChainedJumpPreservesMomentumWithCurvedSpine);
            Run("Animator_PerFrameBoundsShrinkAsTailCatchesUp", Test_Animator_PerFrameBoundsShrinkAsTailCatchesUp);
            Run("Animator_LandingPulseBloomsAndFadesNearArrival", Test_Animator_LandingPulseBloomsAndFadesNearArrival);
            Run("Animator_SoftFadeInAndSmoothFadeOut", Test_Animator_SoftFadeInAndSmoothFadeOut);
            Run("Config_SmearStyleAndVisualOptions", Test_Config_SmearStyleAndVisualOptions);
            Run("Smear_ConvexHullDiagonalHasSixVerticesAndNoSelfIntersection", Test_Smear_ConvexHullDiagonalHasSixVerticesAndNoSelfIntersection);
            Run("Smear_OvershootCappedOnCrossMonitorJump", Test_Smear_OvershootCappedOnCrossMonitorJump);
            Run("Smear_FrameExposesCursorDimensionsAndContainsHeadBoxInBounds", Test_Smear_FrameExposesCursorDimensionsAndContainsHeadBoxInBounds);
            Run("Config_GlintColorParsesAndFallsBack", Test_Config_GlintColorParsesAndFallsBack);
            Run("WezTermPaneJump_ParseResolveAndChain", Test_WezTermPaneJump_ParseResolveAndChain);

            Console.WriteLine(string.Format("\nResults: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
