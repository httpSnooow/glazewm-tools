using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace FocusTrail
{
    public static class FocusEventParser
    {
        public static FocusContainer TryParseFocusChanged(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null)
                    return null;

                string messageType = GetString(root, "messageType");
                if (!string.Equals(messageType, "event_subscription", StringComparison.Ordinal))
                    return null;

                Dictionary<string, object> data = GetDict(root, "data");
                if (data == null)
                    return null;

                string eventType = GetString(data, "eventType");
                if (!string.Equals(eventType, "focus_changed", StringComparison.Ordinal))
                    return null;

                return ParseContainerDict(GetDict(data, "focusedContainer"));
            }
            catch
            {
                return null;
            }
        }

        public static FocusContainer TryParseQueryFocused(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null)
                    return null;

                string clientMessage = GetString(root, "clientMessage");
                if (!string.Equals(clientMessage, "query focused", StringComparison.Ordinal))
                    return null;

                Dictionary<string, object> data = GetDict(root, "data");
                if (data == null)
                    return null;

                return ParseContainerDict(GetDict(data, "focused"));
            }
            catch
            {
                return null;
            }
        }

        private static FocusContainer ParseContainerDict(Dictionary<string, object> fc)
        {
            if (fc == null)
                return null;

            string id = GetString(fc, "id");
            string type = GetString(fc, "type");
            float x, y, width, height;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(type))
                return null;
            if (!TryGetFloat(fc, "x", out x) ||
                !TryGetFloat(fc, "y", out y) ||
                !TryGetFloat(fc, "width", out width) ||
                !TryGetFloat(fc, "height", out height))
            {
                return null;
            }

            long handleVal;
            IntPtr handle = TryGetLong(fc, "handle", out handleVal) ? new IntPtr(handleVal) : IntPtr.Zero;
            string processName = GetString(fc, "processName");

            return new FocusContainer(id, type, x, y, width, height, handle, processName);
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

        private static bool TryGetLong(Dictionary<string, object> dict, string key, out long result)
        {
            result = 0;
            object value;
            if (!dict.TryGetValue(key, out value) || value == null || value is bool)
                return false;

            try
            {
                result = Convert.ToInt64(value, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetFloat(Dictionary<string, object> dict, string key, out float result)
        {
            result = 0f;
            object value;
            if (!dict.TryGetValue(key, out value) || value == null)
                return false;

            try
            {
                double num = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(num) || double.IsInfinity(num))
                    return false;
                result = (float)num;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public sealed class GlazeIpcClient : IDisposable
    {
        private const int MaxMessageBytes = 1024 * 1024;
        private readonly string _uri;
        private readonly Action<FocusContainer> _onFocusChanged;
        private readonly Action<FocusContainer> _onInitialFocused;
        private readonly Action<string> _onLog;
        private CancellationTokenSource _cts;
        private Task _loopTask;

        public GlazeIpcClient(
            string uri,
            Action<FocusContainer> onFocusChanged,
            Action<FocusContainer> onInitialFocused,
            Action<string> onLog)
        {
            _uri = string.IsNullOrWhiteSpace(uri) ? "ws://127.0.0.1:6123" : uri;
            _onFocusChanged = onFocusChanged;
            _onInitialFocused = onInitialFocused;
            _onLog = onLog;
        }

        public void Start()
        {
            if (_cts != null)
                return;

            _cts = new CancellationTokenSource();
            _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
        }

        public void Stop()
        {
            if (_cts == null)
                return;

            try
            {
                _cts.Cancel();
            }
            catch
            {
            }

            if (_loopTask != null)
            {
                try
                {
                    _loopTask.Wait(1000);
                }
                catch
                {
                }
                _loopTask = null;
            }

            _cts.Dispose();
            _cts = null;
        }

        public void Dispose()
        {
            Stop();
        }

        private async Task RunLoopAsync(CancellationToken ct)
        {
            int backoffMs = 1000;
            bool loggedDisconnect = false;
            byte[] buffer = new byte[8192];
            byte[] subscribeBytes = Encoding.UTF8.GetBytes("sub -e focus_changed");
            byte[] queryFocusedBytes = Encoding.UTF8.GetBytes("query focused");

            while (!ct.IsCancellationRequested)
            {
                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    await ws.ConnectAsync(new Uri(_uri), ct).ConfigureAwait(false);
                    await ws.SendAsync(
                        new ArraySegment<byte>(subscribeBytes),
                        WebSocketMessageType.Text,
                        true,
                        ct).ConfigureAwait(false);
                    await ws.SendAsync(
                        new ArraySegment<byte>(queryFocusedBytes),
                        WebSocketMessageType.Text,
                        true,
                        ct).ConfigureAwait(false);

                    backoffMs = 1000;
                    loggedDisconnect = false;

                    using (MemoryStream ms = new MemoryStream())
                    {
                        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                        {
                            ms.SetLength(0);
                            WebSocketReceiveResult result;
                            bool overflow = false;

                            do
                            {
                                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                                if (result.MessageType == WebSocketMessageType.Close)
                                {
                                    break;
                                }

                                if (ms.Length + result.Count <= MaxMessageBytes)
                                {
                                    ms.Write(buffer, 0, result.Count);
                                }
                                else
                                {
                                    overflow = true;
                                }
                            }
                            while (!result.EndOfMessage);

                            if (result.MessageType == WebSocketMessageType.Close)
                                break;

                            if (overflow || result.MessageType != WebSocketMessageType.Text)
                                continue;

                            string payload = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                            FocusContainer container = FocusEventParser.TryParseFocusChanged(payload);
                            if (container != null && _onFocusChanged != null)
                            {
                                _onFocusChanged(container);
                                continue;
                            }

                            FocusContainer initial = FocusEventParser.TryParseQueryFocused(payload);
                            if (initial != null && _onInitialFocused != null)
                            {
                                _onInitialFocused(initial);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!loggedDisconnect)
                    {
                        Log("IPC disconnected (" + ex.Message + "), retrying until GlazeWM is available");
                        loggedDisconnect = true;
                    }
                }
                finally
                {
                    if (ws != null)
                    {
                        try { ws.Dispose(); } catch { }
                    }
                }

                if (ct.IsCancellationRequested)
                    break;

                try
                {
                    await Task.Delay(backoffMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                backoffMs = Math.Min(3000, backoffMs + 1000);
            }
        }

        private void Log(string msg)
        {
            if (_onLog != null)
            {
                try { _onLog(msg); } catch { }
            }
        }
    }
}
