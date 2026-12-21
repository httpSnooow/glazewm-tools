# `glazewm-window-animations` Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build `glazewm-window-animations`, a zero-dependency native Windows IPC daemon + `<5 ms` C trigger in `glazewm-tools` that delivers Hyprland-style Cubic Bézier window move/swap animations for stock GlazeWM v3.

**Architecture:** A `<5 ms` pure-Win32 C trigger (`send.c`) posts `WM_APP+1` to a resident C# `.NET Framework 4.x` daemon. Before forwarding `move --direction <dir>` over GlazeWM's WebSocket IPC, the daemon captures visible tiled windows via `BitBlt` from the virtual screen DC (~2–4 ms), covers them with non-topmost pooled `WS_POPUP` sprites (Win11 rounded corners, native DWM transitions disabled), hides real windows via reversible `WS_EX_LAYERED` `LWA_ALPHA = 0` (never firing `EVENT_OBJECT_CLOAKED`), and animates moved sprites in atomic `BeginDeferWindowPos` batches paced by `DwmFlush()` VSync with Cubic Bézier easing, mid-flight re-targeting, an external-event abort watcher (`WM_APP+2`), and a crash-recovery journal.

**Tech Stack:** C# 5 (`.NET Framework 4.x` `csc.exe`, zero external dependencies), Win32/GDI/DWM P/Invoke (`user32.dll`, `gdi32.dll`, `dwmapi.dll`, `winmm.dll`), `System.Net.WebSockets.ClientWebSocket`, `System.Web.Script.Serialization.JavaScriptSerializer`, Pure Win32 C (`gcc.exe` / `cl.exe`) for `send.c`.

