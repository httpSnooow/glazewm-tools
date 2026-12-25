# glazewm-tools

A lightweight suite of native Windows IPC daemons and companions for **[GlazeWM v3](https://github.com/glzr-io/glazewm)** — bringing Hyprland-style ergonomics (`auto-tiling`, `scratchpad`, `smart-focus`, animated `focus-trail`, visual `power-menu`, and a flash-free `wezterm-launcher`) with **zero runtime dependencies**.

Every tool compiles directly into a tiny native `.exe` using the `.NET Framework 4.x` `csc.exe` already shipped with Windows 10/11 (no .NET SDK, Python, Node, or AHK required).

---

## Demos

<p align="center">
  <img src="./assets/focus-trail-demo.gif" alt="glazewm-focus-trail demo — smear cursor trail across tiled GlazeWM panes" width="860" />
  <br />
  <sub><strong>focus-trail</strong> — DWM VSync smear animation with chained Bézier momentum and landing pulse</sub>
</p>

<p align="center">
  <img src="./assets/power-menu-demo.gif" alt="glazewm-power-menu demo — keyboard navigation and two-step destructive confirmation" width="860" />
  <br />
  <sub><strong>power-menu</strong> — keyboard-first visual menu with JSON theming and two-step destructive confirmation</sub>
</p>

---

## Included Tools

### Core GlazeWM IPC

| Tool | Binary | What it does |
| :--- | :--- | :--- |
| **[auto-tiling](./auto-tiling)** | `glazewm-auto-tiling.exe` | Dynamic dwindle/spiral auto-tiling daemon over GlazeWM WebSocket IPC (`ws://127.0.0.1:6123`). Sets horizontal/vertical split direction based on focused window aspect ratio while preserving manual `toggle-tiling-direction`. |
| **[focus-trail](./focus-trail)** | `glazewm-focus-trail.exe` | DWM VSync-paced animated focus smear/trail overlay (inspired by Neovide / smear-cursor) on window and workspace jumps. Supports `action` mode (UI Automation / Win32 caret / optional WezTerm cursor cell) and `cursor` mode, plus `--demo`. |
| **[smart-focus](./smart-focus)** | `glazewm-smart-focus.exe`<br>`glazewm-smart-focus-send.exe` | Resident IPC daemon + `<5ms` pure-Win32 C trigger (`send.c`) for directional focus (`left`/`right`/`up`/`down`). Delegates normal tiling jumps to GlazeWM and smoothly escapes minimized windows, floating scratchpads, and empty monitors. |
| **[scratchpad](./scratchpad)** | `glazewm-scratchpad.exe` | Hyprland-style `specialworkspace` scratchpad (`toggle` / `stash`) with MRU stack, atomic state persistence, floating centered summon, multi-monitor awareness, and optional auto-spawn when empty. |
| **[window-animations](./window-animations)** | `glazewm-window-animations.exe`<br>`glazewm-window-animations-send.exe` | Hyprland-style `windowsMove` Cubic Bézier swap/move animations for stock GlazeWM v3. Uses virtual-screen `BitBlt` capture (~2–4 ms), non-topmost pooled sprites with Win11 rounded corners, atomic `DeferWindowPos` + `DwmFlush()` VSync, mid-flight re-targeting, external-event abort, and crash-safe visibility recovery. |

### Companions & Extras

| Tool | Binary | What it does |
| :--- | :--- | :--- |
| **[power-menu](./power-menu)** | `glazewm-power-menu.exe` | Keyboard-first visual power menu (`Lock`, `Sleep`, `Reboot`, `Shutdown`, `Exit WM`) with two-step confirmation for destructive actions, toggle-to-close via mutex/event, `--dry-run`, and JSON theming (`theme.json`). |
| **[wezterm-launcher](./wezterm-launcher)** | `glazewm-wezterm-launcher.exe` | Flash-free WezTerm launcher for GlazeWM. Reuses a running `wezterm-gui` mux socket when available and temporarily cloaks/hides newly spawned windows via `SetWinEventHook` + `IApplicationView.SetCloak` until GlazeWM tiles them. |

---

## Installation

### Option 1: Prebuilt Releases

Download `glazewm-tools-<version>-win64.zip` (or individual tool archives) from [GitHub Releases](../../releases) and extract into `%USERPROFILE%\.glzr\` (or any directory you prefer).

### Option 2: Build from Source (1 command, zero dependencies)

Windows 10/11 already includes `csc.exe` at `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`:

```powershell
git clone https://github.com/httpSnooow/glazewm-tools.git
cd glazewm-tools

# Run all 100+ unit tests
.\build-all.ps1 -Test

# Build all tools into ./dist
.\build-all.ps1 -DistDir dist
```

> **Note on `smart-focus`:** If `gcc` (MinGW-w64) or `cl` (MSVC) is in your `PATH`, `smart-focus/build.ps1` also compiles the tiny pure-Win32 `glazewm-smart-focus-send.exe` trigger (`<5ms` latency). Without a C compiler, the build still succeeds and you can invoke `glazewm-smart-focus.exe left|right|up|down` directly.

You can also build or test any single tool independently:

```powershell
.\auto-tiling\build.ps1 -Test
.\auto-tiling\build.ps1
```

---

## GlazeWM Configuration (`config.yaml`)

Assuming you placed the tools under `%USERPROFILE%\.glzr\` (adjust paths if stored elsewhere):

```yaml
general:
  startup_commands:
    - "shell-exec %USERPROFILE%/.glzr/focus-trail/glazewm-focus-trail.exe"
    - "shell-exec %USERPROFILE%/.glzr/auto-tiling/glazewm-auto-tiling.exe"
    - "shell-exec %USERPROFILE%/.glzr/smart-focus/glazewm-smart-focus.exe"
    - "shell-exec %USERPROFILE%/.glzr/window-animations/glazewm-window-animations.exe"
  shutdown_commands:
    - "shell-exec --hide-window taskkill /IM glazewm-focus-trail.exe /F"
    - "shell-exec --hide-window taskkill /IM glazewm-auto-tiling.exe /F"
    - "shell-exec --hide-window taskkill /IM glazewm-smart-focus.exe /F"
    - "shell-exec --hide-window %USERPROFILE%/.glzr/window-animations/glazewm-window-animations.exe --stop"

workspaces:
  # Optional dedicated workspace for glazewm-scratchpad (default: "S")
  - name: "S"
    display_name: "✦"
    keep_alive: false

window_rules:
  - commands: ["ignore"]
    match:
      - window_process: { equals: "glazewm-focus-trail" }
      - window_process: { equals: "glazewm-smart-focus" }
      - window_process: { equals: "glazewm-smart-focus-send" }
      - window_process: { equals: "glazewm-window-animations" }
      - window_process: { equals: "glazewm-window-animations-send" }
      - window_process: { equals: "glazewm-power-menu" }

keybindings:
  # Smart directional focus (use glazewm-smart-focus-send.exe if built, or glazewm-smart-focus.exe)
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/smart-focus/glazewm-smart-focus-send.exe left"]
    bindings: ["alt+h", "alt+left"]
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/smart-focus/glazewm-smart-focus-send.exe right"]
    bindings: ["alt+l", "alt+right"]
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/smart-focus/glazewm-smart-focus-send.exe up"]
    bindings: ["alt+k", "alt+up"]
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/smart-focus/glazewm-smart-focus-send.exe down"]
    bindings: ["alt+j", "alt+down"]

  # Animated window move/swap (Hyprland-style Cubic Bézier)
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/window-animations/glazewm-window-animations-send.exe left"]
    bindings: ["alt+shift+h", "alt+shift+left"]
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/window-animations/glazewm-window-animations-send.exe right"]
    bindings: ["alt+shift+l", "alt+shift+right"]
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/window-animations/glazewm-window-animations-send.exe up"]
    bindings: ["alt+shift+k", "alt+shift+up"]
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/window-animations/glazewm-window-animations-send.exe down"]
    bindings: ["alt+shift+j", "alt+shift+down"]

  # Scratchpad (customize --spawn to your preferred terminal, e.g. wt, alacritty, wezterm-gui)
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/scratchpad/glazewm-scratchpad.exe toggle --spawn wt"]
    bindings: ["alt+oem_tilde"]
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/scratchpad/glazewm-scratchpad.exe stash"]
    bindings: ["alt+shift+oem_tilde"]

  # Visual power menu
  - commands: ["shell-exec --hide-window %USERPROFILE%/.glzr/power-menu/glazewm-power-menu.exe"]
    bindings: ["alt+x"]

  # Optional: flash-free WezTerm launcher
  - commands: ["shell-exec %USERPROFILE%/.glzr/wezterm-launcher/glazewm-wezterm-launcher.exe"]
    bindings: ["alt+enter"]
```

---

## Tool Details & CLI Options

### `auto-tiling`
```powershell
glazewm-auto-tiling.exe [--uri ws://127.0.0.1:6123]
```
- Single-instance mutex (`Local\GlazeWMAutoTiling_SingleInstance`).
- Deduplicates unchanged `(windowId, width, height)` events so manual `toggle-tiling-direction` (`alt+v`) is not overwritten.

### `focus-trail`
```powershell
glazewm-focus-trail.exe [--config path/to/config.json] [--demo]
```
- Run with `--demo` to preview your current [`config.json`](./focus-trail/config.json) animation immediately.
- Supports `mode`: `"action"` (tracks exact focused caret/UI element, falling back to window center) or `"cursor"` (tracks cursor teleports).
- Supports `style`: `"smear"` (convex-hull cursor smear with optional landing pulse and curved spine).
- **Optional WezTerm integration:** Copy [`focus-trail/integrations/wezterm.lua`](./focus-trail/integrations/wezterm.lua) to `~/.config/wezterm/focus_trail.lua` and add:
  ```lua
  local focus_trail = require("focus_trail")
  focus_trail.setup({ data_dir = wezterm.home_dir .. "/.glzr/focus-trail/" })
  -- Optional pane-switch trails:
  -- { key = "h", mods = "ALT|SHIFT", action = focus_trail.activate_pane("Left") }
  ```

### `smart-focus`
```powershell
glazewm-smart-focus.exe [--daemon] [--uri ws://127.0.0.1:6123] [--launcher-process Flow.Launcher] [--no-launcher-guard]
glazewm-smart-focus-send.exe <left|right|up|down>
glazewm-smart-focus.exe <left|right|up|down>   # works without send.exe
```
- The daemon maintains a persistent WebSocket IPC connection and listens for `WM_APP+1` on a hidden `HWND_MESSAGE` window.
- Built-in **empty-workspace launcher guard** (enabled by default for `Flow.Launcher`): prevents Windows Z-order focus fallback from diverting apps launched on an empty workspace to another monitor while preserving `Window Walker` and mouse clicks. Use `--launcher-process <name1,name2>` to customize or `--no-launcher-guard` to disable.

### `scratchpad`
```powershell
glazewm-scratchpad.exe <toggle|stash> [options]
```
| Flag | Default | Description |
| :--- | :--- | :--- |
| `--workspace <name>` | `S` | Hidden workspace holding stashed windows |
| `--width <val>` | `72%` | Floating scratchpad width |
| `--height <val>` | `75%` | Floating scratchpad height |
| `--spawn <cmd>` | `wezterm-gui` | Command spawned if scratchpad is empty on `toggle` |
| `--no-spawn` | — | Disable auto-spawn when empty |
| `--uri <ws>` | `ws://127.0.0.1:6123` | GlazeWM WebSocket IPC URI |
| `--state <path>` | `<exeDir>\scratchpad-state.json` | Custom MRU state file path |

### `window-animations`
```powershell
glazewm-window-animations.exe [--daemon] [--config path/to/config.json] [--uri ws://127.0.0.1:6123]
glazewm-window-animations-send.exe <left|right|up|down>
glazewm-window-animations.exe --demo       # preview Cubic Bézier swap & resize cards
glazewm-window-animations.exe --stop       # graceful shutdown (restores any hidden windows)
glazewm-window-animations.exe --restore    # manual crash-recovery journal restore
```
- Customize duration, Cubic Bézier curve (`[0.05, 0.9, 0.1, 1.05]`), `resizeMode` (`"crop"` 1:1 or `"stretch"`), `processOpacity` (auto-detects Windows 11 Acrylic/Mica backdrops), and `border` styling (syncs with `tacky-borders`) via [`window-animations/config.json`](./window-animations/config.json).

### `power-menu`
```powershell
glazewm-power-menu.exe [--dry-run] [--auto-close-ms <ms>]
```
- Press the same hotkey again while open to dismiss (toggle behavior).
- Customize colors via [`power-menu/theme.json`](./power-menu/theme.json) (`base`, `surface`, `overlay`, `muted`, `subtle`, `text`, `accent` / `rose`, `lock`, `sleep`, `reboot`, `shutdown`, `exitWm`).

### `wezterm-launcher`
```powershell
glazewm-wezterm-launcher.exe [--cwd <dir>] [--cold] [--no-hide] [--exec <cmd>]
```
- Automatically finds `wezterm-gui.exe` in `Program Files`, `%LOCALAPPDATA%\Programs\WezTerm`, or `PATH`.

---

## License

[MIT](./LICENSE) © 2026 [httpSnooow](https://github.com/httpSnooow)
