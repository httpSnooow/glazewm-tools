# Design: `glazewm-smart-focus` Empty-Workspace Launcher Guard

**Date:** 2026-12-24
**Status:** Approved (short design)
**Repository:** `glazewm-tools` (`smart-focus/`)

---

## 1. Intent & Why

When the currently focused workspace in GlazeWM v3 is **empty** (e.g., workspace `6` on Monitor 2 while Monitor 1 has an open window) and the user launches an app via an ignored launcher such as **Flow Launcher** (`Alt+Space` -> app -> `Enter`), hiding the launcher causes Windows to automatically fall back Win32 foreground focus to the next visible top-level window in Z-order — which lives on the **other monitor**. GlazeWM receives that `EVENT_SYSTEM_FOREGROUND` before the newly spawned application creates its window, shifts its internal `focusedContainer` to the other monitor, and places the new app on the wrong monitor (upstream GlazeWM issues #438 / #997).

This feature adds a low-overhead, zero-polling **Empty-Workspace Launcher Guard** to `glazewm-smart-focus` so apps launched from an empty workspace open on the intended workspace/monitor without breaking `Window Walker`, manual mouse clicks, or `Esc` cancellation.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- Apps launched via `Flow.Launcher` (or any configured `--launcher-process`) while focused on an **empty GlazeWM workspace `W`** open on **`W`** (same monitor), without flashing on the other monitor whenever preventable.
- Pressing `Esc` to dismiss the launcher while on an empty workspace restores/keeps focus on **`W`** instead of stranding focus on the other monitor.
- Preserve intentional cross-monitor switches:
  - Selecting an existing window via `Window Walker` (launcher transfers foreground to an existing window before hiding) must NOT be overridden.
  - Clicking a window on another monitor with the mouse to dismiss the launcher must NOT be overridden.
  - Explicit directional/workspace focus commands (`smart-focus` hotkeys, `Alt+1..9`) immediately disarm any pending guard.
- **High performance & minimal overhead:**
  - `0%` CPU at idle (purely event-driven, zero polling, zero background timers).
  - Zero extra resident processes and zero latency added to `Alt+H/J/K/L` directional focus.
  - Never hook `EVENT_OBJECT_HIDE` globally (`idProcess = 0`); scope the `EVENT_OBJECT_HIDE` hook strictly to `launcherPid` only while armed, and unhook immediately on disarm.
  - Resolve process names via Win32 `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` + `QueryFullProcessImageNameW` with a bounded PID cache (zero `System.Diagnostics.Process` allocations on foreground changes).
  - Lazy `Stopwatch` expiration for the post-hide safety net (no timer threads).

### Non-Goals
- Overriding explicit GlazeWM `window_rules` (`move --workspace`).
- Intercepting single-instance apps that intentionally reuse an already-open window on another monitor without creating a new top-level window.
- Changing Flow Launcher's own `SearchWindowScreen` placement.

### Anti-Goals
- Ever hijacking focus when the user intentionally clicked another window or picked an existing window in `Window Walker`.
- Increasing idle CPU, memory footprint, or `Alt+H/J/K/L` latency in `glazewm-smart-focus`.
- Blocking or contending with `SmartFocusIpcClient` directional focus commands.

---

## 3. Constraints

- **Platform:** Windows 10/11 x64, .NET Framework 4.x (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`, **C# 5 language level** — no C# 6+ syntax).
- **Zero external dependencies:** only `System.dll`, `System.Core.dll`, `System.Web.Extensions.dll`, `System.Windows.Forms.dll` + documented Win32 APIs (`user32.dll`, `kernel32.dll`).
- **GlazeWM IPC:** `ws://127.0.0.1:6123` (configurable via `--uri`).
- **CLI compatibility:** existing `glazewm-smart-focus.exe [--daemon] [--uri <ws>]` and `left|right|up|down` flags remain unchanged; optional `--launcher-process <name>` (repeatable/comma-separated, defaults to `Flow.Launcher`) and `--no-launcher-guard` allow customization/opt-out.

---

## 4. Approaches Considered

1. **Integrate Empty-Workspace Launcher Guard into `glazewm-smart-focus` (Selected):**
   - Reuses the existing resident STA daemon (`Application.Run()`), adds zero processes and requires zero `config.yaml` changes. Uses a dedicated IPC event subscriber socket so directional focus latency stays `<5 ms`.
2. **Standalone `glazewm-launch-guard` tool in `glazewm-tools` (Rejected):**
   - Same architecture, but adds another resident process, another persistent IPC socket, and extra `startup_commands`/`shutdown_commands`/`window_rules` entries in `config.yaml`.
3. **GlazeWM Rust fork or Flow Launcher plugin (Rejected):**
   - High maintenance cost (custom unsigned WM builds) or incomplete coverage (a Flow Launcher plugin cannot intercept built-in `Program`/`Shell`/`VS Code Workspaces` plugins).

---

## 5. Architecture & State Machine (Short Design)

### Components in `smart-focus/src/`
1. **`LauncherGuardEngine.cs` (pure logic, unit-tested):**
   - Tracks GlazeWM's latest focused workspace snapshot (`FocusedWorkspaceName`, `FocusedWorkspaceId`, `IsFocusedWorkspaceEmpty`).
   - State machine (`Idle` -> `Armed` -> `PendingSpawn` -> `Idle`):
     - `OnLauncherForeground(hwnd, pid, nowMs)`: if focused workspace is empty (`W`), transitions to `Armed(W, hwnd, pid)`.
     - `OnLauncherHidden(hwnd, nowMs, mouseButtonDown)`:
       - Only valid when `Armed` for matching `hwnd`.
       - If `mouseButtonDown`, disarms to `Idle`.
       - Otherwise transitions to `PendingSpawn(W, deadline = nowMs + 3500ms)` and returns immediate preventive command `command focus --workspace <W>` (and suppresses self-triggered focus events during settling).
     - `OnOtherForeground(hwnd, nowMs, mouseButtonDown)`:
       - While `Armed` (launcher still visible — e.g., `Window Walker` called `SetForegroundWindow(target)` before hiding, or user clicked another monitor): disarms to `Idle` and respects the newly focused window.
       - While `PendingSpawn` and `mouseButtonDown`: disarms to `Idle` (user clicked elsewhere).
     - `OnGlazeFocusChanged(snapshot, nowMs)`:
       - Updates tracked focused workspace / emptiness.
       - While `Armed`, ignores external focus churn only if launcher is active; while `PendingSpawn`, does NOT clear `PendingSpawn` on the expected single Z-order fallback event immediately after hide, but cancels `PendingSpawn` if the user explicitly switches workspaces or once `nowMs > deadline`.
     - `OnWindowManaged(windowId, workspaceId, workspaceName, nowMs)`:
       - If `PendingSpawn(W)` and `nowMs <= deadline`:
         - If window already landed on `W`, disarms to `Idle` (preventive `focus --workspace` succeeded!).
         - If window landed on a different workspace (race condition), disarms to `Idle` and emits safety-net commands: `command --id <windowId> move --workspace <W>` and `command focus --container-id <windowId>`.
     - `OnManualSmartFocusDirection()`: immediately disarms `Armed` / `PendingSpawn` to `Idle`.
2. **`LauncherEventParser.cs` (or inside `LauncherGuardEngine.cs` — lightweight IPC parsing):**
   - Fast-path pre-check (`IndexOf`) before `JavaScriptSerializer` so irrelevant IPC frames allocate almost nothing.
   - Parses `query monitors` (initial sync via existing `GlazeMonitorsParser`), `focus_changed`, `workspace_activated`, `window_managed`, `window_unmanaged`.
3. **`LauncherGuardMonitor.cs` (Win32 hooks + dedicated IPC subscriber):**
   - Runs `EVENT_SYSTEM_FOREGROUND` hook on `SmartFocusDaemon`'s STA message loop.
   - Uses bounded `Dictionary<uint, bool>` PID cache + `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` + `QueryFullProcessImageNameW` (no `System.Diagnostics.Process`).
   - Dynamically installs/uninstalls `SetWinEventHook(EVENT_OBJECT_HIDE, EVENT_OBJECT_HIDE, ..., launcherPid, 0, WINEVENT_OUTOFCONTEXT)` **only** while `Armed`.
   - Dedicated background WebSocket subscriber (`sub -e focus_changed workspace_activated window_managed window_unmanaged`) with reconnect backoff (1s..3s, matching `auto-tiling`).
   - Sends preventive/safety-net IPC commands asynchronously without blocking the Win32 UI thread or contending with directional focus.
4. **`SmartFocusModels.cs` & `Program.cs`:**
   - Extend `SmartFocusOptions` with `LauncherProcesses` (default `["Flow.Launcher"]`) and `DisableLauncherGuard`.
   - Wire `LauncherGuardMonitor` lifecycle into `SmartFocusDaemon` (clean `UnhookWinEvent` + `Dispose` on exit) and notify `OnManualSmartFocusDirection()` when `WM_SMART_FOCUS` arrives.

---

## 6. Verification & Rollout

- Unit tests in `smart-focus/tests/RunTests.cs` covering all state transitions, `Window Walker` non-interference, mouse-click cancellation, `Esc` restoration, `PendingSpawn` race safety net, expiry, manual smart-focus override, and IPC event parsing.
- Full repo test run (`.\build-all.ps1 -Test`) + build (`.\smart-focus\build.ps1`).
- Deploy built artifacts to `C:\Users\forro\.glzr\smart-focus\`, restart `glazewm-smart-focus.exe`, and validate empirically on live dual-monitor setup.
