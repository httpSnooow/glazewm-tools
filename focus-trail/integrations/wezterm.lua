-- Optional WezTerm integration for glazewm-focus-trail ("action" mode).
-- Publishes exact text-cursor coordinates on window focus/blur and pane switches
-- so focus-trail animates directly from/to your live terminal cursor cell.
--
-- Usage in ~/.wezterm.lua:
--   local focus_trail = require("focus_trail") -- copy this file to ~/.config/wezterm/focus_trail.lua
--   focus_trail.setup({ data_dir = wezterm.home_dir .. "/.glzr/focus-trail/" })
--
--   -- Optional: replace act.ActivatePaneDirection(...) in your keybindings:
--   -- { key = "h", mods = "ALT|SHIFT", action = focus_trail.activate_pane("Left") }

local wezterm = require("wezterm")
local act = wezterm.action

local M = {}

local _data_dir = wezterm.home_dir .. "/.glzr/focus-trail/"
local _seq = 0
local _hooked = false

local function compute_cursor_rel_pos(window, target_pane)
  if not window or not target_pane then
    return nil
  end

  local tab = window:active_tab()
  if not tab then
    return nil
  end

  local dims = window:get_dimensions()
  local tab_size = tab:get_size()
  if not dims or not tab_size or not tab_size.cols or not tab_size.rows then
    return nil
  end
  if tab_size.cols <= 0 or tab_size.rows <= 0 then
    return nil
  end

  local cursor = target_pane:get_cursor_position()
  if not cursor then
    return nil
  end

  local target_id = target_pane:pane_id()
  local pane_left = 0
  local pane_top = 0
  local panes_info = tab:panes_with_info()
  if panes_info then
    local matched = false
    for _, info in ipairs(panes_info) do
      if info.pane and info.pane:pane_id() == target_id then
        if not info.is_zoomed then
          pane_left = info.left or 0
          pane_top = info.top or 0
        end
        matched = true
        break
      end
    end
    if not matched then
      for _, info in ipairs(panes_info) do
        if info.is_active then
          if not info.is_zoomed then
            pane_left = info.left or 0
            pane_top = info.top or 0
          end
          break
        end
      end
    end
  end

  -- cursor.y is a stable scrollback index; subtract physical_top for viewport row
  local p_dims = target_pane:get_dimensions()
  local physical_top = (p_dims and p_dims.physical_top) or 0
  local viewport_rows = (p_dims and p_dims.viewport_rows) or tab_size.rows
  local vis_y = (cursor.y or 0) - physical_top
  if vis_y < 0 then
    vis_y = 0
  elseif vis_y >= viewport_rows then
    vis_y = math.max(0, viewport_rows - 1)
  end

  local cfg = window:effective_config()
  local pad = (cfg and cfg.window_padding) or {}
  local pad_left = (type(pad.left) == "number") and pad.left or 0
  local pad_top = (type(pad.top) == "number") and pad.top or 0

  local cell_w = tab_size.pixel_width / tab_size.cols
  local cell_h = tab_size.pixel_height / tab_size.rows

  local tab_bar_h = 0
  local mux_win = window:mux_window()
  local tabs = mux_win and mux_win:tabs() or nil
  local tab_bar_enabled = not (cfg and cfg.enable_tab_bar == false)
  local has_tab_bar = tab_bar_enabled
    and ((tabs and #tabs > 1) or (cfg and cfg.hide_tab_bar_if_only_one_tab == false))
  if has_tab_bar and not (cfg and cfg.tab_bar_at_bottom) then
    tab_bar_h = cell_h
  end

  local col = pane_left + (cursor.x or 0)
  local row = pane_top + vis_y
  return {
    rel_x = pad_left + (col + 0.5) * cell_w,
    rel_y = tab_bar_h + pad_top + (row + 0.5) * cell_h,
    pixel_w = dims.pixel_width or 0,
    pixel_h = dims.pixel_height or 0,
    win_id = window:window_id() or 0,
  }
end

local function write_json(filename, win_id, payload)
  local sep = _data_dir:sub(-1)
  local base_dir = (sep == "/" or sep == "\\") and _data_dir or (_data_dir .. "/")
  local out_path = base_dir .. filename
  local tmp_path = base_dir .. filename .. "." .. tostring(win_id) .. ".tmp"
  local f = io.open(tmp_path, "w")
  if f then
    f:write(payload)
    f:close()
    os.remove(out_path)
    os.rename(tmp_path, out_path)
  end
end

function M.activate_pane(direction)
  return wezterm.action_callback(function(window, pane)
    local old_id = pane and pane:pane_id() or nil
    local ok_from, from_pos = pcall(compute_cursor_rel_pos, window, pane)

    window:perform_action(act.ActivatePaneDirection(direction), pane)

    local function emit_if_changed()
      pcall(function()
        if not ok_from or not from_pos then
          return
        end
        local new_pane = window:active_pane()
        if not new_pane or new_pane:pane_id() == old_id then
          return
        end
        local to_pos = compute_cursor_rel_pos(window, new_pane)
        if not to_pos then
          return
        end
        _seq = _seq + 1
        local seq = (os.time() * 1000) + (_seq % 1000)
        write_json(
          "wezterm-pane.json",
          to_pos.win_id,
          string.format(
            '{"fromRelX":%.2f,"fromRelY":%.2f,"toRelX":%.2f,"toRelY":%.2f,"pixelW":%d,"pixelH":%d,"winId":%d,"seq":%d}',
            from_pos.rel_x, from_pos.rel_y, to_pos.rel_x, to_pos.rel_y,
            to_pos.pixel_w, to_pos.pixel_h, to_pos.win_id, seq
          )
        )
      end)
    end

    local immediate = window:active_pane()
    if immediate and immediate:pane_id() ~= old_id then
      emit_if_changed()
    else
      wezterm.time.call_after(0.015, emit_if_changed)
    end
  end)
end

function M.setup(opts)
  if opts and opts.data_dir then
    _data_dir = opts.data_dir
  end

  if _hooked then
    return
  end
  _hooked = true

  wezterm.on("window-focus-changed", function(window, pane)
    pcall(function()
      local pos = compute_cursor_rel_pos(window, pane)
      if not pos then
        return
      end

      _seq = _seq + 1
      local seq = (os.time() * 1000) + (_seq % 1000)
      local filename = window:is_focused() and "wezterm-focus.json" or "wezterm-blur.json"
      write_json(
        filename,
        pos.win_id,
        string.format(
          '{"relX":%.2f,"relY":%.2f,"pixelW":%d,"pixelH":%d,"winId":%d,"seq":%d}',
          pos.rel_x, pos.rel_y, pos.pixel_w, pos.pixel_h, pos.win_id, seq
        )
      )
    end)
  end)
end

return M
