# Design: `glazewm-window-animations` (Hyprland-Style Window Move/Swap IPC Daemon)

**Date:** 2026-12-21
**Status:** Ready for user approval (post-builder-review revision)
**Repository:** `glazewm-tools` (`window-animations/`)

---

## 1. Intent & Why

Bring Hyprland-style smooth `windowsMove` animations (organic Cubic Bézier motion, focused window sliding over swapped neighbours, mid-flight re-targeting on rapid keypresses) to **stock GlazeWM v3** on Windows 10/11 — without needing a custom GlazeWM fork and with zero external runtime dependencies.

Existing GlazeWM users who try Win32 `SetWindowPos` animation forks run into severe resize stutter (`WM_SIZE` reflow in Electron/Chromium/WezTerm), flicker, and maintenance drift from upstream GlazeWM. Meanwhile, GlazeWM's own experimental `animations-test` branch proves that **composited per-window sprite overlays** eliminate resize stutter and that **`WS_EX_LAYERED` alpha hiding** avoids triggering GlazeWM's `EVENT_OBJECT_CLOAKED` unmanage hook — but pays ~35–60 ms capture latency per window via `Windows.Graphics.Capture`.

`glazewm-window-animations` combines the techniques that actually work across **Hyprland**, **Komorebi**, **GlazeWM `animations-test`**, and the existing `glazewm-tools` suite into a single native IPC daemon + `<5 ms` C trigger.

---

## 2. Research Synthesis (What We Adopt & What We Avoid)

| Ecosystem | What Works Well (Adopted) | Pitfalls Avoided |
|---|---|---|
| **Hyprland** (`hyprwm/Hyprland`) | • True **Cubic Bézier** easing (`bezier = x1, y1, x2, y2`, e.g. `0.05, 0.9, 0.1, 1.05`) supporting subtle overshoot.<br>• **Mid-flight re-targeting:** rapid repeated inputs start from the current interpolated rect instead of snapping/resetting.<br>• **Z-order hierarchy:** the actively moved/focused window slides *above* displaced siblings. | Relies on owning the Wayland compositor (unavailable on Windows DWM). |
| **GlazeWM `animations-test`** (`glzr-io/glazewm`) | • **Per-window non-topmost sprite overlays** instead of live-resizing real HWNDs per frame (`WS_POPUP`, `WS_EX_NOACTIVATE \| WS_EX_TRANSPARENT`, no `WS_EX_TOPMOST`).<br>• **`WS_EX_LAYERED` + `SetLayeredWindowAttributes(alpha = 0)`** to hide real windows during the slide — verified in GlazeWM's `window_listener.rs` + `handle_window_hidden.rs` that `SetCloak` fires `EVENT_OBJECT_CLOAKED` and causes GlazeWM v3 to **unmanage** visible windows, whereas `LWA_ALPHA = 0` never fires `EVENT_OBJECT_CLOAKED` or `EVENT_OBJECT_HIDE`.<br>• **Post-reveal handoff delay (~16–32 ms / 2 VSyncs)** before hiding sprites to eliminate 1-frame handoff flicker.<br>• **`triggerThresholdPx` (10 px Manhattan delta)** to skip tiny layout jitter.<br>• Preserving active sprites across mid-flight re-targets without re-capturing. | • `Windows.Graphics.Capture` adds ~35–60 ms capture wait *per window* (80–120 ms input lag for a 2-window swap).<br>• Leaving `WS_EX_LAYERED` permanently attached to windows that did not originally have it (we snapshot and restore the exact original `GWL_EXSTYLE` and `LWA` attributes).<br>• Fixed `tokio::time::interval` timer instead of DWM VSync. |
| **Komorebi** (`LGUG2Z/komorebi`) | • **`BeginDeferWindowPos` / `DeferWindowPos` / `EndDeferWindowPos`** atomic multi-window frame commits so all animated sprites move on the exact same DWM frame without tearing.<br>• **Frame-rate-independent delta-time** (`Stopwatch` elapsed / duration clamped `[0, 1]`) with explicit rounding (`Math.Round`) to prevent 1–2 px multi-DPI drift.<br>• Strict **no-op skip** when rects do not change. | Animating real application HWNDs triggers `WM_SIZE` / `WM_ERASEBKGND` reflow stutter and white-background flicker on heavyweight apps. |
| **Community DWM / `glazewm-tools`** | • **Pure-Win32 C trigger (`send.c` → `HWND_MESSAGE` + `WM_APP+1`)** for `<5 ms` input latency (proven in `smart-focus`).<br>• **Per-window `BitBlt` capture** from virtual desktop DC (`GetDC(IntPtr.Zero)`) taking ~2–4 ms total across all visible tiled windows, preserving acrylic/GPU-accelerated content.<br>• **`DwmFlush()` VSync** pacing (proven in `focus-trail`) + **`DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND`** + **`DWMWA_TRANSITIONS_FORCEDISABLED = 1`** on sprite windows. | • Passive WebSocket-only listeners suffer an unavoidable 1-frame flash at the target rect because GlazeWM has no pre-move hook.<br>• `SetWindowRgn(0,0,0,0)` on Chromium/Electron GPU frames causes clipping/ghosting bugs on Windows 11. |