**Spec:** [2026-12-21-window-animations-design.md](file:///C:/Users/forro/glazewm-tools/docs/superpowers/specs/2026-12-21-window-animations-design.md)

## Global Constraints

- **Platform:** Windows 10/11 x64, Per-Monitor DPI Awareness v2, documented Win32 APIs only (no `IApplicationView::SetCloak`, no undocumented COM vtables).
- **Toolchain & Language Level:** Compiles with `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (strict C# 5 syntax: no `?.`, no `$""`, no expression-bodied members, no `nameof`, no `out var`) + optional `gcc.exe` / `cl.exe` for `send.c`.
- **Zero Runtime Dependencies:** Only built-in .NET Framework 4.x assemblies (`System.dll`, `System.Core.dll`, `System.Drawing.dll`, `System.Web.Extensions.dll`, `System.Windows.Forms.dll`).
- **Namespace & Naming:** Namespace `GlazeWindowAnimations`; daemon binary `glazewm-window-animations.exe`; native sender `glazewm-window-animations-send.exe`; IPC message window title `"GlazeWMWindowAnimations_IPC_Window"`; single-instance mutex `"Local\\GlazeWMWindowAnimations_SingleInstance"`.
- **GlazeWM Safety:** Never cloak managed windows; never leave a window stuck at `alpha = 0`; sprites must remain non-topmost so Zebar, `focus-trail`, and always-on-top overlays are never covered.
- **Test Runner:** Self-contained `tests\RunTests.cs` compiled and executed by `window-animations\build.ps1 -Test`, returning exit code `0` on full pass and `1` on any failure.

## Review Focus

- **UpdateLayeredWindow windows (`WS_EX_LAYERED` without `LWA`):** Must be detected when `GetLayeredWindowAttributes` returns `false` and skipped cleanly without calling `SetLayeredWindowAttributes` (pinned in Task 5).
- **Corrupted/truncated crash-recovery journal in `%TEMP%`:** Malformed lines from a hard crash must be skipped without throwing while valid entries still restore and the journal file is deleted (pinned in Task 5).
- **Back-and-forth rapid spam (`left` then `right` mid-flight):** Even though the final `targetRect` equals the original pre-move rect, the window's `currentRect` is mid-slide so Manhattan delta from `currentRect` exceeds threshold and it must animate smoothly back (pinned in Task 4).
- **Negative multi-monitor coordinates (monitor left/above primary, e.g., `x = -1920`):** `RectLerp` rounding, floating-window overlap checks, and cross-monitor edge detection must behave identically with negative coordinates (pinned in Tasks 2 and 4).
- **Malformed/extreme `config.json` (`durationMs <= 0`, `bezier` X out of `[0,1]`, corrupt JSON):** Must fall back or clamp cleanly without `NaN`, division-by-zero, or unhandled exceptions (pinned in Task 1).

---

### Task 1: Project Scaffolding, Build Script, `Config.cs` & CLI Parsing

**Files:**
- Create: `C:\Users\forro\glazewm-tools\window-animations\build.ps1`
- Create: `C:\Users\forro\glazewm-tools\window-animations\config.json`
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\Config.cs`
- Create: `C:\Users\forro\glazewm-tools\window-animations\tests\RunTests.cs`

**Interfaces:**
- Consumes: None.
- Produces:
  - `public enum MoveDirection { Left = 1, Right = 2, Up = 3, Down = 4 }`
  - `public enum StretchMode { Halftone = 0, Fast = 1 }`
  - `public sealed class AnimationConfig` with properties `DurationMs` (int, default `180`, clamped `[40, 1000]`), `BezierX1` (`0.05`), `BezierY1` (`0.9`), `BezierX2` (`0.1`), `BezierY2` (`1.05`) (X clamped `[0.0, 1.0]`, Y clamped `[-1.0, 2.0]`), `TriggerThresholdPx` (`10`, clamped `[0, 200]`), `RoundedCorners` (`true`), `UseVsync` (`true`), `FallbackFps` (`144`, clamped `[30, 360]`), `HandoffDelayFrames` (`2`, clamped `[0, 10]`), `StretchMode` (`StretchMode.Halftone`), `FocusedOnTop` (`true`), `IpcUri` (`"ws://127.0.0.1:6123"`), `SkipProcesses` (`HashSet<string>` case-insensitive).
  - `public static AnimationConfig AnimationConfig.CreateDefault()`
  - `public static AnimationConfig AnimationConfig.LoadFromJson(string json)`
  - `public static AnimationConfig AnimationConfig.LoadFromFile(string path)`
  - `public sealed class CliOptions` with `DaemonMode`, `DemoMode`, `StopMode`, `RestoreMode`, `Direction` (`MoveDirection?`), `ConfigPath`, `IpcUriOverride`, and `public static CliOptions ParseArgs(string[] args, string defaultConfigPath)` plus `public static bool TryParseDirection(string value, out MoveDirection direction)` and `public static string DirectionToCliArg(MoveDirection direction)`.

- [ ] **Step 1: Create `window-animations/build.ps1` and `window-animations/config.json`**

Mirror `smart-focus/build.ps1` with references `System.dll`, `System.Core.dll`, `System.Drawing.dll`, `System.Web.Extensions.dll`, `System.Windows.Forms.dll`.
- `-Test` compiles all `src\*.cs` except `Program.cs` together with `tests\RunTests.cs` to `tests\RunTests.exe` and runs it.
- Default mode compiles all `src\*.cs` to `glazewm-window-animations.exe` (`/target:winexe /optimize+`) and compiles `src\send.c` to `glazewm-window-animations-send.exe` via `gcc` (`-O2 -s -mwindows -municode -luser32 -lkernel32`) or `cl` when present.
- `config.json` contains the exact defaults from Spec Section 7.

- [ ] **Step 2: Write the failing unit tests in `window-animations/tests/RunTests.cs`**

Include harness (`Run`, `AssertTrue`, `AssertEqual`, `AssertNear`, exit code `1` on `_failed > 0`) and tests:
```csharp
Run("Config_Defaults_MatchSpec", () => {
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

Run("Config_PartialJsonAndClamping_HandlesExtremesAndMalformed", () => {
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

Run("CliOptions_ParsesModesAndDirections", () => {
    CliOptions dir = CliOptions.ParseArgs(new[] { "right", "--uri", "ws://127.0.0.1:7000" }, "c.json");
    AssertEqual(false, dir.DaemonMode, "dir disables daemon");
    AssertEqual(MoveDirection.Right, dir.Direction.Value, "direction right");
    AssertEqual("ws://127.0.0.1:7000", dir.IpcUriOverride, "uri override");

    CliOptions demo = CliOptions.ParseArgs(new[] { "--demo", "--config", "custom.json" }, "c.json");
    AssertEqual(true, demo.DemoMode, "demo");
    AssertEqual("custom.json", demo.ConfigPath, "config path");

    CliOptions stop = CliOptions.ParseArgs(new[] { "--stop" }, "c.json");
    AssertEqual(true, stop.StopMode, "stop");

    CliOptions restore = CliOptions.ParseArgs(new[] { "--restore" }, "c.json");
    AssertEqual(true, restore.RestoreMode, "restore");
});
```

- [ ] **Step 3: Run test to verify it fails**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: FAIL with compile error (`AnimationConfig` / `CliOptions` not found).

- [ ] **Step 4: Implement `window-animations/src/Config.cs`**

Implement `MoveDirection`, `StretchMode`, `AnimationConfig`, and `CliOptions` using `JavaScriptSerializer` with defensive type conversion (`CultureInfo.InvariantCulture`) and clamping.

- [ ] **Step 5: Run tests and verify pass**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: PASS (3/3 tests).

- [ ] **Step 6: Commit**

```bash
git -C C:\Users\forro\glazewm-tools add window-animations/build.ps1 window-animations/config.json window-animations/src/Config.cs window-animations/tests/RunTests.cs
git -C C:\Users\forro\glazewm-tools commit -m "feat(window-animations): scaffold tool, config loader, and CLI parser"
```

---

### Task 2: Animation Math & Cubic Bézier Solver (`AnimationMath.cs`)

**Files:**
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\AnimationMath.cs`
- Modify: `C:\Users\forro\glazewm-tools\window-animations\tests\RunTests.cs`

**Interfaces:**
- Consumes: None.
- Produces:
  - `public struct IntRect` (`X`, `Y`, `Width`, `Height`, `Right`, `Bottom`, `CenterX`, `CenterY`, `IsEmpty`, `IntersectsWith(IntRect other)`, `Equals(IntRect other)`)
  - `public static class AnimationMath`:
    - `public static double EvaluateCubicBezier(double x1, double y1, double x2, double y2, double x)` (clamps `x` to `[0, 1]`; `x <= 0 -> 0`, `x >= 1 -> 1`; solves `B_x(u) = x` via Newton-Raphson (8 iterations) with bisection fallback (20 iterations) for zero-slope edge cases, then returns `B_y(u)`).
    - `public static IntRect LerpRect(IntRect start, IntRect target, double easedProgress)` (uses `Math.Round(..., MidpointRounding.AwayFromZero)` for X/Y/W/H and clamps `Width >= 1`, `Height >= 1`).
    - `public static int ManhattanDelta(IntRect a, IntRect b)` (`|a.X-b.X| + |a.Y-b.Y| + |a.Width-b.Width| + |a.Height-b.Height|`).

- [ ] **Step 1: Add failing unit tests to `window-animations/tests/RunTests.cs`**

```csharp
Run("CubicBezier_EndpointsAndLinear", () => {
    AssertNear(0.0, AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 0.0), 1e-6, "t=0");
    AssertNear(1.0, AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 1.0), 1e-6, "t=1");
    AssertNear(0.5, AnimationMath.EvaluateCubicBezier(0.0, 0.0, 1.0, 1.0, 0.5), 1e-4, "linear mid");
});

