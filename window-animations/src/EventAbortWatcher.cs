using System;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GlazeWindowAnimations
{
    public sealed class EventAbortWatcher : IDisposable
    {
        public const int WM_ABORT_ANIMATION = 0x8002; // WM_APP + 2
        private const int MaxMessageBytes = 4 * 1024 * 1024;

        private readonly string _ipcUri;
        private readonly IntPtr _targetHwnd;
        private readonly Action<string> _onLog;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private Task _worker;
        private int _armed;
        private bool _disposed;

        [DllImport("user32.dll")]
        private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        public EventAbortWatcher(string ipcUri, IntPtr targetHwnd, Action<string> onLog)
        {
            _ipcUri = string.IsNullOrWhiteSpace(ipcUri) ? "ws://127.0.0.1:6123" : ipcUri;
            _targetHwnd = targetHwnd;
            _onLog = onLog;
        }

        public void SetArmed(bool armed)
        {
            Interlocked.Exchange(ref _armed, armed ? 1 : 0);
        }

        public void Start()
        {
            if (_disposed || _worker != null)
                return;
            _worker = Task.Run(async () => await RunLoopAsync(_cts.Token).ConfigureAwait(false));
        }

        private async Task RunLoopAsync(CancellationToken ct)
        {
            byte[] buffer = new byte[4096];
            int backoffMs = 500;

            while (!ct.IsCancellationRequested)
            {
                ClientWebSocket ws = new ClientWebSocket();
                try
                {
                    await ws.ConnectAsync(new Uri(_ipcUri), ct).ConfigureAwait(false);
                    backoffMs = 500;

                    byte[] subBytes = Encoding.UTF8.GetBytes("sub -e workspace_activated window_unmanaged");
                    await ws.SendAsync(new ArraySegment<byte>(subBytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);

                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        string payload = await ReceiveTextAsync(ws, buffer, ct).ConfigureAwait(false);
                        if (payload == null)
                            break;

                        if (Volatile.Read(ref _armed) == 1 && IsAbortEvent(payload))
                        {
                            if (_targetHwnd != IntPtr.Zero)
                            {
                                PostMessageW(_targetHwnd, (uint)WM_ABORT_ANIMATION, IntPtr.Zero, IntPtr.Zero);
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
                    Log("AbortWatcher reconnect: " + ex.Message);
                }
                finally
                {
                    try { ws.Dispose(); } catch { }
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

                backoffMs = Math.Min(backoffMs * 2, 5000);
            }
        }

        private static bool IsAbortEvent(string payload)
        {
            if (payload.IndexOf("\"event_subscription\"", StringComparison.Ordinal) < 0)
                return false;

            return payload.IndexOf("\"workspace_activated\"", StringComparison.Ordinal) >= 0 ||
                   payload.IndexOf("\"window_unmanaged\"", StringComparison.Ordinal) >= 0;
        }

        private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, byte[] buffer, CancellationToken ct)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                WebSocketReceiveResult result;
                bool overflow = false;

                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return null;

                    if (ms.Length + result.Count <= MaxMessageBytes)
                        ms.Write(buffer, 0, result.Count);
                    else
                        overflow = true;
                }
                while (!result.EndOfMessage);

                if (overflow || result.MessageType != WebSocketMessageType.Text)
                    return null;

                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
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
            SetArmed(false);
            try { _cts.Cancel(); } catch { }
            try { _cts.Dispose(); } catch { }
        }
    }
}