---

## 3. Goals, Non-Goals, and Anti-Goals

### Goals
- Smooth, high-refresh-rate (60–240 Hz VSync) Hyprland-style animations for `move --direction left|right|up|down`.
- Zero 1-frame flash at destination, zero resize stutter on Electron/Chromium/WezTerm/IDE windows, zero handoff flicker.
- Seamless support for same-monitor swaps, dwindle layout resizes, and cross-monitor moves (e.g. `DISPLAY1 1920x1200` ↔ `DISPLAY2 1920x1080` with Per-Monitor DPI v2).
- Seamless mid-flight re-targeting when the user presses move hotkeys rapidly in sequence.
- Live wallpaper (Lively), top bar (Zebar), `focus-trail`, and stationary windows remain live and undisturbed during the animation.
- Immediate clean abort if an external WM event occurs mid-flight (e.g., workspace switch or window close).
- Zero runtime dependencies: compiles with Windows built-in `.NET Framework 4.x` `csc.exe` + optional `gcc`/`cl` for native `<5 ms` trigger, matching all other tools in `glazewm-tools`.

### Non-Goals (Phase 1)
- Workspace switching animations (`focus --workspace` / `move --workspace`).
- Window open/close animations or mouse drag-and-drop animations.
- Interactive continuous `resize` (`alt+u/i/o/p`) or `toggle-tiling-direction` (`alt+v`) animations (architecture stays clean so additional command triggers can be added later without redesign).
- Modifying or forking GlazeWM itself.

### Anti-Goals (Failure Conditions)
- **A real window ever getting stuck invisible (`alpha = 0`)** after an error, timeout, GlazeWM disconnect, `taskkill /F`, or daemon crash.
- **GlazeWM ever unmanaging or dropping focus on a window** because of the daemon's hiding mechanism.
- Noticeable input lag (>15 ms before motion begins) on move keypresses.
- Sprites covering Zebar, `focus-trail`, or being managed/tiled by GlazeWM or stealing keyboard/mouse focus.

---

## 4. Constraints

- **Platform:** Windows 10/11 x64, Per-Monitor DPI Awareness v2 (uses documented Win32 APIs only — no undocumented COM vtable dependencies).
- **Toolchain:** `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (C# 5 language level — no C# 6+ syntax like `?.`, `$""`, expression-bodied members, or `nameof`, matching all existing `glazewm-tools` sources) + `gcc.exe` (MinGW-w64) or `cl.exe` for `send.c`.
- **GlazeWM IPC:** Local WebSocket at `ws://127.0.0.1:6123` (configurable via `--uri`).
- **UIPI / Elevated Windows:** An unelevated daemon cannot modify `GWL_EXSTYLE` / `SetLayeredWindowAttributes` on an elevated (Admin) window. Hide failures must be non-fatal and gracefully skip animating that HWND without breaking the rest of the swap.
- **Custom Per-Pixel Layered Windows:** Any window that already has `WS_EX_LAYERED` where `GetLayeredWindowAttributes` fails (meaning it uses `UpdateLayeredWindow`) must NOT have `SetLayeredWindowAttributes` called on it; skip animating that HWND safely.

---

## 5. Approaches Considered