Run("CubicBezier_HyprlandOvershoot_ExceedsOneAndSettles", () => {
    double early = AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 0.25);
    double peak = AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 0.65);
    double end = AnimationMath.EvaluateCubicBezier(0.05, 0.9, 0.1, 1.05, 1.0);
    AssertTrue(early > 0.70, "fast initial acceleration");
    AssertTrue(peak > 1.005, "subtle overshoot above 1.0");
    AssertNear(1.0, end, 1e-6, "settles at 1.0");
});

Run("LerpRect_NegativeMultiMonitorAndOvershoot", () => {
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

Run("IntRect_IntersectsAndManhattanDelta", () => {
    IntRect a = new IntRect(-1000, 100, 500, 500);
    IntRect b = new IntRect(-600, 200, 300, 300);
    IntRect c = new IntRect(-500, 100, 300, 300);
    AssertTrue(a.IntersectsWith(b), "overlapping negative rects");
    AssertTrue(!a.IntersectsWith(c), "touching edge is not overlap");
    AssertEqual(400 + 100 + 200 + 200, AnimationMath.ManhattanDelta(a, b), "manhattan");
});
```

- [ ] **Step 2: Run test to verify it fails**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: FAIL (`AnimationMath` / `IntRect` not found).

- [ ] **Step 3: Implement `window-animations/src/AnimationMath.cs`**

Implement `IntRect` and `AnimationMath` with exact Horner cubic Bézier evaluation (`sampleCurveX`, `sampleCurveY`, `sampleCurveDerivativeX`, Newton-Raphson + bisection solver).

- [ ] **Step 4: Run tests and verify pass**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git -C C:\Users\forro\glazewm-tools add window-animations/src/AnimationMath.cs window-animations/tests/RunTests.cs
git -C C:\Users\forro\glazewm-tools commit -m "feat(window-animations): add IntRect and Hyprland Cubic Bezier solver"
```

---

### Task 3: GlazeWM Monitor/Window Tree Models & JSON Parser (`GlazeModels.cs`)

**Files:**
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\GlazeModels.cs`
- Modify: `C:\Users\forro\glazewm-tools\window-animations\tests\RunTests.cs`

**Interfaces:**
- Consumes: `IntRect` (Task 2).
- Produces:
  - `public sealed class WindowNode` (`Id`, `Handle` (`IntPtr`), `ProcessName`, `StateType`, `DisplayState`, `HasFocus`, `Bounds` (`IntRect`), `IsTiling`, `IsFloating`, `IsMinimized`, `IsShown`)
  - `public sealed class WorkspaceNode` (`Id`, `Name`, `HasFocus`, `IsDisplayed`, `Windows` (`List<WindowNode>`), `FindFocusedWindow()`)
  - `public sealed class MonitorNode` (`Id`, `HasFocus`, `Bounds` (`IntRect`), `Workspaces` (`List<WorkspaceNode>`), `FindDisplayedWorkspace()`)
  - `public sealed class GlazeTree` (`Monitors` (`List<MonitorNode>`), `FindFocusedMonitor()`, `FindWindowByHandle(IntPtr hwnd)`, `FindWindowById(string id)`)
  - `public static class GlazeMonitorsParser` with `public static GlazeTree Parse(string json)` (handles nested split containers recursively via `"children"`, parses `"handle"` as 64-bit signed integer → `new IntPtr(val)`, `"processName"`, `"state.type"`, `"displayState"`, `"hasFocus"`, `"x"`, `"y"`, `"width"`, `"height"`).

- [ ] **Step 1: Add failing unit tests to `window-animations/tests/RunTests.cs`**

Test parsing realistic `query monitors` JSON containing:
- Two monitors (`DISPLAY1` at `(0,0,1920,1200)` and `DISPLAY2` at `(1920,0,1920,1080)`).
- Nested `split` container holding two `tiling` windows (`handle: 459666`, `handle: 512000`), a `floating` window, and a `minimized` window.
- Verify `FindFocusedMonitor()`, `FindDisplayedWorkspace()`, `Handle == new IntPtr(459666)`, `ProcessName`, `Bounds`, `IsTiling`, `IsFloating`, `IsShown`.
- Test malformed/empty JSON returns an empty `GlazeTree` (never throws).

- [ ] **Step 2: Run test to verify it fails**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: FAIL (`GlazeMonitorsParser` not found).

- [ ] **Step 3: Implement `window-animations/src/GlazeModels.cs`**

Follow `smart-focus/src/SmartFocusModels.cs` JSON traversal pattern (`JavaScriptSerializer` + recursive `"children"` collection under each workspace), adding `Handle` (`long` → `IntPtr`) and `ProcessName`.

- [ ] **Step 4: Run tests and verify pass**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git -C C:\Users\forro\glazewm-tools add window-animations/src/GlazeModels.cs window-animations/tests/RunTests.cs
git -C C:\Users\forro\glazewm-tools commit -m "feat(window-animations): add GlazeWM monitors tree models and JSON parser"
```

---

### Task 4: Pure Animation Planner & Mid-Flight Re-Target Logic (`AnimationPlanner.cs`)

**Files:**
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\AnimationPlanner.cs`
- Modify: `C:\Users\forro\glazewm-tools\window-animations\tests\RunTests.cs`

**Interfaces:**
- Consumes: `MoveDirection`, `AnimationConfig` (Task 1); `IntRect`, `AnimationMath` (Task 2); `GlazeTree`, `MonitorNode`, `WorkspaceNode`, `WindowNode` (Task 3).
- Produces:
  - `public sealed class CaptureScope` (`ShouldBypass`, `BypassReason`, `FocusedWindowId`, `Candidates` (`List<WindowNode>`))
  - `public sealed class ActiveWindowAnimation` (`WindowId`, `Handle`, `StartRect`, `TargetRect`, `StartTimeMs`, `IsFocused`, `EvaluateRect(long nowMs, AnimationConfig config)`)
  - `public sealed class DiffPlan` (`Animations` (`List<ActiveWindowAnimation>`, ordered back-to-front so focused window is last/topmost when `FocusedOnTop == true`), `UnchangedHandles` (`List<IntPtr>`))
  - `public static class AnimationPlanner`:
    - `public static CaptureScope SelectCaptureScope(GlazeTree preTree, MoveDirection direction, AnimationConfig config)`
      - Bypasses if no focused monitor/workspace/window, focused window not `IsTiling`, or any visible `IsFloating` window on an included workspace intersects any candidate tiled window's rect.
      - Includes all visible `IsTiling` (`IsShown && !IsMinimized`) windows not in `config.SkipProcesses` on the focused monitor's displayed workspace.
      - Checks cross-monitor edge: if no other tiled sibling on the focused workspace lies further in `direction` than the focused window AND an adjacent monitor exists in `direction` (works for positive and negative monitor coordinates), also includes that adjacent monitor's displayed workspace candidates (checking floating occlusion there too).
    - `public static DiffPlan BuildDiffPlan(List<WindowNode> candidates, Dictionary<IntPtr, IntRect> preVisualRects, Dictionary<IntPtr, ActiveWindowAnimation> existingMidFlight, GlazeTree postTree, long nowMs, AnimationConfig config)`
      - For each candidate handle: looks up post rect in `postTree` (if missing/not shown, puts handle in `UnchangedHandles`).
      - Determines effective start rect: if present in `existingMidFlight`, uses `existing.EvaluateRect(nowMs, config)` (mid-flight re-target!); otherwise uses `preVisualRects[hwnd]` (or candidate's GlazeWM bounds).
      - Computes `ManhattanDelta(startRect, targetRect)`. If `delta <= config.TriggerThresholdPx` AND handle is not already mid-flight, adds to `UnchangedHandles`; else creates `ActiveWindowAnimation` with `IsFocused = postWin.HasFocus`.
      - Also preserves any handle in `existingMidFlight` that was not in `candidates` (e.g. second monitor from earlier trigger) by diffing against `postTree`.
      - Orders `Animations` so non-focused windows come first and `IsFocused == true` comes last (highest Z-order in normal band when `config.FocusedOnTop == true`).

- [ ] **Step 1: Add failing unit tests to `window-animations/tests/RunTests.cs`**

Cover all planner behaviors + Review Focus items:
1. `Planner_BypassesWhenFloatingWindowOverlapsTiled` (floating window overlaps tiled pane → `ShouldBypass == true`; floating window on *other* non-edge monitor does NOT cause bypass).
2. `Planner_CrossMonitorEdge_IncludesAdjacentMonitor_IncludingNegativeCoords` (focused window on right edge of `(-1920, 0, 1920, 1080)` moving `Right` toward `(0, 0, 1920, 1200)` includes both monitors; moving `Right` when a sibling exists to the right includes only focused monitor).
3. `Planner_DiffPlan_FiltersThresholdAndOrdersFocusedLast` (two windows swap, third unchanged within 10 px → third in `UnchangedHandles`, two in `Animations` with `IsFocused` last).
4. `Planner_MidFlightRetarget_BackAndForthAnimatesFromCurrentRect` (Review Focus #3: window animating from `x=0` to `x=960` is at `x=600` mid-flight when user reverses back to `x=0` → `StartRect.X == 600`, `TargetRect.X == 0`, NOT dropped as no-op!).
5. `Planner_SkipProcesses_ExcludesConfiguredApp`.

- [ ] **Step 2: Run test to verify it fails**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: FAIL (`AnimationPlanner` not found).

- [ ] **Step 3: Implement `window-animations/src/AnimationPlanner.cs`**

Implement `CaptureScope`, `ActiveWindowAnimation`, `DiffPlan`, and `AnimationPlanner` with pure deterministic logic (no Win32 calls).

- [ ] **Step 4: Run tests and verify pass**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git -C C:\Users\forro\glazewm-tools add window-animations/src/AnimationPlanner.cs window-animations/tests/RunTests.cs
git -C C:\Users\forro\glazewm-tools commit -m "feat(window-animations): add pure animation planner and mid-flight retargeting"
```

---

### Task 5: Reversible `WindowHider` & Crash-Recovery Journal (`WindowHider.cs`)

**Files:**
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\WindowHider.cs`
- Modify: `C:\Users\forro\glazewm-tools\window-animations\tests\RunTests.cs`

**Interfaces:**
- Consumes: None.
- Produces:
  - `public sealed class HiddenWindowSnapshot` (`Handle`, `HadLayeredStyle`, `OriginalExStyle`, `HadLwa`, `OriginalColorKey`, `OriginalAlpha`, `OriginalLwaFlags`)
  - `public interface IWindowStyleBackend` (`IsWindow`, `IsWindowCloaked`, `GetExStyle`, `SetExStyle`, `TryGetLayeredAttributes`, `TrySetLayeredAttributes`)
  - `public sealed class Win32WindowStyleBackend : IWindowStyleBackend` (P/Invoke to `user32.dll` `GetWindowLongPtr`/`SetWindowLongPtr`, `GetLayeredWindowAttributes`, `SetLayeredWindowAttributes`, `IsWindow`, and `dwmapi.dll` `DwmGetWindowAttribute(DWMWA_CLOAKED = 14)`).
  - `public sealed class WindowHider : IDisposable`:
    - `public WindowHider(IWindowStyleBackend backend, string journalPath)`
    - `public static string DefaultJournalPath` (`Path.Combine(Path.GetTempPath(), "glazewm-window-animations-active.txt")`)
    - `public bool TryHide(IntPtr hwnd)` — skips if already tracked (returns `true`), skips if `!IsWindow` or `IsWindowCloaked`, skips if `HadLayeredStyle && !TryGetLayeredAttributes` (Review Focus #1: `UpdateLayeredWindow` window!), adds `WS_EX_LAYERED` if needed, calls `TrySetLayeredAttributes(hwnd, 0, 0, LWA_ALPHA)`, rolls back `ExStyle` on failure (UIPI), records snapshot, persists journal.
    - `public void ReassertHidden()` — re-applies `LWA_ALPHA = 0` on tracked handles (guards against GlazeWM `window_effects.transparency` resetting alpha during `move`).
    - `public void Restore(IntPtr hwnd)` — restores single window's exact original `LWA` attributes and strips `WS_EX_LAYERED` only if `!HadLayeredStyle`, removes from tracking, updates/deletes journal.
    - `public void RestoreAll()` — restores all tracked handles safely and deletes journal file.
    - `public int RecoverFromJournal()` — reads journal file line-by-line (`hwnd|hadLayered|origExStyle|hadLwa|crKey|alpha|lwaFlags`), skips corrupted/truncated lines (Review Focus #2), restores valid `IsWindow` handles, deletes journal file, returns count restored.
    - `public int HiddenCount`

- [ ] **Step 1: Add failing unit tests to `window-animations/tests/RunTests.cs`**

Use a fake `IWindowStyleBackend` in `RunTests.cs` to test:
1. `WindowHider_NormalWindow_AddsLayeredSetsAlphaZeroAndStripsOnRestore` (verifies `ExStyle` restored verbatim without lingering `WS_EX_LAYERED`, `LWA` restored to 255 before strip).
2. `WindowHider_ExistingLwaWindow_PreservesLayeredAndOriginalAlpha` (e.g., window with `WS_EX_LAYERED` + `alpha=200` restores to `alpha=200` and keeps `WS_EX_LAYERED`).
3. `WindowHider_UpdateLayeredWindow_IsSkippedWithoutMutation` (Review Focus #1: `WS_EX_LAYERED` set, `TryGetLayeredAttributes` returns `false` → `TryHide` returns `false`, zero `SetExStyle`/`TrySetLayeredAttributes` calls).
4. `WindowHider_UipiFailure_RollsBackAndDoesNotTrack` (`TrySetLayeredAttributes` returns `false` → `ExStyle` rolled back, `HiddenCount == 0`).
5. `WindowHider_JournalRecovery_RestoresValidAndSkipsCorruptLines` (Review Focus #2: temp file containing 1 valid line + 1 truncated garbage line + 1 closed HWND → restores valid HWND, ignores garbage without throwing, deletes journal file).

- [ ] **Step 2: Run test to verify it fails**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: FAIL (`WindowHider` not found).

- [ ] **Step 3: Implement `window-animations/src/WindowHider.cs`**

Implement `HiddenWindowSnapshot`, `IWindowStyleBackend`, `Win32WindowStyleBackend`, and `WindowHider`. Ensure `SetWindowLongPtr` works cleanly on 64-bit (`SetWindowLongPtrW` on x64).

- [ ] **Step 4: Run tests and verify pass**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git -C C:\Users\forro\glazewm-tools add window-animations/src/WindowHider.cs window-animations/tests/RunTests.cs
git -C C:\Users\forro\glazewm-tools commit -m "feat(window-animations): add reversible WindowHider with crash-recovery journal"
```

---

### Task 6: Virtual-Screen `BitBlt` Capture & Pooled Non-Topmost `SpritePool` (`ScreenCapture.cs`, `SpritePool.cs`)

**Files:**
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\ScreenCapture.cs`
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\SpritePool.cs`

**Interfaces:**
- Consumes: `StretchMode` (Task 1), `IntRect` (Task 2).
- Produces:
  - `public sealed class CapturedSpriteBitmap : IDisposable` (`HBitmap` (`IntPtr`), `Width`, `Height`, `VisualRect` (`IntRect`))
  - `public static class ScreenCapture`:
    - `public static IntRect GetVisualRect(IntPtr hwnd, IntRect fallback)` (calls `DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS = 9, ...)` with fallback).
    - `public static Dictionary<IntPtr, CapturedSpriteBitmap> CaptureWindows(List<KeyValuePair<IntPtr, IntRect>> targets)` (single `GetDC(IntPtr.Zero)` acquisition; `CreateCompatibleDC` + `CreateCompatibleBitmap` + `BitBlt(..., SRCCOPY)` per rect; returns dictionary of owned bitmaps).
    - `public static CapturedSpriteBitmap CreateSyntheticCard(IntRect rect, Color bg, Color accent, string label)` (for `--demo` mode!).
  - `public sealed class SpriteWindow : NativeWindow, IDisposable`:
    - Non-topmost `WS_POPUP` with `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT` (NO `WS_EX_TOPMOST`).
    - Sets `DWMWA_TRANSITIONS_FORCEDISABLED = 3` (`1`) on creation, and `DWMWA_WINDOW_CORNER_PREFERENCE = 33` (`DWMWCP_ROUND = 2` or `DWMWCP_DONOTROUND = 1`) based on `roundedCorners`.
    - Handles `WM_MOUSEACTIVATE` (`MA_NOACTIVATE`), `WM_NCHITTEST` (`HTTRANSPARENT`), `WM_ERASEBKGND` (`1`), and `WM_PAINT` (`BitBlt` when client size == bitmap size, else `StretchBlt` with `HALFTONE` + `SetBrushOrgEx` or `COLORONCOLOR`).
    - Methods: `AttachBitmap(CapturedSpriteBitmap bmp, StretchMode mode, bool roundedCorners)`, `ReleaseBitmap()`, `Hide()`, properties `CurrentRect`, `IsVisible`, `Hwnd`.
  - `public sealed class SpritePool : IDisposable`:
    - Lazily allocates and reuses up to 16 `SpriteWindow` instances.
    - `public SpriteWindow Acquire()`
    - `public void ReleaseAll()` (hides all sprites and disposes attached `HBITMAP`s).
    - `public static void CommitBatch(List<KeyValuePair<SpriteWindow, IntRect>> orderedBackToFront)` — executes a single `BeginDeferWindowPos` / `DeferWindowPos` / `EndDeferWindowPos` batch in normal Z-order (placing the last item at `HWND_TOP` and each preceding item directly behind the one above it, passing `SWP_NOSIZE` whenever `Width`/`Height` didn't change and `SWP_NOACTIVATE | SWP_SHOWWINDOW`).

- [ ] **Step 1: Implement `window-animations/src/ScreenCapture.cs`**

Implement `CapturedSpriteBitmap` and `ScreenCapture` with strict GDI handle cleanup (`SelectObject` restore, `DeleteDC`, `ReleaseDC`, `DeleteObject`).

- [ ] **Step 2: Implement `window-animations/src/SpritePool.cs`**

Implement `SpriteWindow` and `SpritePool` with `CommitBatch` (ordering topmost-of-batch at `HWND_TOP`, then chaining `hwndInsertAfter = prevSprite.Hwnd` downward so the focused sprite always stays strictly above displaced siblings and below all `HWND_TOPMOST` windows like Zebar and `focus-trail`).

- [ ] **Step 3: Verify compilation + unit tests pass**

Run: `powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test`
Expected: PASS (compiles cleanly under `csc.exe` with zero errors/warnings).

- [ ] **Step 4: Commit**

```bash
git -C C:\Users\forro\glazewm-tools add window-animations/src/ScreenCapture.cs window-animations/src/SpritePool.cs
git -C C:\Users\forro\glazewm-tools commit -m "feat(window-animations): add virtual-screen BitBlt capture and non-topmost SpritePool"
```

---

### Task 7: WebSocket `IpcClient`, `EventAbortWatcher`, `AnimationEngine`, `Program.cs` & Native Trigger (`send.c`)

**Files:**
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\IpcClient.cs`
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\EventAbortWatcher.cs`
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\AnimationEngine.cs`
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\Program.cs`
- Create: `C:\Users\forro\glazewm-tools\window-animations\src\send.c`

**Interfaces:**
- Consumes: All modules from Tasks 1–6.
- Produces:
  - `GlazeIpcClient` (`WarmConnectAsync`, `QueryMonitorsAsync`, `SendCommandAsync`, `Dispose`) — mirrors `smart-focus/src/IpcClient.cs` with warm socket + retry-once reconnect + 1500 ms per-call timeout.
  - `EventAbortWatcher` — background task maintaining a passive WebSocket subscribed to `sub -e workspace_activated window_unmanaged`, posting `WM_APP + 2` (`WM_ABORT_ANIMATION`) to the daemon `HWND_MESSAGE` when an abort event arrives while `Volatile.Read(ref _isAnimating) == 1`. Auto-reconnects with exponential backoff on disconnect.
  - `AnimationEngine` — owns `SpritePool`, `WindowHider`, `GlazeIpcClient`, active animation dictionary, and runs the full trigger → capture → show sprites → hide real windows → IPC `move --direction` → diff → `DwmFlush()` VSync animation loop (pumping `PeekMessage` so `WM_APP + 1` re-targets mid-flight and `WM_APP + 2` aborts immediately) → reveal + `handoffDelayFrames` VSync guard → hide sprites. Includes hard deadline watchdog (`durationMs + 500 ms`) and `RunDemo(AnimationConfig)` showcasing two synthetic cards swapping & resizing with the active `config.json` Bézier curve.
  - `Program.cs` — Per-Monitor DPI v2 (`SetProcessDpiAwarenessContext(-4)`), `timeBeginPeriod(1)`, single-instance mutex (`Local\GlazeWMWindowAnimations_SingleInstance`), startup `WindowHider.RecoverFromJournal()`, CLI dispatch (`--daemon`, `--demo`, `--stop`, `--restore`, `<direction>`), `HWND_MESSAGE` window `"GlazeWMWindowAnimations_IPC_Window"` handling `WM_APP + 1`, `WM_APP + 2`, `WM_CLOSE`, `WM_ENDSESSION`, plus `AppDomain.CurrentDomain.ProcessExit` restore hook.
  - `send.c` — pure-Win32 GUI stub (`wWinMain`, `<5 ms`) parsing `left|right|up|down`, finding `HWND_MESSAGE` `"GlazeWMWindowAnimations_IPC_Window"`, posting `WM_APP + 1` with `wParam = 1..4`, falling back to launching `glazewm-window-animations.exe <direction>` if daemon is absent.

- [ ] **Step 1: Implement `IpcClient.cs` and `EventAbortWatcher.cs`**

Follow `smart-focus/src/IpcClient.cs` for `GlazeIpcClient`. In `EventAbortWatcher.cs`, subscribe to `sub -e workspace_activated window_unmanaged` and only post `WM_APP + 2` when the payload contains `"event_subscription"` and `"workspace_activated"` or `"window_unmanaged"` while `IsAnimationActive` is true.

- [ ] **Step 2: Implement `AnimationEngine.cs`**

Wire `AnimationPlanner`, `ScreenCapture`, `SpritePool`, `WindowHider`, `GlazeIpcClient`, `DwmFlush()` VSync pacing, mid-flight re-target queuing (draining `WM_APP + 1` via `PeekMessage` between frames), external abort (`WM_APP + 2`), watchdog deadline, and `RunDemo`.

- [ ] **Step 3: Implement `Program.cs` and `send.c`**

Wire CLI modes (`--daemon`, `--demo`, `--stop`, `--restore`, direct `<direction>`), `HWND_MESSAGE` window, `ProcessExit` safety restore, and native C sender (`send.c`).

- [ ] **Step 4: Build both executables and run unit tests**

Run:
```powershell
powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -Test
powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\window-animations\build.ps1 -RequireNativeSender
```
Expected:
- All unit tests PASS.
- Both `glazewm-window-animations.exe` and `glazewm-window-animations-send.exe` compile with zero errors.

- [ ] **Step 5: Visual smoke test with `--demo`**

Run: `C:\Users\forro\glazewm-tools\window-animations\glazewm-window-animations.exe --demo`
Expected: Exits cleanly with code 0 after animating two synthetic cards smoothly on the primary monitor.

- [ ] **Step 6: Commit**

```bash
git -C C:\Users\forro\glazewm-tools add window-animations/src/IpcClient.cs window-animations/src/EventAbortWatcher.cs window-animations/src/AnimationEngine.cs window-animations/src/Program.cs window-animations/src/send.c
git -C C:\Users\forro\glazewm-tools commit -m "feat(window-animations): implement IPC daemon, VSync animation engine, abort watcher, and native C sender"
```

---

### Task 8: Repo Integration, Deployment to `.glzr`, `config.yaml` Wiring & Final Verification

**Files:**
- Modify: `C:\Users\forro\glazewm-tools\build-all.ps1`
- Modify: `C:\Users\forro\glazewm-tools\README.md`
- Deploy: `C:\Users\forro\.glzr\window-animations\` (`glazewm-window-animations.exe`, `glazewm-window-animations-send.exe`, `config.json`)
- Modify: `C:\Users\forro\.glzr\glazewm\config.yaml` (startup/shutdown commands, `window_rules` ignore entries, `alt+shift+h/j/k/l` & arrow move keybindings)

**Interfaces:**
- Consumes: Built binaries & `config.json` from Task 7.
- Produces: Registered tool in `glazewm-tools` + live wired GlazeWM setup.

- [ ] **Step 1: Register `window-animations` in `build-all.ps1` and document in `README.md`**

Add `"window-animations"` to `$Tools` and `$AllTools` in `build-all.ps1` (also pass `-RequireNativeSender` when `$tool -eq "window-animations"`). Add concise documentation block in `README.md` matching existing tools.

- [ ] **Step 2: Run full repository test & build verification**

Run:
```powershell
powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\build-all.ps1 -Test
powershell -ExecutionPolicy Bypass -File C:\Users\forro\glazewm-tools\build-all.ps1 -RequireNativeSender
```
Expected: All tools' tests pass and all binaries build cleanly.

- [ ] **Step 3: Deploy binaries to `C:\Users\forro\.glzr\window-animations\` and wire `C:\Users\forro\.glzr\glazewm\config.yaml`**

Copy `glazewm-window-animations.exe`, `glazewm-window-animations-send.exe`, and `config.json` into `C:\Users\forro\.glzr\window-animations\`.
Update `C:\Users\forro\.glzr\glazewm\config.yaml`:
- `startup_commands`: add `"shell-exec C:/Users/forro/.glzr/window-animations/glazewm-window-animations.exe"`
- `shutdown_commands`: add `"shell-exec --hide-window C:/Users/forro/.glzr/window-animations/glazewm-window-animations.exe --stop"`
- `window_rules` (`ignore`): add `glazewm-window-animations` and `glazewm-window-animations-send`
- `keybindings`: point `alt+shift+h/l/k/j` (+ arrows) to `glazewm-window-animations-send.exe left|right|up|down`.

- [ ] **Step 4: Reload GlazeWM config, start daemon, and verify live process + IPC**

Start `glazewm-window-animations.exe`, run `glazewm command wm-reload-config`, verify `Get-Process glazewm-window-animations` is running cleanly with zero error log entries, and confirm `glazewm-window-animations.exe --restore` exits cleanly with 0.

- [ ] **Step 5: Commit `glazewm-tools` repo changes**

```bash
git -C C:\Users\forro\glazewm-tools add build-all.ps1 README.md docs/superpowers/specs/2026-12-21-window-animations-design.md docs/superpowers/plans/2026-12-21-window-animations.md
git -C C:\Users\forro\glazewm-tools commit -m "chore: register window-animations in build-all, README, and docs"
```
