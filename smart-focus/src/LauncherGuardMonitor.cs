using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GlazeSmartFocus
{
    internal sealed class LauncherGuardMonitor : IDisposable
    {
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint EVENT_OBJECT_HIDE = 0x8003;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        private const int OBJID_WINDOW = 0;

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const int VK_LBUTTON = 0x01;
        private const int VK_RBUTTON = 0x02;
        private const int VK_MBUTTON = 0x04;

        private const int MaxMessageBytes = 4 * 1024 * 1024;
        private const string SubscribeCommand = "sub -e focus_changed workspace_activated window_managed";
        private const string QueryMonitorsCommand = "query monitors";

        private delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(
            IntPtr hProcess,
            uint dwFlags,
            StringBuilder lpExeName,
            ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private readonly string _ipcUri;
        private readonly Action _requestHookSyncOnUiThread;
        private readonly Action<string> _onLog;
        private readonly LauncherProcessMatcher _matcher;
        private readonly LauncherGuardEngine _engine;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly object _stateLock = new object();

        // STA-thread-only reusable buffer to avoid per-event allocations during process resolution
        private readonly StringBuilder _pathBuffer = new StringBuilder(512);
        private readonly WinEventDelegate _foregroundCallback;
        private readonly WinEventDelegate _hideCallback;

        private readonly BlockingCollection<string> _outgoingCommands = new BlockingCollection<string>(64);
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        private IntPtr _foregroundHook;
        private IntPtr _hideHook;
        private uint _hideHookPid;
        private volatile ClientWebSocket _activeSocket;
        private int _treeSyncQueued;
        private Task _ipcLoopTask;
        private Task _senderLoopTask;
        private volatile bool _disposed;

        public LauncherGuardMonitor(
            string ipcUri,
            IEnumerable<string> launcherProcesses,
            Action requestHookSyncOnUiThread,
            Action<string> onLog)
        {
            _ipcUri = string.IsNullOrWhiteSpace(ipcUri) ? "ws://127.0.0.1:6123" : ipcUri;
            _requestHookSyncOnUiThread = requestHookSyncOnUiThread;
            _onLog = onLog;
            _matcher = new LauncherProcessMatcher(launcherProcesses, 256, 30000);
            _engine = new LauncherGuardEngine(3500);

            _foregroundCallback = OnForegroundWinEvent;
            _hideCallback = OnHideWinEvent;
        }

        public void StartOnUiThread()
        {
            if (_disposed || !_matcher.HasTargets)
                return;

            // Only hook EVENT_SYSTEM_FOREGROUND at idle; EVENT_OBJECT_HIDE is scoped dynamically while armed.
            _foregroundHook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND,
                EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _foregroundCallback,
                0,
                0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

            _ipcLoopTask = Task.Run(() => RunIpcSubscriberLoopAsync(_cts.Token));
            _senderLoopTask = Task.Run(() => RunCommandSenderLoopAsync(_cts.Token));
        }

        public void SyncHideHookOnUiThread()
        {
            if (_disposed)
            {
                UnhookHideOnUiThread();
                return;
            }

            uint desiredPid = 0;
            lock (_stateLock)
            {
                if (_engine.State == LauncherGuardState.Armed)
                    desiredPid = _engine.ArmedLauncherPid;
            }

            if (desiredPid == _hideHookPid)
                return;

            UnhookHideOnUiThread();

            if (desiredPid != 0)
            {
                _hideHook = SetWinEventHook(
                    EVENT_OBJECT_HIDE,
                    EVENT_OBJECT_HIDE,
                    IntPtr.Zero,
                    _hideCallback,
                    desiredPid,
                    0,
                    WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
                _hideHookPid = _hideHook != IntPtr.Zero ? desiredPid : 0;
            }
        }

        public void NotifyManualSmartFocusDirection()
        {
            bool changedHookNeeded = false;
            lock (_stateLock)
            {
                if (_engine.State == LauncherGuardState.Armed)
                    changedHookNeeded = true;
                _engine.OnManualSmartFocusDirection();
            }

            if (changedHookNeeded)
                SyncHideHookOnUiThread();
        }

        private void OnForegroundWinEvent(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (_disposed || hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0)
                return;

            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0)
                return;

            long nowMs = _clock.ElapsedMilliseconds;
            bool isLauncher = IsLauncherPidOnUiThread(pid, nowMs);
            string[] commands;

            if (isLauncher)
            {
                lock (_stateLock)
                {
                    commands = _engine.OnLauncherForeground(hwnd, pid, nowMs);
                }
            }
            else
            {
                bool mouseDown = IsAnyMouseButtonDown();

                lock (_stateLock)
                {
                    commands = _engine.OnOtherForeground(hwnd, nowMs, mouseDown);
                }
            }

            SyncHideHookOnUiThread();
            EnqueueCommands(commands);
        }

        private void OnHideWinEvent(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (_disposed || hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0)
                return;

            bool mouseDown = IsAnyMouseButtonDown();
            long nowMs = _clock.ElapsedMilliseconds;
            string[] commands;

            lock (_stateLock)
            {
                commands = _engine.OnLauncherHidden(hwnd, nowMs, mouseDown);
            }

            SyncHideHookOnUiThread();
            EnqueueCommands(commands);
        }

        private bool IsLauncherPidOnUiThread(uint pid, long nowMs)
        {
            bool cached;
            if (_matcher.TryGetCached(pid, nowMs, out cached))
            {
                // Fast O(1) negative cache hit for normal windows; always re-verify positive hits
                // (~10us, only when launcher opens) so PID reuse can never falsely arm the guard.
                if (!cached)
                    return false;
            }

            bool resolved = ResolveIsLauncherProcess(pid);
            _matcher.SetCached(pid, resolved, nowMs);
            return resolved;
        }

        private bool ResolveIsLauncherProcess(uint pid)
        {
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero)
                return false;

            try
            {
                _pathBuffer.Length = 0;
                uint size = (uint)_pathBuffer.Capacity;
                if (!QueryFullProcessImageName(hProc, 0, _pathBuffer, ref size) || size == 0)
                    return false;

                return _matcher.IsTargetImagePath(_pathBuffer.ToString(0, (int)size));
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        private static bool IsAnyMouseButtonDown()
        {
            return (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 ||
                   (GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0 ||
                   (GetAsyncKeyState(VK_MBUTTON) & 0x8000) != 0;
        }

        private void EnqueueCommands(string[] commands)
        {
            if (commands == null || commands.Length == 0 || _disposed)
                return;

            for (int i = 0; i < commands.Length; i++)
            {
                if (!string.IsNullOrEmpty(commands[i]))
                {
                    try { _outgoingCommands.TryAdd(commands[i]); } catch { }
                }
            }
        }

        private void RequestHookSyncFromBackground()
        {
            Action cb = _requestHookSyncOnUiThread;
            if (cb != null && !_disposed)
            {
                try { cb(); } catch { }
            }
        }

        private async Task RunCommandSenderLoopAsync(CancellationToken ct)
        {
            try
            {
                foreach (string cmd in _outgoingCommands.GetConsumingEnumerable(ct))
                {
                    ClientWebSocket ws = _activeSocket;
                    if (ws == null || ws.State != WebSocketState.Open)
                        continue;

                    try
                    {
                        await SendTextAsync(ws, cmd, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        Log("Launcher guard send failed (" + cmd + "): " + ex.Message);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task RunIpcSubscriberLoopAsync(CancellationToken ct)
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
                    await ws.ConnectAsync(new Uri(_ipcUri), ct).ConfigureAwait(false);

                    lock (_stateLock)
                    {
                        _engine.Reset();
                    }
                    Interlocked.Exchange(ref _treeSyncQueued, 0);
                    DrainOutgoingCommands();
                    RequestHookSyncFromBackground();

                    await SendTextAsync(ws, SubscribeCommand, ct).ConfigureAwait(false);
                    await SendTextAsync(ws, QueryMonitorsCommand, ct).ConfigureAwait(false);

                    // Publish active socket only after subscription and initial query are queued
                    _activeSocket = ws;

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
                                    break;

                                if (ms.Length + result.Count <= MaxMessageBytes)
                                    ms.Write(buffer, 0, result.Count);
                                else
                                    overflow = true;
                            }
                            while (!result.EndOfMessage);

                            if (result.MessageType == WebSocketMessageType.Close)
                                break;

                            if (overflow || result.MessageType != WebSocketMessageType.Text)
                                continue;

                            string payload = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                            HandleIpcPayload(payload);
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
                        Log("Launcher guard IPC disconnected (" + ex.Message + "), retrying");
                        loggedDisconnect = true;
                    }
                }
                finally
                {
                    if (_activeSocket == ws)
                        _activeSocket = null;
                    Interlocked.Exchange(ref _treeSyncQueued, 0);
                    DrainOutgoingCommands();
                    lock (_stateLock)
                    {
                        _engine.Reset();
                    }
                    RequestHookSyncFromBackground();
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

        private void DrainOutgoingCommands()
        {
            string discarded;
            while (_outgoingCommands.TryTake(out discarded))
            {
            }
        }

        private void HandleIpcPayload(string payload)
        {
            if (payload.IndexOf("\"query monitors\"", StringComparison.Ordinal) >= 0)
            {
                Interlocked.Exchange(ref _treeSyncQueued, 0);
            }

            LauncherIpcEvent evt = LauncherIpcParser.Parse(payload);
            if (evt.Kind == LauncherIpcEventKind.Ignore)
                return;

            long nowMs = _clock.ElapsedMilliseconds;
            string[] commands = null;
            bool needHookSync = false;
            bool needTreeSync = false;

            if (evt.Kind == LauncherIpcEventKind.InitialTree)
            {
                lock (_stateLock)
                {
                    _engine.SyncFromTree(evt.Tree);
                }
                return;
            }

            if (evt.Kind == LauncherIpcEventKind.FocusChanged)
            {
                lock (_stateLock)
                {
                    LauncherGuardState before = _engine.State;
                    commands = _engine.OnGlazeFocusChanged(evt.Focus, nowMs);
                    needHookSync = before == LauncherGuardState.Armed && _engine.State != LauncherGuardState.Armed;
                }

                if (evt.Focus != null && evt.Focus.NeedsTreeSync)
                    needTreeSync = true;
            }
            else if (evt.Kind == LauncherIpcEventKind.WorkspaceActivated)
            {
                lock (_stateLock)
                {
                    LauncherGuardState before = _engine.State;
                    commands = _engine.OnWorkspaceActivated(evt.WorkspaceId, evt.WorkspaceName, evt.WorkspaceIsEmpty, nowMs);
                    needHookSync = before == LauncherGuardState.Armed && _engine.State != LauncherGuardState.Armed;
                }
            }
            else if (evt.Kind == LauncherIpcEventKind.WindowManaged)
            {
                lock (_stateLock)
                {
                    commands = _engine.OnWindowManaged(evt.ManagedWindow, nowMs);
                }
            }

            if (needHookSync)
                RequestHookSyncFromBackground();

            EnqueueCommands(commands);

            if (needTreeSync && Interlocked.CompareExchange(ref _treeSyncQueued, 1, 0) == 0)
            {
                try { _outgoingCommands.TryAdd(QueryMonitorsCommand); } catch { }
            }
        }

        private async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ws != null && ws.State == WebSocketState.Open)
                {
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private void UnhookHideOnUiThread()
        {
            if (_hideHook != IntPtr.Zero)
            {
                UnhookWinEvent(_hideHook);
                _hideHook = IntPtr.Zero;
            }
            _hideHookPid = 0;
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

            // Must be called on STA UI thread (SmartFocusDaemon.Dispose runs after Application.Run returns)
            UnhookHideOnUiThread();
            if (_foregroundHook != IntPtr.Zero)
            {
                UnhookWinEvent(_foregroundHook);
                _foregroundHook = IntPtr.Zero;
            }

            try { _cts.Cancel(); } catch { }
            try { _outgoingCommands.CompleteAdding(); } catch { }

            if (_ipcLoopTask != null)
            {
                try { _ipcLoopTask.Wait(1000); } catch { }
            }
            if (_senderLoopTask != null)
            {
                try { _senderLoopTask.Wait(1000); } catch { }
            }

            _sendLock.Dispose();
            _outgoingCommands.Dispose();
            _cts.Dispose();
        }
    }
}