1. **Approach 1A — Per-Window Non-Topmost Sprite HWNDs + Reversible `WS_EX_LAYERED` Alpha Hiding (Selected):**
   - Captures each visible tiled window's on-screen pixels via `BitBlt` from the virtual screen DC (~2–4 ms total).
   - Displays lightweight click-through, no-activate, **non-topmost** sprite HWNDs (`WS_POPUP`, `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT`, `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND`, `DWMWA_TRANSITIONS_FORCEDISABLED = 1`) positioned in the normal Z-order band (`HWND_TOP`, above tiled windows and automatically below `HWND_TOPMOST` windows like Zebar and `focus-trail`).
   - Hides real candidate windows via reversible `WS_EX_LAYERED` + `SetLayeredWindowAttributes(0, 0, LWA_ALPHA)` (never fires `EVENT_OBJECT_CLOAKED` or `EVENT_OBJECT_HIDE`), sends `command move --direction <dir>` to GlazeWM, immediately restores unchanged windows, and animates moved sprites via `BeginDeferWindowPos` + `DwmFlush()` with Cubic Bézier easing.
   - *Why selected:* Same-size swaps use `SWP_NOSIZE` (pure DWM GPU surface translation, ~0% CPU, 120–240 Hz), resizes do a single fast GDI `StretchBlt` per moving window only, Lively Wallpaper / Zebar / `focus-trail` / stationary windows stay 100% live, works on both Windows 10 and Windows 11 with documented Win32 APIs, and never conflicts with GlazeWM's `hide_method: "cloak"`.
2. **Approach 1A-Cloak (Evaluated & Rejected during Review):**
   - Using `IApplicationView::SetCloak(1, 2)` was rejected after auditing GlazeWM v3's `window_listener.rs:141` and `handle_window_hidden.rs:31`, which treat `EVENT_OBJECT_CLOAKED` on a `Shown` window as `WindowEvent::Hidden` and immediately call `unmanage_window`.
3. **Approach 1B — Single Fullscreen Opaque Overlay (Rejected):**
   - CPU software redraw of a 1920×1200 surface drops to ~30–60 FPS and freezes live wallpaper behind gaps.
4. **Approach 2 — Direct `DeferWindowPos` / `SetWindowPos` on Real HWNDs (Rejected):**
   - Triggers `WM_SIZE` reflow stutter in Electron/Chromium/WezTerm during dwindle swaps, suffers 1-frame flash from GlazeWM's immediate positioning, and races with GlazeWM / `tacky-borders`.
5. **Approach 3 — Ghost/Border Trail Overlay Only (Rejected):**
   - Real windows still teleport instantly — does not deliver Hyprland-like window motion.

---

## 6. Architecture & Execution Flow

### 6.1 Components (`window-animations/`)

```text
window-animations/
├── build.ps1                                 # Builds daemon .exe, optional send .exe, and unit tests
├── config.json                               # User-editable animation & Bézier settings
├── src/
│   ├── Program.cs                            # Entry point, DPI v2, single-instance mutex, HWND_MESSAGE loop, CLI/--demo/--stop/--restore
│   ├── send.c                                # Pure-Win32 <5ms trigger posting WM_APP+1 to daemon HWND_MESSAGE
│   ├── Config.cs                             # JSON config loader/validator + defaults
│   ├── IpcClient.cs                          # Persistent request/response WebSocket client (warm connect, query monitors, command)
│   ├── EventAbortWatcher.cs                  # Lightweight subscriber WebSocket (`workspace_activated`, `window_unmanaged`) posting WM_APP+2
│   ├── GlazeModels.cs                        # `query monitors` JSON parser (monitors, workspaces, windows + handle + floating rects)
│   ├── AnimationMath.cs                      # Cubic Bézier solver (Newton-Raphson + bisection), rect lerp, Manhattan diff
│   ├── AnimationPlanner.cs                   # Pure logic: floating-occlusion bypass, edge check, pre/post diff, re-target, z-order
│   ├── ScreenCapture.cs                      # Virtual-screen BitBlt capture per window visual rect (DWMWA_EXTENDED_FRAME_BOUNDS)
│   ├── WindowHider.cs                        # Reversible WS_EX_LAYERED alpha=0 hider + persisted crash-recovery journal + watchdog
│   ├── SpritePool.cs                         # Reusable pool of non-topmost WS_POPUP sprite windows (BitBlt/StretchBlt, Win11 corners)
│   └── AnimationEngine.cs                    # Orchestrates trigger → capture → hide → IPC move → VSync loop → handoff / abort
└── tests/
    └── RunTests.cs                           # Self-contained unit test runner (mirrors smart-focus/focus-trail)
```

