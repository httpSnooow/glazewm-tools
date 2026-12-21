using System;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace GlazeScratchpad
{
    public enum ScratchpadAction
    {
        Toggle,
        Stash
    }

    public sealed class ScratchpadOptions
    {
        public ScratchpadAction Action { get; set; }
        public string ScratchWorkspace { get; set; }
        public string Width { get; set; }
        public string Height { get; set; }
        public string SpawnCommand { get; set; }
        public string IpcUri { get; set; }
        public string StatePath { get; set; }
        public int SpawnTimeoutMs { get; set; }

        public static ScratchpadOptions CreateDefault()
        {
            return new ScratchpadOptions
            {
                Action = ScratchpadAction.Toggle,
                ScratchWorkspace = "S",
                Width = "72%",
                Height = "75%",
                SpawnCommand = "wezterm-gui",
                IpcUri = "ws://127.0.0.1:6123",
                StatePath = null,
                SpawnTimeoutMs = 3000
            };
        }

        public static ScratchpadOptions ParseArgs(string[] args)
        {
            ScratchpadOptions opts = CreateDefault();
            if (args == null)
                return opts;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrWhiteSpace(arg))
                    continue;

                if (string.Equals(arg, "toggle", StringComparison.OrdinalIgnoreCase))
                {
                    opts.Action = ScratchpadAction.Toggle;
                }
                else if (string.Equals(arg, "stash", StringComparison.OrdinalIgnoreCase))
                {
                    opts.Action = ScratchpadAction.Stash;
                }
                else if (string.Equals(arg, "--workspace", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    if (!string.IsNullOrWhiteSpace(val))
                        opts.ScratchWorkspace = val.Trim();
                }
                else if (string.Equals(arg, "--width", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    if (!string.IsNullOrWhiteSpace(val))
                        opts.Width = val.Trim();
                }
                else if (string.Equals(arg, "--height", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    if (!string.IsNullOrWhiteSpace(val))
                        opts.Height = val.Trim();
                }
                else if (string.Equals(arg, "--spawn", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    opts.SpawnCommand = string.IsNullOrWhiteSpace(val) ? null : val.Trim();
                }
                else if (string.Equals(arg, "--no-spawn", StringComparison.OrdinalIgnoreCase))
                {
                    opts.SpawnCommand = null;
                }
                else if (string.Equals(arg, "--uri", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    if (!string.IsNullOrWhiteSpace(val))
                        opts.IpcUri = val.Trim();
                }
                else if (string.Equals(arg, "--state", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    if (!string.IsNullOrWhiteSpace(val))
                        opts.StatePath = val.Trim();
                }
            }

            return opts;
        }
    }

    public sealed class WindowSnapshot
    {
        public string Id { get; private set; }
        public string WorkspaceName { get; private set; }
        public string StateType { get; private set; }
        public bool HasFocus { get; private set; }
        public string ProcessName { get; private set; }
        public string DisplayState { get; private set; }

        public WindowSnapshot(
            string id,
            string workspaceName,
            string stateType,
            bool hasFocus,
            string processName,
            string displayState)
        {
            Id = id;
            WorkspaceName = workspaceName;
            StateType = stateType;
            HasFocus = hasFocus;
            ProcessName = processName;
            DisplayState = displayState;
        }
    }

    public sealed class WorkspaceSnapshot
    {
        public string Name { get; private set; }
        public bool HasFocus { get; private set; }
        public bool IsDisplayed { get; private set; }
        public List<WindowSnapshot> Windows { get; private set; }

        public WorkspaceSnapshot(
            string name,
            bool hasFocus,
            bool isDisplayed,
            List<WindowSnapshot> windows)
        {
            Name = name;
            HasFocus = hasFocus;
            IsDisplayed = isDisplayed;
            Windows = windows ?? new List<WindowSnapshot>();
        }
    }

    public sealed class GlazeTreeSnapshot
    {
        public List<WorkspaceSnapshot> Workspaces { get; private set; }

        public GlazeTreeSnapshot(List<WorkspaceSnapshot> workspaces)
        {
            Workspaces = workspaces ?? new List<WorkspaceSnapshot>();
        }

        public WorkspaceSnapshot FindFocusedWorkspace()
        {
            for (int i = 0; i < Workspaces.Count; i++)
            {
                if (Workspaces[i].HasFocus)
                    return Workspaces[i];
            }

            for (int i = 0; i < Workspaces.Count; i++)
            {
                if (Workspaces[i].IsDisplayed)
                    return Workspaces[i];
            }

            return Workspaces.Count > 0 ? Workspaces[0] : null;
        }

        public WorkspaceSnapshot FindWorkspaceByName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            for (int i = 0; i < Workspaces.Count; i++)
            {
                if (string.Equals(Workspaces[i].Name, name, StringComparison.Ordinal))
                    return Workspaces[i];
            }

            return null;
        }

        public WindowSnapshot FindWindowById(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            for (int i = 0; i < Workspaces.Count; i++)
            {
                List<WindowSnapshot> windows = Workspaces[i].Windows;
                for (int j = 0; j < windows.Count; j++)
                {
                    if (string.Equals(windows[j].Id, id, StringComparison.Ordinal))
                        return windows[j];
                }
            }

            return null;
        }

        public WindowSnapshot FindFocusedWindowIn(WorkspaceSnapshot workspace)
        {
            if (workspace == null)
                return null;

            for (int i = 0; i < workspace.Windows.Count; i++)
            {
                if (workspace.Windows[i].HasFocus)
                    return workspace.Windows[i];
            }

            return null;
        }

        public HashSet<string> CollectAllWindowIds()
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Workspaces.Count; i++)
            {
                List<WindowSnapshot> windows = Workspaces[i].Windows;
                for (int j = 0; j < windows.Count; j++)
                {
                    if (!string.IsNullOrEmpty(windows[j].Id))
                        ids.Add(windows[j].Id);
                }
            }
            return ids;
        }
    }

    public sealed class ScratchpadState
    {
        public string ActiveWindowId { get; set; }
        public string PreviousFocusId { get; set; }
        public List<string> Stack { get; set; }

        public ScratchpadState()
        {
            Stack = new List<string>();
        }

        public ScratchpadState Clone()
        {
            ScratchpadState copy = new ScratchpadState
            {
                ActiveWindowId = ActiveWindowId,
                PreviousFocusId = PreviousFocusId
            };
            if (Stack != null)
                copy.Stack.AddRange(Stack);
            return copy;
        }
    }

    public sealed class ScratchpadPlan
    {
        public List<string> Commands { get; private set; }
        public ScratchpadState NextState { get; private set; }
        public bool ShouldSpawn { get; private set; }
        public string SpawnCommand { get; private set; }

        public ScratchpadPlan(
            List<string> commands,
            ScratchpadState nextState,
            bool shouldSpawn = false,
            string spawnCommand = null)
        {
            Commands = commands ?? new List<string>();
            NextState = nextState ?? new ScratchpadState();
            ShouldSpawn = shouldSpawn;
            SpawnCommand = spawnCommand;
        }
    }

    public static class GlazeTreeParser
    {
        public static GlazeTreeSnapshot ParseMonitorsResponse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 8 * 1024 * 1024;
                Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null)
                    return null;

                bool success;
                if (!TryGetBool(root, "success", out success) || !success)
                    return null;

                Dictionary<string, object> data = GetDict(root, "data");
                if (data == null)
                    return null;

                ArrayList monitors = GetList(data, "monitors");
                if (monitors == null)
                    return null;

                List<WorkspaceSnapshot> workspaces = new List<WorkspaceSnapshot>();
                for (int i = 0; i < monitors.Count; i++)
                {
                    Dictionary<string, object> monitor = monitors[i] as Dictionary<string, object>;
                    if (monitor == null)
                        continue;

                    ArrayList monChildren = GetList(monitor, "children");
                    if (monChildren == null)
                        continue;

                    for (int j = 0; j < monChildren.Count; j++)
                    {
                        Dictionary<string, object> wsDict = monChildren[j] as Dictionary<string, object>;
                        if (wsDict == null)
                            continue;

                        string type = GetString(wsDict, "type");
                        if (!string.Equals(type, "workspace", StringComparison.Ordinal))
                            continue;

                        string name = GetString(wsDict, "name");
                        if (string.IsNullOrWhiteSpace(name))
                            continue;

                        bool hasFocus;
                        TryGetBool(wsDict, "hasFocus", out hasFocus);
                        bool isDisplayed;
                        TryGetBool(wsDict, "isDisplayed", out isDisplayed);

                        List<WindowSnapshot> windows = new List<WindowSnapshot>();
                        CollectWindowsRecursive(GetList(wsDict, "children"), name, windows);
                        workspaces.Add(new WorkspaceSnapshot(name, hasFocus, isDisplayed, windows));
                    }
                }

                return new GlazeTreeSnapshot(workspaces);
            }
            catch
            {
                return null;
            }
        }

        public static string TryParseManagedWindowId(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 4 * 1024 * 1024;
                Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null)
                    return null;

                if (!string.Equals(GetString(root, "messageType"), "event_subscription", StringComparison.Ordinal))
                    return null;

                Dictionary<string, object> data = GetDict(root, "data");
                if (data == null)
                    return null;

                if (!string.Equals(GetString(data, "eventType"), "window_managed", StringComparison.Ordinal))
                    return null;

                Dictionary<string, object> managed = GetDict(data, "managedWindow");
                if (managed == null)
                    return null;

                if (!string.Equals(GetString(managed, "type"), "window", StringComparison.Ordinal))
                    return null;

                string id = GetString(managed, "id");
                return string.IsNullOrWhiteSpace(id) ? null : id;
            }
            catch
            {
                return null;
            }
        }

        private static void CollectWindowsRecursive(ArrayList children, string wsName, List<WindowSnapshot> output)
        {
            if (children == null)
                return;

            for (int i = 0; i < children.Count; i++)
            {
                Dictionary<string, object> node = children[i] as Dictionary<string, object>;
                if (node == null)
                    continue;

                string type = GetString(node, "type");
                if (string.Equals(type, "window", StringComparison.Ordinal))
                {
                    string id = GetString(node, "id");
                    if (string.IsNullOrWhiteSpace(id))
                        continue;

                    bool hasFocus;
                    TryGetBool(node, "hasFocus", out hasFocus);
                    string processName = GetString(node, "processName");
                    string displayState = GetString(node, "displayState");
                    string stateType = null;
                    Dictionary<string, object> state = GetDict(node, "state");
                    if (state != null)
                        stateType = GetString(state, "type");

                    output.Add(new WindowSnapshot(id, wsName, stateType, hasFocus, processName, displayState));
                }
                else
                {
                    ArrayList nested = GetList(node, "children");
                    if (nested != null)
                        CollectWindowsRecursive(nested, wsName, output);
                }
            }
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

        private static bool TryGetBool(Dictionary<string, object> dict, string key, out bool result)
        {
            result = false;
            object value;
            if (dict.TryGetValue(key, out value) && value is bool)
            {
                result = (bool)value;
                return true;
            }
            return false;
        }
    }

    public static class ScratchpadStateCodec
    {
        public static string Serialize(ScratchpadState state)
        {
            ScratchpadState safe = state ?? new ScratchpadState();
            Dictionary<string, object> map = new Dictionary<string, object>
            {
                { "activeWindowId", safe.ActiveWindowId },
                { "previousFocusId", safe.PreviousFocusId },
                { "stack", safe.Stack ?? new List<string>() }
            };
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            return serializer.Serialize(map);
        }

        public static ScratchpadState Deserialize(string json)
        {
            ScratchpadState state = new ScratchpadState();
            if (string.IsNullOrWhiteSpace(json))
                return state;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> map = serializer.Deserialize<Dictionary<string, object>>(json);
                if (map == null)
                    return state;

                object activeObj;
                if (map.TryGetValue("activeWindowId", out activeObj) && activeObj is string && !string.IsNullOrWhiteSpace((string)activeObj))
                    state.ActiveWindowId = (string)activeObj;

                object prevObj;
                if (map.TryGetValue("previousFocusId", out prevObj) && prevObj is string && !string.IsNullOrWhiteSpace((string)prevObj))
                    state.PreviousFocusId = (string)prevObj;

                object stackObj;
                if (map.TryGetValue("stack", out stackObj))
                {
                    ArrayList list = stackObj as ArrayList;
                    if (list != null)
                    {
                        for (int i = 0; i < list.Count; i++)
                        {
                            string id = list[i] as string;
                            if (!string.IsNullOrWhiteSpace(id) && !state.Stack.Contains(id))
                                state.Stack.Add(id);
                        }
                    }
                }
            }
            catch
            {
                return new ScratchpadState();
            }

            return state;
        }
    }
}
