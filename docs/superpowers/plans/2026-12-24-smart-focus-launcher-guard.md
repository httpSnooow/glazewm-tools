# Empty-Workspace Launcher Guard (`glazewm-smart-focus`) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Prevent apps launched via ignored launchers (default `Flow.Launcher`) from opening on the wrong monitor when the currently focused GlazeWM workspace is empty, with zero idle CPU/timers and zero added directional focus latency.

**Architecture:** Add a pure, unit-tested `LauncherGuardEngine` state machine + fast-path `LauncherIpcParser` inside `smart-focus/src/`, paired with a lightweight `LauncherGuardMonitor` that runs an idle-cheap `EVENT_SYSTEM_FOREGROUND` hook on `SmartFocusDaemon`'s STA thread, dynamically scopes `EVENT_OBJECT_HIDE` to `launcherPid` only while armed, and runs a dedicated WebSocket IPC event subscriber so directional focus (`SmartFocusIpcClient`) stays uncontended.

**Tech Stack:** C# 5 (.NET Framework 4.x `csc.exe`, zero external dependencies), Win32 `user32.dll` (`SetWinEventHook`, `GetWindowThreadProcessId`, `IsWindowVisible`, `GetAsyncKeyState`) + `kernel32.dll` (`OpenProcess`, `QueryFullProcessImageNameW`), GlazeWM v3 WebSocket IPC (`ws://127.0.0.1:6123`).

**Spec:** [2026-12-24-smart-focus-launcher-guard-design.md](../specs/2026-12-24-smart-focus-launcher-guard-design.md)

## Global Constraints

- C# 5 language level only (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) — no `?.`, `$""`, `nameof`, expression-bodied members, or C# 6+ syntax.
- References limited to `System.dll`, `System.Core.dll`, `System.Web.Extensions.dll`, `System.Windows.Forms.dll`.
- `0%` idle CPU, zero background timers (use lazy `Stopwatch` deadlines), zero `System.Diagnostics.Process` allocations in foreground callbacks, `EVENT_OBJECT_HIDE` never hooked globally (`idProcess = 0`).
- Zero breaking changes to existing CLI flags (`--daemon`, `--uri`, `left|right|up|down`) or `send.c`.

## Review Focus

1. **Cross-thread race (`focus_changed` arrives 1ms before `EVENT_OBJECT_HIDE`):** While `Armed(W)`, if `OnGlazeFocusChanged` reports a different workspace and `isLauncherVisible == false`, the engine must immediately transition to `PendingSpawn(W)` and emit `command focus --workspace <W>` (and deduplicate the subsequent delayed `OnLauncherHidden`).
2. **Foreground race (`EVENT_SYSTEM_FOREGROUND` arrives 1ms before `EVENT_OBJECT_HIDE`):** While `Armed(W)`, if `OnOtherForeground` fires with `!mouseButtonDown && !isLauncherVisible`, treat it as launcher hide fallback (restore `W` + enter `PendingSpawn(W)`), NOT as a Window Walker disarm.
3. **Workspace with only minimized windows:** A workspace whose children are all `minimized` has no visible Win32 window to catch Z-order fallback either, OR an empty workspace (`type == "workspace"`). Handle both `type == "workspace"` (empty) and initial `query monitors` snapshots where focused workspace has zero visible windows.
4. **Workspace name with whitespace/quotes or invalid IDs:** Sanitize/reject whitespace in container IDs and quote/validate workspace names safely before building IPC commands (`command focus --workspace <name>`, `command --id <id> move --workspace <name>`).
5. **Rapid re-invocation / PID reuse / bounded cache:** If `Flow.Launcher` restarts (new PID) or many processes churn, the PID-to-isLauncher cache must be bounded (evict/clear at > 256 entries) and `OpenProcess` handles must always be closed in `finally`.

---

### Task 1: CLI Options Extension (`SmartFocusOptions`)

**Files:**
- Modify: `smart-focus/src/SmartFocusModels.cs`
- Test: `smart-focus/tests/RunTests.cs`

**Interfaces:**
- Produces on `SmartFocusOptions`:
  - `public List<string> LauncherProcesses { get; set; }` (default: `["Flow.Launcher"]`)
  - `public bool DisableLauncherGuard { get; set; }` (default: `false`)
  - CLI parsing: `--launcher-process <name[,name2]>` (replaces default on first flag, appends on subsequent flags; trims `.exe` suffix and whitespace), `--no-launcher-guard`.