### 6.2 Step-by-Step Lifecycle for `move --direction <dir>`

1. **Startup Recovery (daemon boot):**
   - Before entering the message loop, `WindowHider.RecoverFromJournal()` checks `%TEMP%\glazewm-window-animations-active.txt`. If a previous crash or `taskkill /F` left any HWNDs recorded, it restores their original `GWL_EXSTYLE` / `LWA` attributes immediately and deletes the journal.
2. **Trigger (`t = 0–2 ms`):**
   - GlazeWM keybinding executes `glazewm-window-animations-send.exe <left|right|up|down>`.
   - `send.exe` finds `GlazeWMWindowAnimations_IPC_Window` (`HWND_MESSAGE`) and posts `WM_APP + 1` with `wParam = direction (1..4)`.
   - If the daemon is not running, `send.exe` falls back to launching `glazewm-window-animations.exe <direction>` which directly forwards `command move --direction <dir>` over WebSocket so hotkeys never silently break.
3. **Pre-Move Snapshot & Scope Selection (`t = 2–6 ms`, idle → active):**
   - Daemon queries `query monitors` on its warm request/response WebSocket.
   - Identifies the focused monitor, focused displayed workspace, and focused window (`state.type == "tiling"`).
     - *Fast bypass:* If there is no focused window, the focused window is not `tiling`, or any visible `floating` window on the workspace overlaps a candidate tiled window's rect (which would bake a floating-window cutout into the `BitBlt` snapshot), forward `command move --direction <dir>` directly to GlazeWM without animating.
   - Determines the candidate visible tiled windows to snapshot:
     - Always includes all visible `tiling` windows (`displayState == "shown"`, not minimized, `DWMWA_CLOAKED == 0`, not in `skipProcesses`) on the focused monitor's displayed workspace.
     - **Cross-monitor edge optimization:** Checks if the focused window is at the boundary of its monitor in `<dir>` (no sibling window further in `<dir>` on the same workspace) and another monitor exists in `<dir>`. Only then does it also include visible tiled windows on the adjacent monitor's displayed workspace (provided no floating window overlaps them).
   - Resolves each candidate window's exact visual rect via `DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS)` (falling back to GlazeWM's `(x, y, width, height)` if the DWM call fails).
   - Captures each candidate window's visual rect from `GetDC(IntPtr.Zero)` via `BitBlt(..., SRCCOPY)` into a compatible `HBITMAP` (single screen DC acquisition, ~2–4 ms total).
   - Positions and shows one pooled non-topmost sprite HWND per candidate at its exact `oldRect` (`HWND_TOP` in the normal Z-order band, `SWP_NOACTIVATE | SWP_SHOWWINDOW`), with `DWMWA_TRANSITIONS_FORCEDISABLED = 1` and optional `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND`.
   - Hides the candidate real windows via `WindowHider.Hide(hwnd)` (`WS_EX_LAYERED` + `SetLayeredWindowAttributes(0, 0, LWA_ALPHA)`) and writes the compact recovery journal line. Any window that fails (elevated UIPI process) or uses `UpdateLayeredWindow` is excluded from animation and its sprite is hidden immediately.
4. **Mid-Flight Re-Target (when `WM_APP + 1` arrives while already animating):**
   - Does **not** re-capture or unhide already-animating windows!
   - Freezes each currently animating window's `startRect = currentInterpolatedRect` at the moment of the new trigger, preserving its existing sprite bitmap and hidden state.
   - If the new move could cross onto another monitor whose windows are not yet captured, captures and hides that adjacent monitor's visible tiled windows first.
