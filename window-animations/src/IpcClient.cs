using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GlazeWindowAnimations
{
    public sealed class GlazeIpcClient : IDisposable
    {
        private const int MaxMessageBytes = 8 * 1024 * 1024;
        private readonly string _ipcUri;
        private readonly Action<string> _onLog;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly byte[] _recvBuffer = new byte[8192];
        private ClientWebSocket _ws;
        private bool _disposed;

        public GlazeIpcClient(string ipcUri, Action<string> onLog)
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

        public GlazeTree QueryMonitorsSync(int timeoutMs)
        {
            string json = SendRequestSync("query monitors", timeoutMs, true);
            if (string.IsNullOrEmpty(json))
                return null;
            return GlazeMonitorsParser.Parse(json);
        }

        public bool SendCommandSync(string command, int timeoutMs)
        {
            // Never retry a mutating WM command after the frame was already transmitted.
            string resp = SendRequestSync(command, timeoutMs, false);
            return !string.IsNullOrEmpty(resp);
        }

        public static bool ShouldRetry(bool allowRetryAfterSend, bool requestSent)
        {
            return allowRetryAfterSend || !requestSent;
        }

        public string SendRequestSync(string request, int timeoutMs)
        {
            return SendRequestSync(request, timeoutMs, true);
        }

        public string SendRequestSync(string request, int timeoutMs, bool allowRetryAfterSend)
        {
            if (_disposed || string.IsNullOrWhiteSpace(request))
                return null;

            try
            {
                return Task.Run(async () => await SendRequestAsync(request, timeoutMs, allowRetryAfterSend).ConfigureAwait(false))
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception ex)
            {
                Log("IPC sync error (" + request + "): " + ex.Message);
                return null;
            }
        }

        private async Task<string> SendRequestAsync(string request, int timeoutMs, bool allowRetryAfterSend)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                int totalTimeout = timeoutMs > 0 ? timeoutMs : 1500;
                using (CancellationTokenSource totalCts = new CancellationTokenSource(totalTimeout))
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        bool requestSent = false;
                        try
                        {
                            await EnsureConnectedAsync(totalCts.Token).ConfigureAwait(false);
                            string payload = await SendAndReceiveClientResponseAsync(request, totalCts.Token, delegate { requestSent = true; }).ConfigureAwait(false);
                            if (!string.IsNullOrEmpty(payload))
                                return payload;

                            ResetSocket();
                            if (!ShouldRetry(allowRetryAfterSend, requestSent))
                                return null;
                        }
                        catch (Exception ex)
                        {
                            ResetSocket();
                            if (attempt == 1 || !ShouldRetry(allowRetryAfterSend, requestSent) || totalCts.IsCancellationRequested)
                            {
                                Log("IPC error (" + request + "): " + ex.Message);
                                return null;
                            }
                        }
                    }
                }
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task EnsureConnectedAsync(CancellationToken ct)
        {
            if (_disposed)
                throw new ObjectDisposedException("GlazeIpcClient");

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

        private async Task<string> SendAndReceiveClientResponseAsync(string command, CancellationToken ct, Action onSent)
        {
            ClientWebSocket ws = _ws;
            if (ws == null || ws.State != WebSocketState.Open)
                return null;

            byte[] bytes = Encoding.UTF8.GetBytes(command);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            if (onSent != null)
                onSent();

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