- [ ] **Step 1: Write failing test `Test_CliArgParsing_LauncherGuardOptions` in `smart-focus/tests/RunTests.cs`**
  Assert defaults (`LauncherProcesses` contains `"Flow.Launcher"`, `DisableLauncherGuard == false`), custom `--launcher-process Flow.Launcher.exe,PowerToys.Run` (strips `.exe`, preserves both), repeated `--launcher-process`, and `--no-launcher-guard`.
- [ ] **Step 2: Run `.\smart-focus\build.ps1 -Test` and verify compile/test failure**
- [ ] **Step 3: Implement `LauncherProcesses` and `DisableLauncherGuard` in `SmartFocusOptions` (`smart-focus/src/SmartFocusModels.cs`)**
- [ ] **Step 4: Run `.\smart-focus\build.ps1 -Test` and verify PASS**

---

### Task 2: Pure State Machine (`LauncherGuardEngine`) & Fast-Path IPC Parser (`LauncherIpcParser`)

**Files:**
- Create: `smart-focus/src/LauncherGuardEngine.cs`
- Test: `smart-focus/tests/RunTests.cs`

**Interfaces:**
- Produces in `namespace GlazeSmartFocus`:
  - `public enum LauncherGuardState { Idle, Armed, PendingSpawn }`
  - `public sealed class WorkspaceFocusSnapshot` (`string WorkspaceId`, `string WorkspaceName`, `bool IsEmpty`)
  - `public sealed class ManagedWindowEvent` (`string WindowId`, `string ParentId`, `string StateType`)
  - `public enum LauncherIpcEventKind { Ignore, InitialTree, FocusChanged, WorkspaceActivated, WindowManaged, WindowUnmanaged }`
  - `public sealed class LauncherIpcEvent` (`LauncherIpcEventKind Kind`, `GlazeTree Tree`, `WorkspaceFocusSnapshot Focus`, `ManagedWindowEvent ManagedWindow`, `string WorkspaceId`, `string WorkspaceName`)
  - `public static class LauncherIpcParser`:
    - `public static LauncherIpcEvent Parse(string json)` — fast `IndexOf` pre-filter before `JavaScriptSerializer`; parses `query monitors` (`GlazeMonitorsParser.Parse`), `focus_changed` (`type == "workspace"` -> `IsEmpty = true`; `type == "window"` -> `IsEmpty = (state.type == "minimized")`), `workspace_activated`, `window_managed`, `window_unmanaged`.
  - `public sealed class LauncherGuardEngine`:
    - `public LauncherGuardEngine(long pendingSpawnWindowMs = 3500)`
    - `public LauncherGuardState State { get; }`
    - `public string TargetWorkspaceName { get; }`
    - `public IntPtr ArmedLauncherHwnd { get; }`
    - `public uint ArmedLauncherPid { get; }`
    - `public void SyncFromTree(GlazeTree tree)`
    - `public string[] OnLauncherForeground(IntPtr hwnd, uint pid, long nowMs)`
    - `public string[] OnLauncherHidden(IntPtr hwnd, long nowMs, bool mouseButtonDown)`
    - `public string[] OnOtherForeground(IntPtr hwnd, long nowMs, bool mouseButtonDown, bool isLauncherStillVisible)`
    - `public string[] OnGlazeFocusChanged(WorkspaceFocusSnapshot snapshot, long nowMs, bool isLauncherStillVisible)`
    - `public string[] OnWorkspaceActivated(string workspaceId, string workspaceName, bool isEmpty, long nowMs, bool isLauncherStillVisible)`
    - `public string[] OnWindowManaged(ManagedWindowEvent managed, long nowMs)`
    - `public void OnManualSmartFocusDirection()`
    - `public void Reset()`

- [ ] **Step 1: Write failing unit tests in `smart-focus/tests/RunTests.cs`** covering:
  - `Test_LauncherGuard_EmptyWorkspace_HideBeforeForeground_RestoresAndEntersPendingSpawn`
  - `Test_LauncherGuard_EmptyWorkspace_PendingSpawn_WindowLandsOnTarget_DisarmsWithNoExtraCommand`
  - `Test_LauncherGuard_EmptyWorkspace_PendingSpawn_WindowLandsOnWrongWorkspace_MovesAndFocuses`
  - `Test_LauncherGuard_EmptyWorkspace_WindowWalkerForegroundWhileVisible_DisarmsWithoutRestoring`
  - `Test_LauncherGuard_EmptyWorkspace_MouseClickDismiss_DisarmsWithoutRestoring`
  - `Test_LauncherGuard_EmptyWorkspace_FocusChangedRaceAfterHide_RestoresOnceAndDeduplicatesHide`
  - `Test_LauncherGuard_EmptyWorkspace_OtherForegroundRaceAfterHide_RestoresOnce`
  - `Test_LauncherGuard_NonEmptyWorkspace_NeverArms`
  - `Test_LauncherGuard_PendingSpawn_ExpiresLazilyAndDisarmsOnManualSmartFocus`
  - `Test_LauncherGuard_MinimizedOnlyWorkspace_CountsAsEmptyAndArms`
  - `Test_LauncherGuard_InvalidIdsAndWorkspaceNames_SafeFormatting`
  - `Test_LauncherIpcParser_FocusChangedWorkspaceAndWindowAndManagedWindow`