5. **Execute Move & Diff (`t = 6–9 ms`):**
   - Sends `command move --direction <dir>` to GlazeWM and awaits `"client_response"`.
   - Immediately sends `query monitors` to obtain authoritative post-move rects (GlazeWM's `x, y, width, height` are already DWM visual coordinates).
   - If GlazeWM's `window_effects.*.transparency` reset alpha during `move`, `WindowHider.ReassertHidden()` ensures moved windows stay at `alpha = 0` behind the sprites.
   - For each candidate window:
     - Computes Manhattan delta `|x1-x0| + |y1-y0| + |w1-w0| + |h1-h0|`.
     - If `delta <= triggerThresholdPx` (default `10 px`) and the window is not already mid-flight: **immediately restores** the real window and hides its sprite.
     - Otherwise, schedules/updates its `ActiveWindowAnim` with `(startRect, targetRect, startTime = now, isFocused)`.
   - If **zero** windows qualify for animation (no-op move): restores all real windows and hides all sprites immediately.
6. **VSync Animation Loop (`t = 9 ms → 9 + durationMs`):**
   - Runs on the UI/sprite thread pumping `PeekMessage` between frames so new `WM_APP + 1` (re-target) and `WM_APP + 2` (external abort) messages are processed immediately on the next frame.
   - Waits for next frame via `DwmFlush()` (with `Stopwatch` fallback to `1000 / fallbackFps`, identical to `focus-trail`).
   - Computes `rawT = clamp(elapsedMs / durationMs, 0.0, 1.0)` and `easedT = CubicBezier.Evaluate(x1, y1, x2, y2, rawT)`.
   - Interpolates `(x, y, w, h)` with `Math.Round`, clamping `w >= 1, h >= 1`.
   - Applies Z-order within the normal (non-topmost) band so the **focused/moving window's sprite is at `HWND_TOP`** and displaced siblings are ordered immediately behind it — keeping Zebar, `focus-trail`, and always-on-top overlays undisturbed above all sprites.
   - Submits all sprite updates in a single **`BeginDeferWindowPos` / `DeferWindowPos` / `EndDeferWindowPos`** batch:
     - Passes `SWP_NOSIZE` whenever `(w == sprite.CurrentW && h == sprite.CurrentH)` so DWM moves the texture purely on GPU without triggering `WM_PAINT`.
     - When size changes, `WM_PAINT` draws the captured `HBITMAP` via `StretchBlt` (`HALFTONE` or `COLORONCOLOR` per config; `WM_ERASEBKGND` returns `1` for zero flicker).
7. **External Abort (`WM_APP + 2` from `EventAbortWatcher`):**
   - Triggered if GlazeWM emits `workspace_activated` or `window_unmanaged` while an animation is active.
   - Immediately aborts the animation loop, restores all tracked HWNDs via `WindowHider.RestoreAll()` (never touches `SetCloak`, so GlazeWM's inactive workspace cloaking is completely unaffected!), deletes the recovery journal, and hides all sprites.
8. **Flicker-Free Handoff (`t = end`):**
   - Snaps sprites to exact final `targetRect` (one final batch commit).
   - Restores all animated real windows (`WindowHider.RestoreAll()` — restoring original `GWL_EXSTYLE` / `LWA` attributes and clearing the recovery journal).
   - Waits `handoffDelayFrames` VSync ticks (default `2`, ~16–32 ms — matching GlazeWM's 20 ms handoff guard) while pumping messages (so a late keypress can still re-trigger cleanly).
   - Hides all sprites (`ShowWindow(SW_HIDE)`) and releases captured `HBITMAP`s.

### 6.3 Safety & Anti-Stuck Visibility Guarantees

1. **Exact Attribute Snapshot & Restoration:** `WindowHider` records `(hadLayered, origExStyle, hadLwa, origColorKey, origAlpha, origLwaFlags)` per HWND and restores the exact original state (stripping `WS_EX_LAYERED` if it was added by us).
2. **`try / finally` + Watchdog:** Every animation cycle enforces a hard deadline (`durationMs + 500 ms`). Any exception, timeout, or IPC error unconditionally runs `RestoreAll()`.
3. **Graceful Shutdown + Crash Recovery Journal:**
   - `--stop` posts `WM_CLOSE` to the daemon's `HWND_MESSAGE` window for clean shutdown (`shutdown_commands` can call `--stop`).
   - Active hidden HWNDs are written to `%TEMP%\glazewm-window-animations-active.txt` only during the ~180 ms animation window and deleted immediately upon `RestoreAll()`.
   - Even if the daemon is killed via `taskkill /F` or crashes mid-flight, running `--restore` or restarting the daemon automatically restores every recorded HWND.
4. **Window Destroyed Mid-Flight:** Before restoring, check `IsWindow(hwnd)`; silently drop closed HWNDs.

---

## 7. Configuration & CLI

### `config.json` (placed next to `.exe`, all fields optional with sane defaults)

```json
{
  "durationMs": 180,
  "bezier": [0.05, 0.9, 0.1, 1.05],
  "triggerThresholdPx": 10,
  "roundedCorners": true,
  "useVsync": true,
  "fallbackFps": 144,
  "handoffDelayFrames": 2,
  "stretchMode": "halftone",
  "focusedOnTop": true,
  "ipcUri": "ws://127.0.0.1:6123",
  "skipProcesses": []
}
```

### CLI Options

```text
glazewm-window-animations.exe [--daemon] [--config <path>] [--uri <ws>]
glazewm-window-animations.exe <left|right|up|down> [--uri <ws>]
glazewm-window-animations.exe --demo [--config <path>]
glazewm-window-animations.exe --stop
glazewm-window-animations.exe --restore
glazewm-window-animations-send.exe <left|right|up|down>
```

- `--demo` renders two synthetic colored card sprites swapping and resizing on the primary monitor using the active `config.json` curve and duration so the user can tune `bezier` and `durationMs` immediately.

### GlazeWM `config.yaml` Integration

- `startup_commands`: launch `glazewm-window-animations.exe`
- `shutdown_commands`: `shell-exec --hide-window ...glazewm-window-animations.exe --stop` (graceful `WM_CLOSE` with automatic restore)
- `window_rules`: add `ignore` rules for `glazewm-window-animations` and `glazewm-window-animations-send`.
- `keybindings`: replace `move --direction left|right|up|down` with `shell-exec --hide-window ...glazewm-window-animations-send.exe left|right|up|down`.

---

## 8. Builder-Left Decisions

- Exact GDI `StretchBlt` mode tuning (`HALFTONE` + `SetBrushOrgEx` vs `COLORONCOLOR`, both configurable via `stretchMode`).
- Sprite pool initial/max capacity (e.g., lazily grown up to 12 pooled HWNDs, hidden when idle).
- `glazewm-tools/build-all.ps1` and `README.md` registration details.
- Deploying built binaries to `C:\Users\forro\.glzr\window-animations\` and wiring `C:\Users\forro\.glzr\glazewm\config.yaml` after unit tests and `--demo` pass.

---

## 9. Verification Plan

1. **Automated Unit Tests (`.\window-animations\build.ps1 -Test`):**
   - Cubic Bézier math: endpoints `f(0)=0`, `f(1)=1`, linear `(0,0,1,1)`, Hyprland overshoot `(0.05, 0.9, 0.1, 1.05)` exceeds `1.0` smoothly and converges to `1.0`.
   - Rect interpolation & rounding consistency across positive/negative multi-monitor coordinates.
   - `AnimationPlanner`: Manhattan threshold filtering, unchanged windows excluded, floating-window occlusion bypass, focused window flagged on top, cross-monitor edge detection, mid-flight re-target starts from current interpolated rect.
   - `GlazeModels`: parsing real `query monitors` JSON including `handle`, `displayState`, `tiling`, `floating`, `hasFocus`, multi-monitor workspaces.
   - `Config`: default loading, partial JSON overrides, clamping out-of-range values (`durationMs`, `bezier` X clamped `[0, 1]`, `handoffDelayFrames`).
   - `WindowHider` state machine (with injectable Win32 delegate): skips `UpdateLayeredWindow` HWNDs, ignores failed hides without recording them, strips `WS_EX_LAYERED` only when added by us, restores exact prior `LWA` attributes, journal write/recover/clear lifecycle.
2. **Full Suite Regression (`.\build-all.ps1 -Test`):** All existing `glazewm-tools` tests continue passing.
3. **Visual & Live Smoke Verification:**
   - Run `glazewm-window-animations.exe --demo` to verify smooth VSync Cubic Bézier swap + resize rendering.
   - Test live `alt+shift+h/j/k/l` with GlazeWM on same-size swap, dwindle resize swap, rapid spam re-target, cross-monitor move, floating-window overlap bypass, and mid-flight workspace switch abort.
