using System;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace GlazeSmartFocus
{
    public enum LauncherGuardState
    {
        Idle = 0,
        Armed = 1,
        PendingSpawn = 2
    }

    public sealed class WorkspaceFocusSnapshot
    {
        public string WorkspaceId { get; private set; }
        public string WorkspaceName { get; private set; }
        public bool IsEmpty { get; private set; }
        public bool NeedsTreeSync { get; private set; }

        public WorkspaceFocusSnapshot(string workspaceId, string workspaceName, bool isEmpty, bool needsTreeSync)
        {
            WorkspaceId = workspaceId;
            WorkspaceName = workspaceName;
            IsEmpty = isEmpty;
            NeedsTreeSync = needsTreeSync;
        }
    }

    public sealed class ManagedWindowEvent
    {
        public string WindowId { get; private set; }
        public string ParentId { get; private set; }
        public string StateType { get; private set; }

        public ManagedWindowEvent(string windowId, string parentId, string stateType)
        {
            WindowId = windowId;
            ParentId = parentId;
            StateType = stateType;
        }
    }

    public enum LauncherIpcEventKind
    {
        Ignore = 0,
        InitialTree = 1,
        FocusChanged = 2,
        WorkspaceActivated = 3,
        WindowManaged = 4
    }

    public sealed class LauncherIpcEvent
    {
        public static readonly LauncherIpcEvent Ignored = new LauncherIpcEvent(
            LauncherIpcEventKind.Ignore, null, null, null, null, null, false);

        public LauncherIpcEventKind Kind { get; private set; }
        public GlazeTree Tree { get; private set; }
        public WorkspaceFocusSnapshot Focus { get; private set; }
        public ManagedWindowEvent ManagedWindow { get; private set; }
        public string WorkspaceId { get; private set; }
        public string WorkspaceName { get; private set; }
        public bool WorkspaceIsEmpty { get; private set; }

        public LauncherIpcEvent(
            LauncherIpcEventKind kind,
            GlazeTree tree,
            WorkspaceFocusSnapshot focus,
            ManagedWindowEvent managedWindow,
            string workspaceId,
            string workspaceName,
            bool workspaceIsEmpty)
        {
            Kind = kind;
            Tree = tree;
            Focus = focus;
            ManagedWindow = managedWindow;
            WorkspaceId = workspaceId;
            WorkspaceName = workspaceName;
            WorkspaceIsEmpty = workspaceIsEmpty;
        }
    }

    public sealed class LauncherProcessMatcher
    {
        private struct PidCacheEntry
        {
            public bool IsLauncher;
            public long ExpiresAtMs;
        }

        private readonly HashSet<string> _targets;
        private readonly Dictionary<uint, PidCacheEntry> _pidCache;
        private readonly int _maxCacheEntries;
        private readonly long _cacheTtlMs;

        public int CacheCount
        {
            get { return _pidCache.Count; }
        }

        public LauncherProcessMatcher(IEnumerable<string> processNames, int maxCacheEntries = 256, long cacheTtlMs = 30000)
        {
            _targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _maxCacheEntries = maxCacheEntries > 0 ? maxCacheEntries : 256;
            _cacheTtlMs = cacheTtlMs > 0 ? cacheTtlMs : 30000;
            _pidCache = new Dictionary<uint, PidCacheEntry>(32);

            if (processNames != null)
            {
                foreach (string name in processNames)
                {
                    string normalized = SmartFocusOptions.NormalizeProcessName(name);
                    if (!string.IsNullOrEmpty(normalized))
                        _targets.Add(normalized);
                }
            }
        }

        public bool HasTargets
        {
            get { return _targets.Count > 0; }
        }

        public bool IsTargetImagePath(string imagePathOrName)
        {
            string normalized = SmartFocusOptions.NormalizeProcessName(imagePathOrName);
            return !string.IsNullOrEmpty(normalized) && _targets.Contains(normalized);
        }

        public bool TryGetCached(uint pid, long nowMs, out bool isLauncher)
        {
            PidCacheEntry entry;
            if (_pidCache.TryGetValue(pid, out entry))
            {
                if (nowMs <= entry.ExpiresAtMs)
                {
                    isLauncher = entry.IsLauncher;
                    return true;
                }
                _pidCache.Remove(pid);
            }

            isLauncher = false;
            return false;
        }

        public void SetCached(uint pid, bool isLauncher, long nowMs)
        {
            if (_pidCache.Count >= _maxCacheEntries && !_pidCache.ContainsKey(pid))
            {
                _pidCache.Clear();
            }

            PidCacheEntry entry;
            entry.IsLauncher = isLauncher;
            entry.ExpiresAtMs = nowMs + _cacheTtlMs;
            _pidCache[pid] = entry;
        }

        public void ClearCache()
        {
            _pidCache.Clear();
        }
    }

    public static class LauncherIpcParser
    {
        public static LauncherIpcEvent Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return LauncherIpcEvent.Ignored;

            // Zero-allocation fast pre-filters before instantiating JavaScriptSerializer
            bool isClientResponse = json.IndexOf("\"client_response\"", StringComparison.Ordinal) >= 0;
            if (isClientResponse)
            {
                if (json.IndexOf("\"query monitors\"", StringComparison.Ordinal) < 0)
                    return LauncherIpcEvent.Ignored;

                GlazeTree tree = GlazeMonitorsParser.Parse(json);
                return tree != null
                    ? new LauncherIpcEvent(LauncherIpcEventKind.InitialTree, tree, null, null, null, null, false)
                    : LauncherIpcEvent.Ignored;
            }

            if (json.IndexOf("\"event_subscription\"", StringComparison.Ordinal) < 0)
                return LauncherIpcEvent.Ignored;

            bool isFocusChanged = json.IndexOf("\"focus_changed\"", StringComparison.Ordinal) >= 0;
            bool isWindowManaged = !isFocusChanged && json.IndexOf("\"window_managed\"", StringComparison.Ordinal) >= 0;
            bool isWorkspaceActivated = !isFocusChanged && !isWindowManaged &&
                json.IndexOf("\"workspace_activated\"", StringComparison.Ordinal) >= 0;

            if (!isFocusChanged && !isWindowManaged && !isWorkspaceActivated)
                return LauncherIpcEvent.Ignored;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 4 * 1024 * 1024;
                Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null)
                    return LauncherIpcEvent.Ignored;

                if (!string.Equals(GetString(root, "messageType"), "event_subscription", StringComparison.Ordinal))
                    return LauncherIpcEvent.Ignored;

                Dictionary<string, object> data = GetDict(root, "data");
                if (data == null)
                    return LauncherIpcEvent.Ignored;

                string eventType = GetString(data, "eventType");
                if (string.Equals(eventType, "focus_changed", StringComparison.Ordinal))
                {
                    return ParseFocusChanged(GetDict(data, "focusedContainer"));
                }

                if (string.Equals(eventType, "window_managed", StringComparison.Ordinal))
                {
                    return ParseWindowManaged(GetDict(data, "managedWindow"));
                }

                if (string.Equals(eventType, "workspace_activated", StringComparison.Ordinal))
                {
                    return ParseWorkspaceActivated(GetDict(data, "activatedWorkspace"));
                }

                return LauncherIpcEvent.Ignored;
            }
            catch
            {
                return LauncherIpcEvent.Ignored;
            }
        }

        private static LauncherIpcEvent ParseFocusChanged(Dictionary<string, object> fc)
        {
            if (fc == null)
                return LauncherIpcEvent.Ignored;

            string type = GetString(fc, "type");
            if (string.Equals(type, "workspace", StringComparison.Ordinal))
            {
                string wsId = GetString(fc, "id");
                string wsName = GetString(fc, "name");
                bool isEmpty = !HasAnyVisibleWindow(fc);
                WorkspaceFocusSnapshot snap = new WorkspaceFocusSnapshot(wsId, wsName, isEmpty, false);
                return new LauncherIpcEvent(LauncherIpcEventKind.FocusChanged, null, snap, null, wsId, wsName, isEmpty);
            }

            if (string.Equals(type, "window", StringComparison.Ordinal))
            {
                string stateType = null;
                Dictionary<string, object> state = GetDict(fc, "state");
                if (state != null)
                    stateType = GetString(state, "type");

                bool isMinimized = string.Equals(stateType, "minimized", StringComparison.OrdinalIgnoreCase);
                WorkspaceFocusSnapshot snap = new WorkspaceFocusSnapshot(null, null, false, isMinimized);
                return new LauncherIpcEvent(LauncherIpcEventKind.FocusChanged, null, snap, null, null, null, false);
            }

            return LauncherIpcEvent.Ignored;
        }

        private static LauncherIpcEvent ParseWindowManaged(Dictionary<string, object> mw)
        {
            if (mw == null)
                return LauncherIpcEvent.Ignored;

            if (!string.Equals(GetString(mw, "type"), "window", StringComparison.Ordinal))
                return LauncherIpcEvent.Ignored;

            string id = GetString(mw, "id");
            if (string.IsNullOrWhiteSpace(id))
                return LauncherIpcEvent.Ignored;

            string parentId = GetString(mw, "parentId");
            string stateType = null;
            Dictionary<string, object> state = GetDict(mw, "state");
            if (state != null)
                stateType = GetString(state, "type");

            ManagedWindowEvent evt = new ManagedWindowEvent(id, parentId, stateType);
            return new LauncherIpcEvent(LauncherIpcEventKind.WindowManaged, null, null, evt, null, null, false);
        }

        private static LauncherIpcEvent ParseWorkspaceActivated(Dictionary<string, object> ws)
        {
            if (ws == null)
                return LauncherIpcEvent.Ignored;

            string wsId = GetString(ws, "id");
            string wsName = GetString(ws, "name");
            if (string.IsNullOrWhiteSpace(wsName))
                return LauncherIpcEvent.Ignored;

            bool isEmpty = !HasAnyVisibleWindow(ws);
            return new LauncherIpcEvent(LauncherIpcEventKind.WorkspaceActivated, null, null, null, wsId, wsName, isEmpty);
        }

        private static bool HasAnyVisibleWindow(Dictionary<string, object> container)
        {
            ArrayList children = GetList(container, "children");
            if (children == null || children.Count == 0)
                return false;

            for (int i = 0; i < children.Count; i++)
            {
                Dictionary<string, object> child = children[i] as Dictionary<string, object>;
                if (child == null)
                    continue;

                string type = GetString(child, "type");
                if (string.Equals(type, "window", StringComparison.Ordinal))
                {
                    Dictionary<string, object> state = GetDict(child, "state");
                    string stateType = state != null ? GetString(state, "type") : null;
                    if (!string.Equals(stateType, "minimized", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                else if (HasAnyVisibleWindow(child))
                {
                    return true;
                }
            }

            return false;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict.TryGetValue(key, out value) && value is string)
                return (string)value;
            return null;
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict.TryGetValue(key, out value))
                return value as Dictionary<string, object>;
            return null;
        }

        private static ArrayList GetList(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict.TryGetValue(key, out value))
                return value as ArrayList;
            return null;
        }
    }

    public sealed class LauncherGuardEngine
    {
        private static readonly string[] EmptyCommands = new string[0];
        private const long RestoreSettleGraceMs = 300;

        private readonly long _pendingSpawnWindowMs;

        private string _focusedWorkspaceId;
        private string _focusedWorkspaceName;
        private bool _isFocusedWorkspaceEmpty;

        private LauncherGuardState _state;
        private string _targetWorkspaceId;
        private string _targetWorkspaceName;
        private IntPtr _armedLauncherHwnd;
        private uint _armedLauncherPid;
        private long _pendingDeadlineMs;
        private long _restoreSentAtMs;
        private bool _restoreConfirmed;
        private bool _restoreRetried;

        public LauncherGuardState State { get { return _state; } }
        public string TargetWorkspaceName { get { return _targetWorkspaceName; } }
        public IntPtr ArmedLauncherHwnd { get { return _armedLauncherHwnd; } }
        public uint ArmedLauncherPid { get { return _armedLauncherPid; } }

        public LauncherGuardEngine(long pendingSpawnWindowMs = 3500)
        {
            _pendingSpawnWindowMs = pendingSpawnWindowMs > 0 ? pendingSpawnWindowMs : 3500;
        }

        public void Reset()
        {
            _focusedWorkspaceId = null;
            _focusedWorkspaceName = null;
            _isFocusedWorkspaceEmpty = false;
            Disarm();
        }

        public void SyncFromTree(GlazeTree tree)
        {
            if (tree == null)
                return;

            MonitorNode mon;
            WorkspaceNode ws;
            WindowNode win;
            if (!tree.TryFindFocusedLocation(out mon, out ws, out win) || ws == null)
                return;

            bool hasVisible = false;
            for (int i = 0; i < ws.Windows.Count; i++)
            {
                if (ws.Windows[i].IsVisible)
                {
                    hasVisible = true;
                    break;
                }
            }

            _focusedWorkspaceId = ws.Id;
            _focusedWorkspaceName = ws.Name;
            _isFocusedWorkspaceEmpty = !hasVisible;
        }

        public string[] OnLauncherForeground(IntPtr hwnd, uint pid, long nowMs)
        {
            if (hwnd == IntPtr.Zero)
                return EmptyCommands;

            if (_state == LauncherGuardState.Armed)
            {
                // Preserve original primary launcher HWND while same launcher process opens child dialogs/popups
                if (_armedLauncherHwnd == hwnd || (pid != 0 && _armedLauncherPid == pid))
                    return EmptyCommands;
            }

            if (_state == LauncherGuardState.PendingSpawn && nowMs <= _pendingDeadlineMs &&
                IsSafeWorkspaceName(_targetWorkspaceName))
            {
                // Quick re-invocation while still guarding the same empty workspace
                _state = LauncherGuardState.Armed;
                _armedLauncherHwnd = hwnd;
                _armedLauncherPid = pid;
                return EmptyCommands;
            }

            if (_isFocusedWorkspaceEmpty && IsSafeWorkspaceName(_focusedWorkspaceName))
            {
                _state = LauncherGuardState.Armed;
                _targetWorkspaceId = _focusedWorkspaceId;
                _targetWorkspaceName = _focusedWorkspaceName;
                _armedLauncherHwnd = hwnd;
                _armedLauncherPid = pid;
                _pendingDeadlineMs = 0;
                _restoreSentAtMs = 0;
                _restoreConfirmed = false;
                _restoreRetried = false;
            }
            else
            {
                Disarm();
            }

            return EmptyCommands;
        }

        public string[] OnLauncherHidden(IntPtr hwnd, long nowMs, bool mouseButtonDown)
        {
            if (_state != LauncherGuardState.Armed)
                return EmptyCommands;

            if (hwnd != IntPtr.Zero && _armedLauncherHwnd != IntPtr.Zero && hwnd != _armedLauncherHwnd)
                return EmptyCommands;

            if (mouseButtonDown)
            {
                Disarm();
                return EmptyCommands;
            }

            return TriggerRestoreAndPendingSpawn(nowMs);
        }

        public string[] OnOtherForeground(IntPtr hwnd, long nowMs, bool mouseButtonDown)
        {
            if (_state == LauncherGuardState.Armed)
            {
                if (hwnd != IntPtr.Zero && hwnd == _armedLauncherHwnd)
                    return EmptyCommands;

                // On the STA WinEvent queue, EVENT_SYSTEM_FOREGROUND arriving before EVENT_OBJECT_HIDE
                // indicates an intentional switch (Window Walker, mouse click, or Alt+1..9) -> disarm cleanly.
                Disarm();
                return EmptyCommands;
            }

            if (_state == LauncherGuardState.PendingSpawn)
            {
                if (nowMs > _pendingDeadlineMs || mouseButtonDown)
                {
                    Disarm();
                }
            }

            return EmptyCommands;
        }

        public string[] OnGlazeFocusChanged(WorkspaceFocusSnapshot snapshot, long nowMs)
        {
            if (snapshot == null)
                return EmptyCommands;

            if (!snapshot.NeedsTreeSync)
            {
                _focusedWorkspaceId = snapshot.WorkspaceId;
                _focusedWorkspaceName = snapshot.WorkspaceName;
                _isFocusedWorkspaceEmpty = snapshot.IsEmpty;
            }

            if (_state == LauncherGuardState.Armed)
            {
                // If user manually switches to another empty workspace while launcher is open, update target.
                // For window focus_changed while Armed, let the STA thread's ordered WinEvents decide
                // (prevents async WebSocket timing from hijacking Window Walker or disarming before hide).
                if (snapshot.IsEmpty &&
                    IsSafeWorkspaceName(snapshot.WorkspaceName) &&
                    !string.Equals(snapshot.WorkspaceName, _targetWorkspaceName, StringComparison.Ordinal))
                {
                    _targetWorkspaceId = snapshot.WorkspaceId;
                    _targetWorkspaceName = snapshot.WorkspaceName;
                }
            }
            else if (_state == LauncherGuardState.PendingSpawn)
            {
                bool isTargetEmpty = snapshot.IsEmpty &&
                    string.Equals(snapshot.WorkspaceName, _targetWorkspaceName, StringComparison.Ordinal);

                if (nowMs > _pendingDeadlineMs)
                {
                    Disarm();
                }
                else if (isTargetEmpty)
                {
                    _restoreConfirmed = true;
                }
                else if (_restoreConfirmed || (nowMs - _restoreSentAtMs) > RestoreSettleGraceMs)
                {
                    // Focus moved away after restore settled (e.g., Esc -> Alt+1 or Window Walker)
                    Disarm();
                }
                else if (snapshot.IsEmpty &&
                         !string.IsNullOrEmpty(snapshot.WorkspaceName) &&
                         !string.Equals(snapshot.WorkspaceName, _targetWorkspaceName, StringComparison.Ordinal))
                {
                    // User manually switched to a different empty workspace
                    Disarm();
                }
                else if (!_restoreRetried && IsSafeWorkspaceName(_targetWorkspaceName))
                {
                    // Initial focus --workspace command beat GlazeWM's Z-order fallback and was a no-op;
                    // now that GlazeWM shifted to the other monitor's window, re-emit once to restore target.
                    _restoreRetried = true;
                    return new[] { "command focus --workspace " + FormatWorkspaceArg(_targetWorkspaceName) };
                }
            }

            return EmptyCommands;
        }

        public string[] OnWorkspaceActivated(string workspaceId, string workspaceName, bool isEmpty, long nowMs)
        {
            if (_state == LauncherGuardState.PendingSpawn)
            {
                if (nowMs > _pendingDeadlineMs ||
                    (!string.IsNullOrEmpty(workspaceName) &&
                     !string.Equals(workspaceName, _targetWorkspaceName, StringComparison.Ordinal)))
                {
                    Disarm();
                }
            }
            else if (_state == LauncherGuardState.Armed)
            {
                if (!string.IsNullOrEmpty(workspaceName) &&
                    !string.Equals(workspaceName, _targetWorkspaceName, StringComparison.Ordinal))
                {
                    if (isEmpty && IsSafeWorkspaceName(workspaceName))
                    {
                        _targetWorkspaceId = workspaceId;
                        _targetWorkspaceName = workspaceName;
                    }
                    else
                    {
                        Disarm();
                    }
                }
            }

            return EmptyCommands;
        }

        public string[] OnWindowManaged(ManagedWindowEvent managed, long nowMs)
        {
            if (_state != LauncherGuardState.PendingSpawn)
                return EmptyCommands;

            if (nowMs > _pendingDeadlineMs)
            {
                Disarm();
                return EmptyCommands;
            }

            if (managed == null || !IsSafeContainerId(managed.WindowId))
                return EmptyCommands;

            string targetWsId = _targetWorkspaceId;
            string targetWsName = _targetWorkspaceName;
            bool restoreConfirmed = _restoreConfirmed;
            Disarm();

            // Fast path: preventive focus --workspace already placed the new window directly in our empty workspace
            if (!string.IsNullOrEmpty(targetWsId) &&
                string.Equals(managed.ParentId, targetWsId, StringComparison.Ordinal))
            {
                return EmptyCommands;
            }

            // If GlazeWM focus already settled on our target workspace, landing elsewhere reflects an explicit
            // GlazeWM window_rule (e.g. move --workspace X) — do not override it.
            if (restoreConfirmed)
            {
                return EmptyCommands;
            }

            if (!IsSafeWorkspaceName(targetWsName))
                return EmptyCommands;

            string wsArg = FormatWorkspaceArg(targetWsName);
            return new[]
            {
                "command --id " + managed.WindowId + " move --workspace " + wsArg,
                "command focus --container-id " + managed.WindowId
            };
        }

        public void OnManualSmartFocusDirection()
        {
            Disarm();
        }

        private string[] TriggerRestoreAndPendingSpawn(long nowMs)
        {
            string targetWs = _targetWorkspaceName;
            if (!IsSafeWorkspaceName(targetWs))
            {
                Disarm();
                return EmptyCommands;
            }

            _state = LauncherGuardState.PendingSpawn;
            _armedLauncherHwnd = IntPtr.Zero;
            _armedLauncherPid = 0;
            _restoreSentAtMs = nowMs;
            _restoreConfirmed = false;
            _restoreRetried = false;
            _pendingDeadlineMs = nowMs + _pendingSpawnWindowMs;

            return new[] { "command focus --workspace " + FormatWorkspaceArg(targetWs) };
        }

        private void Disarm()
        {
            _state = LauncherGuardState.Idle;
            _targetWorkspaceId = null;
            _targetWorkspaceName = null;
            _armedLauncherHwnd = IntPtr.Zero;
            _armedLauncherPid = 0;
            _restoreSentAtMs = 0;
            _restoreConfirmed = false;
            _restoreRetried = false;
            _pendingDeadlineMs = 0;
        }

        private static bool IsSafeContainerId(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value[0] == '-')
                return false;

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'a' && c <= 'z') ||
                          (c >= 'A' && c <= 'Z') ||
                          (c >= '0' && c <= '9') ||
                          c == '-' || c == '_';
                if (!ok)
                    return false;
            }
            return true;
        }

        private static bool IsSafeWorkspaceName(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value[0] == '-')
                return false;

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '"' || c == '\'' || c == '\\' || c == '\r' || c == '\n' || c == '\0')
                    return false;
            }
            return true;
        }

        private static string FormatWorkspaceArg(string workspaceName)
        {
            for (int i = 0; i < workspaceName.Length; i++)
            {
                if (char.IsWhiteSpace(workspaceName[i]))
                    return "\"" + workspaceName + "\"";
            }
            return workspaceName;
        }
    }
}
