using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace GlazeWindowAnimations
{
    public sealed class WindowNode
    {
        public string Id { get; private set; }
        public IntPtr Handle { get; private set; }
        public string ProcessName { get; private set; }
        public string StateType { get; private set; }
        public string DisplayState { get; private set; }
        public bool HasFocus { get; private set; }
        public IntRect Bounds { get; private set; }

        public bool IsTiling
        {
            get { return string.Equals(StateType, "tiling", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsFloating
        {
            get { return string.Equals(StateType, "floating", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsMinimized
        {
            get { return string.Equals(StateType, "minimized", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsShown
        {
            get
            {
                return string.Equals(DisplayState, "shown", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(DisplayState, "showing", StringComparison.OrdinalIgnoreCase);
            }
        }

        public WindowNode(
            string id,
            IntPtr handle,
            string processName,
            string stateType,
            string displayState,
            bool hasFocus,
            IntRect bounds)
        {
            Id = id ?? string.Empty;
            Handle = handle;
            ProcessName = processName ?? string.Empty;
            StateType = stateType ?? string.Empty;
            DisplayState = displayState ?? string.Empty;
            HasFocus = hasFocus;
            Bounds = bounds;
        }
    }

    public sealed class WorkspaceNode
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public bool HasFocus { get; private set; }
        public bool IsDisplayed { get; private set; }
        public List<WindowNode> Windows { get; private set; }

        public WorkspaceNode(string id, string name, bool hasFocus, bool isDisplayed, List<WindowNode> windows)
        {
            Id = id ?? string.Empty;
            Name = name ?? string.Empty;
            HasFocus = hasFocus;
            IsDisplayed = isDisplayed;
            Windows = windows ?? new List<WindowNode>();
        }

        public WindowNode FindFocusedWindow()
        {
            for (int i = 0; i < Windows.Count; i++)
            {
                if (Windows[i].HasFocus)
                    return Windows[i];
            }
            return null;
        }
    }

    public sealed class MonitorNode
    {
        public string Id { get; private set; }
        public bool HasFocus { get; private set; }
        public IntRect Bounds { get; private set; }
        public List<WorkspaceNode> Workspaces { get; private set; }

        public MonitorNode(string id, bool hasFocus, IntRect bounds, List<WorkspaceNode> workspaces)
        {
            Id = id ?? string.Empty;
            HasFocus = hasFocus;
            Bounds = bounds;
            Workspaces = workspaces ?? new List<WorkspaceNode>();
        }

        public WorkspaceNode FindDisplayedWorkspace()
        {
            for (int i = 0; i < Workspaces.Count; i++)
            {
                if (Workspaces[i].IsDisplayed)
                    return Workspaces[i];
            }
            for (int i = 0; i < Workspaces.Count; i++)
            {
                if (Workspaces[i].HasFocus)
                    return Workspaces[i];
            }
            return null;
        }
    }

    public sealed class GlazeTree
    {
        public List<MonitorNode> Monitors { get; private set; }

        public GlazeTree(List<MonitorNode> monitors)
        {
            Monitors = monitors ?? new List<MonitorNode>();
        }

        public MonitorNode FindFocusedMonitor()
        {
            for (int i = 0; i < Monitors.Count; i++)
            {
                if (Monitors[i].HasFocus)
                    return Monitors[i];
            }
            for (int i = 0; i < Monitors.Count; i++)
            {
                WorkspaceNode ws = Monitors[i].FindDisplayedWorkspace();
                if (ws != null && (ws.HasFocus || ws.FindFocusedWindow() != null))
                    return Monitors[i];
            }
            return null;
        }

        public WindowNode FindWindowByHandle(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return null;

            for (int m = 0; m < Monitors.Count; m++)
            {
                List<WorkspaceNode> workspaces = Monitors[m].Workspaces;
                for (int w = 0; w < workspaces.Count; w++)
                {
                    List<WindowNode> windows = workspaces[w].Windows;
                    for (int i = 0; i < windows.Count; i++)
                    {
                        if (windows[i].Handle == hwnd)
                            return windows[i];
                    }
                }
            }
            return null;
        }

        public WindowNode FindWindowById(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            for (int m = 0; m < Monitors.Count; m++)
            {
                List<WorkspaceNode> workspaces = Monitors[m].Workspaces;
                for (int w = 0; w < workspaces.Count; w++)
                {
                    List<WindowNode> windows = workspaces[w].Windows;
                    for (int i = 0; i < windows.Count; i++)
                    {
                        if (string.Equals(windows[i].Id, id, StringComparison.Ordinal))
                            return windows[i];
                    }
                }
            }
            return null;
        }
    }

    public static class GlazeMonitorsParser
    {
        public static GlazeTree Parse(string json)
        {
            List<MonitorNode> monitors = new List<MonitorNode>();
            if (string.IsNullOrWhiteSpace(json))
                return new GlazeTree(monitors);

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 16 * 1024 * 1024;
                Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null)
                    return new GlazeTree(monitors);

                Dictionary<string, object> data = GetDict(root, "data") ?? root;
                IEnumerable monitorsRaw = GetArray(data, "monitors");
                if (monitorsRaw == null)
                    return new GlazeTree(monitors);

                foreach (object monObj in monitorsRaw)
                {
                    Dictionary<string, object> monDict = monObj as Dictionary<string, object>;
                    if (monDict == null)
                        continue;

                    MonitorNode mon = ParseMonitor(monDict);
                    if (mon != null)
                        monitors.Add(mon);
                }
            }
            catch
            {
                return new GlazeTree(new List<MonitorNode>());
            }

            return new GlazeTree(monitors);
        }

        private static MonitorNode ParseMonitor(Dictionary<string, object> dict)
        {
            string id = GetString(dict, "id");
            bool hasFocus = GetBool(dict, "hasFocus");
            IntRect bounds = new IntRect(
                GetInt(dict, "x"),
                GetInt(dict, "y"),
                GetInt(dict, "width"),
                GetInt(dict, "height"));

            List<WorkspaceNode> workspaces = new List<WorkspaceNode>();
            IEnumerable children = GetArray(dict, "children");
            if (children != null)
            {
                foreach (object childObj in children)
                {
                    Dictionary<string, object> wsDict = childObj as Dictionary<string, object>;
                    if (wsDict == null)
                        continue;

                    string childType = GetString(wsDict, "type");
                    if (!string.IsNullOrEmpty(childType) && !string.Equals(childType, "workspace", StringComparison.OrdinalIgnoreCase))
                        continue;

                    workspaces.Add(ParseWorkspace(wsDict));
                }
            }

            return new MonitorNode(id, hasFocus, bounds, workspaces);
        }

        private static WorkspaceNode ParseWorkspace(Dictionary<string, object> dict)
        {
            string id = GetString(dict, "id");
            string name = GetString(dict, "name");
            bool hasFocus = GetBool(dict, "hasFocus");
            bool isDisplayed = GetBool(dict, "isDisplayed");

            List<WindowNode> windows = new List<WindowNode>();
            CollectWindows(dict, windows);
            return new WorkspaceNode(id, name, hasFocus, isDisplayed, windows);
        }

        private static void CollectWindows(Dictionary<string, object> container, List<WindowNode> output)
        {
            IEnumerable children = GetArray(container, "children");
            if (children == null)
                return;

            foreach (object childObj in children)
            {
                Dictionary<string, object> child = childObj as Dictionary<string, object>;
                if (child == null)
                    continue;

                string type = GetString(child, "type");
                if (string.Equals(type, "window", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(ParseWindow(child));
                }
                else
                {
                    CollectWindows(child, output);
                }
            }
        }

        private static WindowNode ParseWindow(Dictionary<string, object> dict)
        {
            string id = GetString(dict, "id");
            long handleLong = GetLong(dict, "handle");
            IntPtr handle = handleLong != 0 ? new IntPtr(handleLong) : IntPtr.Zero;
            string processName = GetString(dict, "processName");
            string displayState = GetString(dict, "displayState");
            bool hasFocus = GetBool(dict, "hasFocus");

            string stateType = string.Empty;
            Dictionary<string, object> stateDict = GetDict(dict, "state");
            if (stateDict != null)
                stateType = GetString(stateDict, "type");

            IntRect bounds = new IntRect(
                GetInt(dict, "x"),
                GetInt(dict, "y"),
                GetInt(dict, "width"),
                GetInt(dict, "height"));

            return new WindowNode(id, handle, processName, stateType, displayState, hasFocus, bounds);
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val))
                return val as Dictionary<string, object>;
            return null;
        }

        private static IEnumerable GetArray(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && !(val is string))
                return val as IEnumerable;
            return null;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
                return Convert.ToString(val, CultureInfo.InvariantCulture);
            return string.Empty;
        }

        private static bool GetBool(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val is bool)
                return (bool)val;
            return false;
        }

        private static int GetInt(Dictionary<string, object> dict, string key)
        {
            return (int)GetLong(dict, key);
        }

        private static long GetLong(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict == null || !dict.TryGetValue(key, out val) || val == null)
                return 0;

            if (val is int) return (int)val;
            if (val is long) return (long)val;
            if (val is double) return (long)Math.Round((double)val, MidpointRounding.AwayFromZero);
            if (val is decimal) return (long)Math.Round((decimal)val, MidpointRounding.AwayFromZero);

            long parsed;
            if (long.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return 0;
        }
    }
}