- [ ] **Step 2: Run `.\smart-focus\build.ps1 -Test` and verify failure**
- [ ] **Step 3: Implement `smart-focus/src/LauncherGuardEngine.cs` (minimal, clean, C# 5, O(1) state transitions, `IndexOf` pre-filter in `LauncherIpcParser`)**
- [ ] **Step 4: Run `.\smart-focus\build.ps1 -Test` and verify ALL tests PASS**

---

### Task 3: Win32 Hook Monitor, Bounded PID Cache, Dedicated IPC Subscriber & Daemon Integration

**Files:**
- Create: `smart-focus/src/LauncherGuardMonitor.cs`
- Modify: `smart-focus/src/Program.cs`
- Test: `smart-focus/tests/RunTests.cs` (add PID/process-name normalization & cache eviction tests via pure helper class `LauncherProcessMatcher`)

**Interfaces:**
- Consumes: `LauncherGuardEngine`, `LauncherIpcParser`, `SmartFocusOptions`
- Produces:
  - `public sealed class LauncherProcessMatcher` (pure, testable): matches normalized process names (case-insensitive, strips `.exe` and path), bounded PID cache (`MaxCacheEntries = 256`) with `TryGetCached` / `SetCached` / `Clear`.
  - `internal sealed class LauncherGuardMonitor : IDisposable`:
    - Constructed on `SmartFocusDaemon`'s STA thread; installs ONLY `EVENT_SYSTEM_FOREGROUND` (`0x0003..0x0003`) at startup.
    - Dynamically installs `EVENT_OBJECT_HIDE` (`0x8003..0x8003`) scoped to `launcherPid` ONLY while `engine.State == Armed`, and unhooks immediately on disarm/dispose.
    - Resolves process image name via Win32 `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION = 0x1000)` + `QueryFullProcessImageNameW` (with `CloseHandle` in `finally`, reusable `StringBuilder` / buffer, bounded `LauncherProcessMatcher` cache).
    - Runs dedicated background `ClientWebSocket` subscriber (`sub -e focus_changed workspace_activated window_managed window_unmanaged` + initial `query monitors`) with reconnect backoff `1000ms..3000ms`.
    - Sends emitted guard commands over the subscriber socket (serialized with `SemaphoreSlim`, never blocking the Win32 UI thread or `SmartFocusIpcClient`).
    - Exposes `NotifyManualDirection()` called from `SmartFocusDaemon.WndProc` on `WM_SMART_FOCUS`.

- [ ] **Step 1: Write failing unit test `Test_LauncherProcessMatcher_NormalizeAndBoundedCache` in `smart-focus/tests/RunTests.cs`**
- [ ] **Step 2: Run `.\smart-focus\build.ps1 -Test` and verify failure**
- [ ] **Step 3: Implement `LauncherProcessMatcher` and `LauncherGuardMonitor` in `smart-focus/src/LauncherGuardMonitor.cs` and wire into `SmartFocusDaemon` in `smart-focus/src/Program.cs`**
- [ ] **Step 4: Run `.\smart-focus\build.ps1 -Test` and `.\build-all.ps1 -Test` and verify ALL tests across the entire repo PASS**

---

### Task 4: Build, Update Docs, Deploy to `.glzr\smart-focus`, and Live Verification

**Files:**
- Modify: `README.md` (document `--launcher-process` and `--no-launcher-guard` under `smart-focus`)
- Deploy: copy updated `smart-focus` binaries & sources to `C:\Users\forro\.glzr\smart-focus\`

- [ ] **Step 1: Update `README.md` `smart-focus` section concisely**
- [ ] **Step 2: Build `.\smart-focus\build.ps1` and run `.\build-all.ps1 -Test` to verify zero warnings/errors and all unit tests green**
- [ ] **Step 3: Stop running `glazewm-smart-focus.exe`, deploy updated `smart-focus` files to `C:\Users\forro\.glzr\smart-focus\`, restart `glazewm-smart-focus.exe`, and verify process health (CPU/memory/log clean) and IPC connection**
- [ ] **Step 4: Commit changes in `C:\Users\forro\glazewm-tools` (if clean git status)**
