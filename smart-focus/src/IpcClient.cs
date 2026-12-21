using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GlazeSmartFocus
{
    public sealed class SmartFocusIpcClient : IDisposable
    {
        private const int MaxMessageBytes = 8 * 1024 * 1024;
        private readonly string _ipcUri;
        private readonly Action<string> _onLog;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly byte[] _recvBuffer = new byte[8192];
        private ClientWebSocket _ws;
        private bool _disposed;

        public SmartFocusIpcClient(string ipcUri, Action<string> onLog)
        {
            _ipcUri = string.IsNullOrWhiteSpace(ipcUri) ? "ws://127.0.0.1:6123" : ipcUri;
            _onLog = onLog;
        }

        public async Task WarmConnectAsync(CancellationToken ct)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await EnsureConnectedAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                // GlazeWM may still be starting; reconnect lazily on demand.
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task ExecuteDirectionAsync(FocusDirection direction, CancellationToken ct)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    using (CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        timeoutCts.CancelAfter(1500);
                        try
                        {
                            await EnsureConnectedAsync(timeoutCts.Token).ConfigureAwait(false);
                            string monitorsJson = await SendAndReceiveClientResponseAsync("query monitors", timeoutCts.Token).ConfigureAwait(false);
                            if (string.IsNullOrEmpty(monitorsJson))
                            {
                                ResetSocket();
                                continue;
                            }

                            GlazeTree tree = GlazeMonitorsParser.Parse(monitorsJson);
                            string cmd = SmartFocusEngine.DecideCommand(tree, direction);
                            if (!string.IsNullOrEmpty(cmd))
                            {
                                await SendAndReceiveClientResponseAsync(cmd, timeoutCts.Token).ConfigureAwait(false);
                            }
                            return;
                        }
                        catch (OperationCanceledException)
                        {
                            ResetSocket();
                            if (ct.IsCancellationRequested)
                                return;
                        }
                        catch (Exception ex)
                        {
                            ResetSocket();
                            if (attempt == 1)
                            {
                                Log("IPC error (" + direction + "): " + ex.Message);
                            }
                        }
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task EnsureConnectedAsync(CancellationToken ct)
        {
            if (_disposed)
                throw new ObjectDisposedException("SmartFocusIpcClient");

            if (_ws != null && _ws.State == WebSocketState.Open)
                return;

            ResetSocket();
            ClientWebSocket ws = new ClientWebSocket();
            try
            {
                await ws.ConnectAsync(new Uri(_ipcUri), ct).ConfigureAwait(false);
                _ws = ws;
            }
            catch
            {
                try { ws.Dispose(); } catch { }
                throw;
            }
        }

        private async Task<string> SendAndReceiveClientResponseAsync(string command, CancellationToken ct)
        {
            ClientWebSocket ws = _ws;
            if (ws == null || ws.State != WebSocketState.Open)
                return null;

            byte[] bytes = Encoding.UTF8.GetBytes(command);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);

            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                string payload = await ReceiveTextAsync(ws, ct).ConfigureAwait(false);
                if (payload == null)
                    return null;

                if (payload.IndexOf("\"client_response\"", StringComparison.Ordinal) >= 0)
                    return payload;
            }

            return null;
        }

        private async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                WebSocketReceiveResult result;
                bool overflow = false;

                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(_recvBuffer), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return null;

                    if (ms.Length + result.Count <= MaxMessageBytes)
                        ms.Write(_recvBuffer, 0, result.Count);
                    else
                        overflow = true;
                }
                while (!result.EndOfMessage);

                if (overflow || result.MessageType != WebSocketMessageType.Text)
                    return null;

                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }

        private void ResetSocket()
        {
            ClientWebSocket old = _ws;
            _ws = null;
            if (old != null)
            {
                try { old.Dispose(); } catch { }
            }
        }

        private void Log(string msg)
        {
            if (_onLog != null)
            {
                try { _onLog(msg); } catch { }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            ResetSocket();
            _gate.Dispose();
        }
    }
}
