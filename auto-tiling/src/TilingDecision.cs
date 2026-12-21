using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace GlazeAutoTiling
{
    public enum TilingDirection
    {
        Horizontal,
        Vertical
    }

    public enum IpcMessageKind
    {
        Ignore,
        EvaluateContainer,
        QueryFocused
    }

    public sealed class ContainerSnapshot
    {
        public string Id { get; private set; }
        public string Type { get; private set; }
        public string StateType { get; private set; }
        public bool HasFocus { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }

        public ContainerSnapshot(
            string id,
            string type,
            string stateType,
            bool hasFocus,
            int width,
            int height)
        {
            Id = id;
            Type = type;
            StateType = stateType;
            HasFocus = hasFocus;
            Width = width;
            Height = height;
        }
    }

    public sealed class IpcParsedMessage
    {
        public static readonly IpcParsedMessage Ignored = new IpcParsedMessage(IpcMessageKind.Ignore, null);
        public static readonly IpcParsedMessage QueryFocusedMessage = new IpcParsedMessage(IpcMessageKind.QueryFocused, null);

        public IpcMessageKind Kind { get; private set; }
        public ContainerSnapshot Container { get; private set; }

        public IpcParsedMessage(IpcMessageKind kind, ContainerSnapshot container)
        {
            Kind = kind;
            Container = container;
        }
    }

    public sealed class TilingCommand
    {
        public string ContainerId { get; private set; }
        public TilingDirection Direction { get; private set; }

        public TilingCommand(string containerId, TilingDirection direction)
        {
            ContainerId = containerId;
            Direction = direction;
        }

        public string ToIpcCommand()
        {
            string dirText = Direction == TilingDirection.Horizontal ? "horizontal" : "vertical";
            return "command --id " + ContainerId + " set-tiling-direction " + dirText;
        }
    }

    public static class IpcMessageParser
    {
        public static IpcParsedMessage Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return IpcParsedMessage.Ignored;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 4 * 1024 * 1024;
                Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null)
                    return IpcParsedMessage.Ignored;

                string messageType = GetString(root, "messageType");
                Dictionary<string, object> data = GetDict(root, "data");
                if (data == null)
                    return IpcParsedMessage.Ignored;

                if (string.Equals(messageType, "event_subscription", StringComparison.Ordinal))
                {
                    return ParseEvent(data);
                }

                if (string.Equals(messageType, "client_response", StringComparison.Ordinal))
                {
                    return ParseClientResponse(root, data);
                }

                return IpcParsedMessage.Ignored;
            }
            catch
            {
                return IpcParsedMessage.Ignored;
            }
        }

        private static IpcParsedMessage ParseEvent(Dictionary<string, object> data)
        {
            string eventType = GetString(data, "eventType");
            if (string.IsNullOrEmpty(eventType))
                return IpcParsedMessage.Ignored;

            if (string.Equals(eventType, "focus_changed", StringComparison.Ordinal) ||
                string.Equals(eventType, "focused_container_moved", StringComparison.Ordinal))
            {
                ContainerSnapshot container = ParseContainer(GetDict(data, "focusedContainer"));
                return container != null
                    ? new IpcParsedMessage(IpcMessageKind.EvaluateContainer, container)
                    : IpcParsedMessage.Ignored;
            }

            if (string.Equals(eventType, "window_managed", StringComparison.Ordinal))
            {
                ContainerSnapshot managed = ParseContainer(GetDict(data, "managedWindow"));
                if (managed == null)
                    return IpcParsedMessage.Ignored;

                if (!string.Equals(managed.Type, "window", StringComparison.Ordinal) ||
                    !string.Equals(managed.StateType, "tiling", StringComparison.Ordinal))
                {
                    return IpcParsedMessage.Ignored;
                }

                return managed.HasFocus
                    ? new IpcParsedMessage(IpcMessageKind.EvaluateContainer, managed)
                    : IpcParsedMessage.QueryFocusedMessage;
            }

            if (string.Equals(eventType, "window_unmanaged", StringComparison.Ordinal) ||
                string.Equals(eventType, "workspace_activated", StringComparison.Ordinal) ||
                string.Equals(eventType, "workspace_updated", StringComparison.Ordinal) ||
                string.Equals(eventType, "monitor_updated", StringComparison.Ordinal))
            {
                return IpcParsedMessage.QueryFocusedMessage;
            }

            return IpcParsedMessage.Ignored;
        }

        private static IpcParsedMessage ParseClientResponse(
            Dictionary<string, object> root,
            Dictionary<string, object> data)
        {
            string clientMessage = GetString(root, "clientMessage");
            if (!string.Equals(clientMessage, "query focused", StringComparison.Ordinal))
                return IpcParsedMessage.Ignored;

            bool success;
            if (!TryGetBool(root, "success", out success) || !success)
                return IpcParsedMessage.Ignored;

            ContainerSnapshot focused = ParseContainer(GetDict(data, "focused"));
            return focused != null
                ? new IpcParsedMessage(IpcMessageKind.EvaluateContainer, focused)
                : IpcParsedMessage.Ignored;
        }

        private static ContainerSnapshot ParseContainer(Dictionary<string, object> dict)
        {
            if (dict == null)
                return null;

            string id = GetString(dict, "id");
            string type = GetString(dict, "type");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(type))
                return null;

            int width;
            int height;
            if (!TryGetInt(dict, "width", out width) || !TryGetInt(dict, "height", out height))
                return null;

            string stateType = null;
            Dictionary<string, object> state = GetDict(dict, "state");
            if (state != null)
            {
                stateType = GetString(state, "type");
            }

            bool hasFocus;
            TryGetBool(dict, "hasFocus", out hasFocus);

            return new ContainerSnapshot(id, type, stateType, hasFocus, width, height);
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

        private static bool TryGetInt(Dictionary<string, object> dict, string key, out int result)
        {
            result = 0;
            object value;
            if (!dict.TryGetValue(key, out value) || value == null || value is bool)
                return false;

            try
            {
                double num = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(num) || double.IsInfinity(num) || num < int.MinValue || num > int.MaxValue)
                    return false;
                result = (int)Math.Round(num);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public sealed class AutoTilerEngine
    {
        private string _lastContainerId;
        private int _lastWidth;
        private int _lastHeight;

        public void Reset()
        {
            _lastContainerId = null;
            _lastWidth = 0;
            _lastHeight = 0;
        }

        public TilingCommand Process(ContainerSnapshot container)
        {
            if (container == null)
                return null;

            if (string.IsNullOrWhiteSpace(container.Id) || ContainsWhitespace(container.Id))
                return null;

            if (container.Width <= 0 || container.Height <= 0)
                return null;

            bool isWorkspace = string.Equals(container.Type, "workspace", StringComparison.Ordinal);
            bool isTilingWindow = string.Equals(container.Type, "window", StringComparison.Ordinal) &&
                string.Equals(container.StateType, "tiling", StringComparison.Ordinal);

            if (!isWorkspace && !isTilingWindow)
                return null;

            if (string.Equals(_lastContainerId, container.Id, StringComparison.Ordinal) &&
                _lastWidth == container.Width &&
                _lastHeight == container.Height)
            {
                return null;
            }

            _lastContainerId = container.Id;
            _lastWidth = container.Width;
            _lastHeight = container.Height;

            TilingDirection direction = container.Width >= container.Height
                ? TilingDirection.Horizontal
                : TilingDirection.Vertical;

            return new TilingCommand(container.Id, direction);
        }

        private static bool ContainsWhitespace(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if (char.IsWhiteSpace(value[i]))
                    return true;
            }
            return false;
        }
    }
}
