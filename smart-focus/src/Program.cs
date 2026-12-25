using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GlazeSmartFocus
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = "Local\\GlazeWMSmartFocus_SingleInstance";
        private const string DaemonWindowTitle = "GlazeWMSmartFocus_IPC_Window";
        private static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);
        private const int WM_SMART_FOCUS = 0x8001; // WM_APP + 1
        private const int WM_SYNC_LAUNCHER_HOOK = 0x8002; // WM_APP + 2
        private const uint MSGFLT_ALLOW = 1;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr pChangeFilterStruct);

        private static readonly object _logLock = new object();
        private static string _logPath;

        [STAThread]
        public static int Main(string[] args)
        {
            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                ?? AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(exeDir, "smart-focus.log");

            SmartFocusOptions options = SmartFocusOptions.ParseArgs(args);

            // One-shot direction invocation: forward to running daemon if available, else run directly
            if (!options.DaemonMode && options.Direction.HasValue)
            {
                IntPtr daemonHwnd = FindWindowEx(HWND_MESSAGE, IntPtr.Zero, null, DaemonWindowTitle);
                if (daemonHwnd != IntPtr.Zero &&
                    PostMessage(daemonHwnd, WM_SMART_FOCUS, new IntPtr((int)options.Direction.Value), IntPtr.Zero))
                {
                    return 0;
                }

                try
                {
                    using (SmartFocusIpcClient client = new SmartFocusIpcClient(options.IpcUri, LogError))
                    {
                        client.ExecuteDirectionAsync(options.Direction.Value, CancellationToken.None).GetAwaiter().GetResult();
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    LogError("One-shot error: " + ex.Message);
                    return 1;
                }
            }

            // Resident daemon mode
            bool createdNew;
            using (Mutex mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                    return 0;

                try
                {
                    using (SmartFocusDaemon daemon = new SmartFocusDaemon(options))
                    {
                        daemon.Run();
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    LogError("Fatal daemon error: " + ex);
                    return 1;
                }
            }
        }

        private static void LogError(string message)
        {
            if (string.IsNullOrEmpty(_logPath))
                return;

            lock (_logLock)
            {
                try
                {
                    if (File.Exists(_logPath))
                    {
                        FileInfo fi = new FileInfo(_logPath);
                        if (fi.Length > 64 * 1024)
                            File.WriteAllText(_logPath, string.Empty);
                    }
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine;
                    File.AppendAllText(_logPath, line);
                }
                catch
                {
                }
            }
        }

        private sealed class SmartFocusDaemon : NativeWindow, IDisposable
        {
            private readonly SmartFocusIpcClient _ipc;
            private readonly LauncherGuardMonitor _launcherGuard;
            private readonly BlockingCollection<FocusDirection> _queue = new BlockingCollection<FocusDirection>(16);
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly Task _workerTask;
            private volatile bool _disposed;

            public SmartFocusDaemon(SmartFocusOptions options)
            {
                _ipc = new SmartFocusIpcClient(options.IpcUri, LogError);

                CreateParams cp = new CreateParams();
                cp.Caption = DaemonWindowTitle;
                cp.Parent = HWND_MESSAGE;
                CreateHandle(cp);

                // Allow PostMessage from any integrity level (Medium <-> UIAccess/High)
                try
                {
                    ChangeWindowMessageFilterEx(Handle, (uint)WM_SMART_FOCUS, MSGFLT_ALLOW, IntPtr.Zero);
                }
                catch
                {
                }

                if (!options.DisableLauncherGuard && options.LauncherProcesses != null && options.LauncherProcesses.Count > 0)
                {
                    _launcherGuard = new LauncherGuardMonitor(
                        options.IpcUri,
                        options.LauncherProcesses,
                        RequestLauncherHookSync,
                        LogError);
                    _launcherGuard.StartOnUiThread();
                }

                _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
            }

            public void Run()
            {
                Application.Run();
            }

            private void RequestLauncherHookSync()
            {
                IntPtr h = Handle;
                if (h != IntPtr.Zero && !_disposed)
                {
                    PostMessage(h, WM_SYNC_LAUNCHER_HOOK, IntPtr.Zero, IntPtr.Zero);
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_SMART_FOCUS)
                {
                    int code = m.WParam.ToInt32();
                    if (code >= 1 && code <= 4)
                    {
                        if (_launcherGuard != null)
                        {
                            _launcherGuard.NotifyManualSmartFocusDirection();
                        }
                        _queue.TryAdd((FocusDirection)code);
                    }
                    m.Result = IntPtr.Zero;
                    return;
                }

                if (m.Msg == WM_SYNC_LAUNCHER_HOOK)
                {
                    if (_launcherGuard != null)
                    {
                        _launcherGuard.SyncHideHookOnUiThread();
                    }
                    m.Result = IntPtr.Zero;
                    return;
                }

                base.WndProc(ref m);
            }

            private async Task WorkerLoopAsync(CancellationToken ct)
            {
                await _ipc.WarmConnectAsync(ct).ConfigureAwait(false);

                try
                {
                    foreach (FocusDirection dir in _queue.GetConsumingEnumerable(ct))
                    {
                        await _ipc.ExecuteDirectionAsync(dir, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (ObjectDisposedException)
                {
                }
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;

                if (_launcherGuard != null)
                {
                    _launcherGuard.Dispose();
                }

                _cts.Cancel();
                _queue.CompleteAdding();
                try { _workerTask.Wait(1000); } catch { }

                if (Handle != IntPtr.Zero)
                {
                    DestroyHandle();
                }

                _ipc.Dispose();
                _queue.Dispose();
                _cts.Dispose();
            }
        }
    }
}
