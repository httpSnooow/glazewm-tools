using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GlazeAutoTiling
{
    public sealed class GlazeAutoTilingIpcClient : IDisposable
    {
        private const int MaxMessageBytes = 4 * 1024 * 1024;
        public const string SubscribeCommand =
            "sub -e focus_changed window_managed window_unmanaged focused_container_moved workspace_activated workspace_updated monitor_updated";
        private const string QueryFocusedCommand = "query focused";

        private readonly string _uri;
        private readonly AutoTilerEngine _engine;
        private readonly Action<string> _onLog;
        private CancellationTokenSource _cts;
        private Task _loopTask;

        public GlazeAutoTilingIpcClient(
            string uri,
            AutoTilerEngine engine,
            Action<string> onLog)
        {
            _uri = string.IsNullOrWhiteSpace(uri) ? "ws://127.0.0.1:6123" : uri;
            _engine = engine ?? new AutoTilerEngine();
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
                    _loopTask.Wait(1500);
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

            while (!ct.IsCancellationRequested)
            {
                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    await ws.ConnectAsync(new Uri(_uri), ct).ConfigureAwait(false);

                    _engine.Reset();
                    await SendTextAsync(ws, SubscribeCommand, ct).ConfigureAwait(false);
                    await SendTextAsync(ws, QueryFocusedCommand, ct).ConfigureAwait(false);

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
                            IpcParsedMessage parsed = IpcMessageParser.Parse(payload);

                            if (parsed.Kind == IpcMessageKind.QueryFocused)
                            {
                                await SendTextAsync(ws, QueryFocusedCommand, ct).ConfigureAwait(false);
                                continue;
                            }

                            if (parsed.Kind == IpcMessageKind.EvaluateContainer)
                            {
                                TilingCommand cmd = _engine.Process(parsed.Container);
                                if (cmd != null)
                                {
                                    await SendTextAsync(ws, cmd.ToIpcCommand(), ct).ConfigureAwait(false);
                                }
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

        private static Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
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
