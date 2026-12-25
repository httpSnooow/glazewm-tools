using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace GlazeSmartFocus
{
    public enum FocusDirection
    {
        Left = 1,
        Right = 2,
        Up = 3,
        Down = 4
    }

    public sealed class SmartFocusOptions
    {
        public bool DaemonMode { get; set; }
        public FocusDirection? Direction { get; set; }
        public string IpcUri { get; set; }
        public List<string> LauncherProcesses { get; set; }
        public bool DisableLauncherGuard { get; set; }

        public static SmartFocusOptions CreateDefault()
        {
            List<string> defaultLaunchers = new List<string>(1);
            defaultLaunchers.Add("Flow.Launcher");
            return new SmartFocusOptions
            {
                DaemonMode = true,
                Direction = null,
                IpcUri = "ws://127.0.0.1:6123",
                LauncherProcesses = defaultLaunchers,
                DisableLauncherGuard = false
            };
        }

        public static SmartFocusOptions ParseArgs(string[] args)
        {
            SmartFocusOptions opts = CreateDefault();
            if (args == null || args.Length == 0)
                return opts;

            bool customLaunchersSpecified = false;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrWhiteSpace(arg))
                    continue;

                FocusDirection parsedDir;
                if (string.Equals(arg, "--daemon", StringComparison.OrdinalIgnoreCase))
                {
                    opts.DaemonMode = true;
                }
                else if (string.Equals(arg, "--uri", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string val = args[++i];
                    if (!string.IsNullOrWhiteSpace(val))
                        opts.IpcUri = val.Trim();
                }
                else if (string.Equals(arg, "--launcher-process", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string raw = args[++i];
                    if (!customLaunchersSpecified)
                    {
                        opts.LauncherProcesses.Clear();
                        customLaunchersSpecified = true;
                    }
                    AddNormalizedLauncherProcesses(opts.LauncherProcesses, raw);
                }
                else if (string.Equals(arg, "--no-launcher-guard", StringComparison.OrdinalIgnoreCase))
                {
                    opts.DisableLauncherGuard = true;
                }
                else if (TryParseDirection(arg, out parsedDir))
                {
                    opts.Direction = parsedDir;
                    opts.DaemonMode = false;
                }
            }

            return opts;
        }

        private static void AddNormalizedLauncherProcesses(List<string> target, string rawCsv)
        {
            if (string.IsNullOrWhiteSpace(rawCsv))
                return;

            string[] parts = rawCsv.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string normalized = NormalizeProcessName(parts[i]);
                if (string.IsNullOrEmpty(normalized))
                    continue;

                bool exists = false;
                for (int j = 0; j < target.Count; j++)
                {
                    if (string.Equals(target[j], normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                    target.Add(normalized);
            }
        }

        public static string NormalizeProcessName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            string trimmed = value.Trim();
            int slash = trimmed.LastIndexOf('\\');
            int fwdSlash = trimmed.LastIndexOf('/');
            int sep = slash > fwdSlash ? slash : fwdSlash;
            if (sep >= 0)
            {
                if (sep + 1 >= trimmed.Length)
                    return null;
                trimmed = trimmed.Substring(sep + 1);
            }

            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                if (trimmed.Length <= 4)
                    return null;
                trimmed = trimmed.Substring(0, trimmed.Length - 4);
            }

            return trimmed.Length > 0 ? trimmed : null;
        }

        public static bool TryParseDirection(string value, out FocusDirection direction)
        {
            direction = FocusDirection.Left;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            string trimmed = value.Trim();
            if (string.Equals(trimmed, "left", StringComparison.OrdinalIgnoreCase))
            {
                direction = FocusDirection.Left;
                return true;
            }
            if (string.Equals(trimmed, "right", StringComparison.OrdinalIgnoreCase))
            {
                direction = FocusDirection.Right;
                return true;
            }
            if (string.Equals(trimmed, "up", StringComparison.OrdinalIgnoreCase))
            {
                direction = FocusDirection.Up;
                return true;
            }
            if (string.Equals(trimmed, "down", StringComparison.OrdinalIgnoreCase))
            {
                direction = FocusDirection.Down;
                return true;
            }

            return false;
        }

        public static string DirectionToCliArg(FocusDirection direction)
        {
            switch (direction)
            {
                case FocusDirection.Left: return "left";
                case FocusDirection.Right: return "right";
                case FocusDirection.Up: return "up";
                case FocusDirection.Down: return "down";
                default: return "left";
            }
        }
    }

    public sealed class WindowNode
    {
        public string Id { get; private set; }
        public string StateType { get; private set; }
        public bool HasFocus { get; private set; }
        public int X { get; private set; }
        public int Y { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public string DisplayState { get; private set; }

        public float CenterX { get { return X + Width * 0.5f; } }
        public float CenterY { get { return Y + Height * 0.5f; } }
        public int Right { get { return X + Width; } }
        public int Bottom { get { return Y + Height; } }

        public bool IsMinimized
        {
            get { return string.Equals(StateType, "minimized", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsFloating
        {
            get { return string.Equals(StateType, "floating", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsTiling
        {
            get { return string.Equals(StateType, "tiling", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsFullscreen
        {
            get { return string.Equals(StateType, "fullscreen", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsVisible
        {
            get { return !IsMinimized; }
        }

        public WindowNode(
            string id,
            string stateType,
            bool hasFocus,
            int x,
            int y,
            int width,
            int height,
            string displayState)
        {
            Id = id;
            StateType = stateType;
            HasFocus = hasFocus;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            DisplayState = displayState;
        }
    }

    public sealed class WorkspaceNode
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public bool HasFocus { get; private set; }
        public bool IsDisplayed { get; private set; }
        public List<string> FocusOrder { get; private set; }
        public List<WindowNode> Windows { get; private set; }

        public WorkspaceNode(
            string id,
            string name,
            bool hasFocus,
            bool isDisplayed,
            List<string> focusOrder,
            List<WindowNode> windows)
        {
            Id = id;
            Name = name;
            HasFocus = hasFocus;
            IsDisplayed = isDisplayed;
            FocusOrder = focusOrder ?? new List<string>();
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

        public WindowNode FindWindowById(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            for (int i = 0; i < Windows.Count; i++)
            {
                if (string.Equals(Windows[i].Id, id, StringComparison.Ordinal))
                    return Windows[i];
            }
            return null;
        }

        public int GetFocusRank(string windowId)
        {
            if (string.IsNullOrEmpty(windowId))
                return int.MaxValue;

            for (int i = 0; i < FocusOrder.Count; i++)
            {
                if (string.Equals(FocusOrder[i], windowId, StringComparison.Ordinal))
                    return i;
            }
            return int.MaxValue;
        }
    }

    public sealed class MonitorNode
    {
        public string Id { get; private set; }
        public bool HasFocus { get; private set; }
        public int X { get; private set; }
        public int Y { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public List<WorkspaceNode> Workspaces { get; private set; }

        public int Right { get { return X + Width; } }
        public int Bottom { get { return Y + Height; } }

        public MonitorNode(
            string id,
            bool hasFocus,
            int x,
            int y,
            int width,
            int height,
            List<WorkspaceNode> workspaces)
        {
            Id = id;
            HasFocus = hasFocus;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Workspaces = workspaces ?? new List<WorkspaceNode>();
        }

        public WorkspaceNode GetDisplayedWorkspace()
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
            return Workspaces.Count > 0 ? Workspaces[0] : null;
        }
    }

    public sealed class GlazeTree
    {
        public List<MonitorNode> Monitors { get; private set; }

        public GlazeTree(List<MonitorNode> monitors)
        {
            Monitors = monitors ?? new List<MonitorNode>();
        }

        public bool TryFindFocusedLocation(out MonitorNode monitor, out WorkspaceNode workspace, out WindowNode window)
        {
            monitor = null;
            workspace = null;
            window = null;

            for (int i = 0; i < Monitors.Count; i++)
            {
                MonitorNode m = Monitors[i];
                for (int j = 0; j < m.Workspaces.Count; j++)
                {
                    WorkspaceNode ws = m.Workspaces[j];
                    WindowNode focusedWin = ws.FindFocusedWindow();
                    if (focusedWin != null)
                    {
                        monitor = m;
                        workspace = ws;
                        window = focusedWin;
                        return true;
                    }
                }
            }

            for (int i = 0; i < Monitors.Count; i++)
            {
                MonitorNode m = Monitors[i];
                for (int j = 0; j < m.Workspaces.Count; j++)
                {
                    WorkspaceNode ws = m.Workspaces[j];
                    if (ws.HasFocus)
                    {
                        monitor = m;
                        workspace = ws;
                        return true;
                    }
                }
            }

            for (int i = 0; i < Monitors.Count; i++)
            {
                MonitorNode m = Monitors[i];
                if (m.HasFocus)
                {
                    monitor = m;
                    workspace = m.GetDisplayedWorkspace();
                    return workspace != null;
                }
            }

            return false;
        }
    }

    public static class GlazeMonitorsParser
    {
        public static GlazeTree Parse(string json)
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

                ArrayList rawMonitors = GetList(data, "monitors");
                if (rawMonitors == null)
                    return null;

                List<MonitorNode> monitors = new List<MonitorNode>(rawMonitors.Count);
                for (int i = 0; i < rawMonitors.Count; i++)
                {
                    Dictionary<string, object> monDict = rawMonitors[i] as Dictionary<string, object>;
                    if (monDict == null)
                        continue;

                    string monId = GetString(monDict, "id");
                    if (string.IsNullOrWhiteSpace(monId))
                        continue;

                    bool monFocus;
                    TryGetBool(monDict, "hasFocus", out monFocus);
                    int mx = GetInt(monDict, "x");
                    int my = GetInt(monDict, "y");
                    int mw = GetInt(monDict, "width");
                    int mh = GetInt(monDict, "height");

                    List<WorkspaceNode> workspaces = new List<WorkspaceNode>();
                    ArrayList monChildren = GetList(monDict, "children");
                    if (monChildren != null)
                    {
                        for (int j = 0; j < monChildren.Count; j++)
                        {
                            Dictionary<string, object> wsDict = monChildren[j] as Dictionary<string, object>;
                            if (wsDict == null)
                                continue;

                            if (!string.Equals(GetString(wsDict, "type"), "workspace", StringComparison.Ordinal))
                                continue;

                            string wsId = GetString(wsDict, "id");
                            string wsName = GetString(wsDict, "name");
                            if (string.IsNullOrWhiteSpace(wsId) || string.IsNullOrWhiteSpace(wsName))
                                continue;

                            bool wsFocus;
                            TryGetBool(wsDict, "hasFocus", out wsFocus);
                            bool isDisplayed;
                            TryGetBool(wsDict, "isDisplayed", out isDisplayed);

                            List<WindowNode> windows = new List<WindowNode>();
                            List<string> focusOrder = new List<string>();
                            CollectContainerSubtree(wsDict, windows, focusOrder);

                            workspaces.Add(new WorkspaceNode(wsId, wsName, wsFocus, isDisplayed, focusOrder, windows));
                        }
                    }

                    monitors.Add(new MonitorNode(monId, monFocus, mx, my, mw, mh, workspaces));
                }

                return new GlazeTree(monitors);
            }
            catch
            {
                return null;
            }
        }

        private static void CollectContainerSubtree(
            Dictionary<string, object> containerDict,
            List<WindowNode> windows,
            List<string> flatFocusOrder)
        {
            ArrayList children = GetList(containerDict, "children");
            if (children == null || children.Count == 0)
                return;

            Dictionary<string, Dictionary<string, object>> byId =
                new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            List<Dictionary<string, object>> orderedChildren = new List<Dictionary<string, object>>(children.Count);

            for (int i = 0; i < children.Count; i++)
            {
                Dictionary<string, object> child = children[i] as Dictionary<string, object>;
                if (child == null)
                    continue;

                orderedChildren.Add(child);
                string cid = GetString(child, "id");
                if (!string.IsNullOrWhiteSpace(cid) && !byId.ContainsKey(cid))
                    byId[cid] = child;

                string type = GetString(child, "type");
                if (string.Equals(type, "window", StringComparison.Ordinal))
                {
                    WindowNode win = ParseWindow(child);
                    if (win != null)
                        windows.Add(win);
                }
            }

            // Traverse in childFocusOrder so nested split containers produce exact descendant focus order
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            ArrayList rawFocusOrder = GetList(containerDict, "childFocusOrder");
            if (rawFocusOrder != null)
            {
                for (int i = 0; i < rawFocusOrder.Count; i++)
                {
                    string fid = rawFocusOrder[i] as string;
                    if (string.IsNullOrWhiteSpace(fid) || !visited.Add(fid))
                        continue;

                    Dictionary<string, object> child;
                    if (!byId.TryGetValue(fid, out child))
                        continue;

                    AppendFocusOrderForChild(child, windows, flatFocusOrder);
                }
            }

            // Append any children not listed in childFocusOrder
            for (int i = 0; i < orderedChildren.Count; i++)
            {
                Dictionary<string, object> child = orderedChildren[i];
                string cid = GetString(child, "id");
                if (!string.IsNullOrWhiteSpace(cid) && !visited.Add(cid))
                    continue;

                AppendFocusOrderForChild(child, windows, flatFocusOrder);
            }
        }

        private static void AppendFocusOrderForChild(
            Dictionary<string, object> child,
            List<WindowNode> windows,
            List<string> flatFocusOrder)
        {
            string type = GetString(child, "type");
            if (string.Equals(type, "window", StringComparison.Ordinal))
            {
                string wid = GetString(child, "id");
                if (!string.IsNullOrWhiteSpace(wid))
                    flatFocusOrder.Add(wid);
            }
            else
            {
                CollectContainerSubtree(child, windows, flatFocusOrder);
            }
        }

        private static WindowNode ParseWindow(Dictionary<string, object> node)
        {
            string id = GetString(node, "id");
            if (string.IsNullOrWhiteSpace(id))
                return null;

            bool hasFocus;
            TryGetBool(node, "hasFocus", out hasFocus);
            int x = GetInt(node, "x");
            int y = GetInt(node, "y");
            int w = GetInt(node, "width");
            int h = GetInt(node, "height");
            string displayState = GetString(node, "displayState");
            string stateType = null;
            Dictionary<string, object> state = GetDict(node, "state");
            if (state != null)
                stateType = GetString(state, "type");

            return new WindowNode(id, stateType, hasFocus, x, y, w, h, displayState);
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

        private static int GetInt(Dictionary<string, object> dict, string key)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null || value is bool)
                return 0;

            try
            {
                double num = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(num) || double.IsInfinity(num))
                    return 0;
                return (int)Math.Round(num);
            }
            catch
            {
                return 0;
            }
        }
    }
}
