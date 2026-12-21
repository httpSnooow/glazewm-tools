using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FocusTrail
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = "Local\\GlazeWMFocusTrail_SingleInstance";

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        private static bool WaitNextFrame(Stopwatch clock, bool useVsync, int fallbackIntervalMs)
        {
            long before = clock.ElapsedMilliseconds;
            if (useVsync)
            {
                try
                {
                    int hr = DwmFlush();
                    long elapsed = clock.ElapsedMilliseconds - before;
                    if (hr == 0 && elapsed >= 2)
                        return true;
                }
                catch
                {
                }
            }

            int sleepMs = fallbackIntervalMs - (int)(clock.ElapsedMilliseconds - before);
            if (sleepMs > 0)
            {
                Thread.Sleep(sleepMs);
            }
            return false;
        }

        private static readonly object _logLock = new object();
        private static string _logPath;

        [STAThread]
        public static int Main(string[] args)
        {
            EnablePerMonitorDpiV2();

            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(exeDir, "focus-trail.log");

            bool demoMode = false;
            string configPath = Path.Combine(exeDir, "config.json");

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--demo", StringComparison.OrdinalIgnoreCase))
                {
                    demoMode = true;
                }
                else if (string.Equals(args[i], "--config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    configPath = args[++i];
                }
            }

            if (demoMode)
            {
                try
                {
                    TrailConfig demoConfig = TrailConfig.LoadFromFile(configPath);
                    RunDemo(demoConfig);
                    return 0;
                }
                catch (Exception ex)
                {
                    LogError("Demo mode error: " + ex);
                    return 1;
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                try
                {
                    using (FocusTrailApp app = new FocusTrailApp(configPath))
                    {
                        app.Run();
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    LogError("Fatal error: " + ex);
                    return 1;
                }
            }
        }

        private static void EnablePerMonitorDpiV2()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = (DPI_AWARENESS_CONTEXT)-4
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                {
                    SetProcessDPIAware();
                }
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        private static PointF2 GetCurrentCursor()
        {
            POINT pt;
            if (GetCursorPos(out pt))
                return new PointF2(pt.X, pt.Y);
            return new PointF2(0f, 0f);
        }

        private static void RunDemo(TrailConfig config)
        {
            Screen[] screens = Screen.AllScreens;
            List<KeyValuePair<PointF2, PointF2>> segments = new List<KeyValuePair<PointF2, PointF2>>();

            Screen primary = Screen.PrimaryScreen;
            PointF2 p1 = new PointF2(primary.Bounds.X + primary.Bounds.Width * 0.22f, primary.Bounds.Y + primary.Bounds.Height * 0.72f);
            PointF2 p2 = new PointF2(primary.Bounds.X + primary.Bounds.Width * 0.78f, primary.Bounds.Y + primary.Bounds.Height * 0.28f);
            PointF2 p3 = new PointF2(primary.Bounds.X + primary.Bounds.Width * 0.78f, primary.Bounds.Y + primary.Bounds.Height * 0.78f);
            segments.Add(new KeyValuePair<PointF2, PointF2>(p1, p2));

            if (screens.Length >= 2)
            {
                Screen secondary = screens[0].Primary ? screens[1] : screens[0];
                PointF2 s1 = new PointF2(primary.Bounds.X + primary.Bounds.Width * 0.50f, primary.Bounds.Y + primary.Bounds.Height * 0.50f);
                PointF2 s2 = new PointF2(secondary.Bounds.X + secondary.Bounds.Width * 0.50f, secondary.Bounds.Y + secondary.Bounds.Height * 0.50f);
                segments.Add(new KeyValuePair<PointF2, PointF2>(s1, s2));
                segments.Add(new KeyValuePair<PointF2, PointF2>(s2, s1));
            }

            Stopwatch sw = Stopwatch.StartNew();
            TrailAnimator animator = new TrailAnimator();
            int intervalMs = Math.Max(4, (int)Math.Round(1000.0 / Math.Max(15, config.Fps)));

            using (OverlayWindow overlay = new OverlayWindow())
            {
                timeBeginPeriod(1);
                try
                {
                    // 1. Standard diagonal jump + chained L-turn demonstrating curved momentum
                    animator.Start(p1, p2, config, sw.ElapsedMilliseconds);
                    bool chainedTriggered = false;
                    long chainStartMs = sw.ElapsedMilliseconds;
                    while (animator.IsActive)
                    {
                        long now = sw.ElapsedMilliseconds;
                        if (!chainedTriggered && (now - chainStartMs) >= 85)
                        {
                            PointF2? live = animator.GetHeadAt(now);
                            if (live.HasValue)
                            {
                                animator.Start(live.Value, p3, config, now);
                                chainedTriggered = true;
                            }
                        }

                        TrailFrame frame = animator.Sample(now);
                        if (frame.IsFinished)
                        {
                            overlay.HideOverlay();
                            break;
                        }
                        overlay.RenderFrame(frame.Bounds, frame, config);
                        Application.DoEvents();
                        WaitNextFrame(sw, config.Vsync, intervalMs);
                    }
                    overlay.HideOverlay();
                    Thread.Sleep(180);

                    // 2. Remaining clean single jumps (incl. cross-monitor if present)
                    for (int i = 0; i < segments.Count; i++)
                    {
                        animator.Start(segments[i].Key, segments[i].Value, config, sw.ElapsedMilliseconds);
                        while (animator.IsActive)
                        {
                            TrailFrame frame = animator.Sample(sw.ElapsedMilliseconds);
                            if (frame.IsFinished)
                            {
                                overlay.HideOverlay();
                                break;
                            }
                            overlay.RenderFrame(frame.Bounds, frame, config);
                            Application.DoEvents();
                            WaitNextFrame(sw, config.Vsync, intervalMs);
                        }
                        overlay.HideOverlay();
                        if (i + 1 < segments.Count)
                        {
                            Thread.Sleep(160);
                        }
                    }
                }
                finally
                {
                    timeEndPeriod(1);
                }
            }
        }

        internal static void LogError(string message)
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
                        {
                            File.WriteAllText(_logPath, string.Empty);
                        }
                    }
                    string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}{2}", DateTime.Now, message, Environment.NewLine);
                    File.AppendAllText(_logPath, line);
                }
                catch
                {
                }
            }
        }

        private sealed class FocusTrailApp : IDisposable
        {
            private readonly string _configPath;
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private readonly Control _invoker;
            private readonly OverlayWindow _overlay;
            private readonly TrailAnimator _animator;
            private readonly JumpDetector _detector;
            private readonly ActionTrailState _actionState;
            private readonly WindowsActionResolver _actionResolver;
            private readonly System.Windows.Forms.Timer _cursorTimer;
            private readonly System.Windows.Forms.Timer _settleTimer;
            private readonly System.Windows.Forms.Timer _reloadDebounceTimer;
            private readonly ManualResetEventSlim _pacerWake = new ManualResetEventSlim(false);
            private readonly Thread _pacerThread;
            private volatile bool _animRunning;
            private volatile bool _pacerShutdown;
            private volatile bool _useVsync;
            private volatile int _targetFrameMs;
            private int _framePending;
            private FileSystemWatcher _configWatcher;
            private FileSystemWatcher _wezTermPaneWatcher;
            private GlazeIpcClient _ipc;
            private TrailConfig _config;
            private FocusContainer _pendingContainer;
            private FocusContainer _lastSeenContainer;
            private int _settleAttemptsRemaining;
            private long _focusGeneration;
            private CancellationTokenSource _resolveCts;
            private bool _highResTimerActive;
            private bool _disposed;

            public FocusTrailApp(string configPath)
            {
                _configPath = Path.GetFullPath(configPath);
                _config = TrailConfig.LoadFromFile(_configPath);

                _invoker = new Control();
                IntPtr forceHandle = _invoker.Handle;
                if (forceHandle == IntPtr.Zero)
                    throw new InvalidOperationException("Failed to create message marshal handle.");

                _overlay = new OverlayWindow();
                _animator = new TrailAnimator();
                _detector = new JumpDetector(_config.MinJumpDistance);
                _actionState = new ActionTrailState();
                string dataDir = Path.GetDirectoryName(_configPath) ?? AppDomain.CurrentDomain.BaseDirectory;
                _actionResolver = new WindowsActionResolver(dataDir);

                PointF2 initial = GetCurrentCursor();
                _detector.RecordCursor(_clock.ElapsedMilliseconds, initial.X, initial.Y);

                _cursorTimer = new System.Windows.Forms.Timer();
                _cursorTimer.Interval = IsActionMode() ? 250 : 25;
                _cursorTimer.Tick += OnCursorSampleTick;

                _useVsync = _config.Vsync;
                _targetFrameMs = ComputeFrameIntervalMs(_config.Fps);
                _pacerThread = new Thread(PacerLoop);
                _pacerThread.IsBackground = true;
                _pacerThread.Priority = ThreadPriority.Highest;
                _pacerThread.Name = "FocusTrailVsyncPacer";
                _pacerThread.Start();

                _settleTimer = new System.Windows.Forms.Timer();
                _settleTimer.Interval = 15;
                _settleTimer.Tick += OnSettleTick;

                _reloadDebounceTimer = new System.Windows.Forms.Timer();
                _reloadDebounceTimer.Interval = 250;
                _reloadDebounceTimer.Tick += OnConfigReloadTick;

                SetupConfigWatcher();
                SetupWezTermPaneWatcher(dataDir);
                _ipc = new GlazeIpcClient(_config.IpcUri, OnIpcFocusChanged, OnIpcInitialFocused, LogError);
            }

            private bool IsActionMode()
            {
                return _config == null || !string.Equals(_config.Mode, "cursor", StringComparison.OrdinalIgnoreCase);
            }

            public void Run()
            {
                _cursorTimer.Start();
                _ipc.Start();
                Application.Run();
            }

            private void SetupConfigWatcher()
            {
                try
                {
                    string dir = Path.GetDirectoryName(_configPath);
                    string file = Path.GetFileName(_configPath);
                    if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(file) || !Directory.Exists(dir))
                        return;

                    _configWatcher = new FileSystemWatcher(dir, file);
                    _configWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.FileName | NotifyFilters.Size;
                    _configWatcher.Changed += OnConfigFileEvent;
                    _configWatcher.Created += OnConfigFileEvent;
                    _configWatcher.Renamed += OnConfigFileEvent;
                    _configWatcher.EnableRaisingEvents = true;
                }
                catch (Exception ex)
                {
                    LogError("Config watcher failed: " + ex.Message);
                }
            }

            private void OnConfigFileEvent(object sender, FileSystemEventArgs e)
            {
                MarshalToUi(delegate
                {
                    _reloadDebounceTimer.Stop();
                    _reloadDebounceTimer.Start();
                });
            }

            private void SetupWezTermPaneWatcher(string dataDir)
            {
                try
                {
                    if (string.IsNullOrEmpty(dataDir) || !Directory.Exists(dataDir))
                        return;

                    _wezTermPaneWatcher = new FileSystemWatcher(dataDir, "wezterm-pane.json*");
                    _wezTermPaneWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.FileName | NotifyFilters.Size;
                    _wezTermPaneWatcher.Changed += OnWezTermPaneFileEvent;
                    _wezTermPaneWatcher.Created += OnWezTermPaneFileEvent;
                    _wezTermPaneWatcher.Renamed += OnWezTermPaneFileEvent;
                    _wezTermPaneWatcher.EnableRaisingEvents = true;
                }
                catch (Exception ex)
                {
                    LogError("WezTerm pane watcher failed: " + ex.Message);
                }
            }

            private void OnWezTermPaneFileEvent(object sender, FileSystemEventArgs e)
            {
                if (e == null || !string.Equals(Path.GetFileName(e.FullPath), "wezterm-pane.json", StringComparison.OrdinalIgnoreCase))
                    return;

                MarshalToUi(HandleWezTermPaneSwitch);
            }

            private void HandleWezTermPaneSwitch()
            {
                if (_disposed)
                    return;

                long nowMs = _clock.ElapsedMilliseconds;
                DateTime nowUtc = DateTime.UtcNow;
                FocusContainer fallback = _actionState.LastContainer ?? _lastSeenContainer;
                float minPaneDist = Math.Min(_config.MinJumpDistance, 12f);

                JumpDecision decision;
                PointF2 targetPoint;
                FocusContainer resolvedContainer;
                if (!_actionResolver.TryReadWezTermPaneJump(
                    fallback,
                    _animator.GetHeadAt(nowMs),
                    minPaneDist,
                    nowUtc,
                    out decision,
                    out targetPoint,
                    out resolvedContainer))
                {
                    return;
                }

                if (resolvedContainer != null)
                {
                    if (_actionState.LastContainer != null)
                    {
                        _actionState.UpdateLastActionPointIfSame(_actionState.LastContainer.Id, targetPoint);
                    }
                    else
                    {
                        _actionState.Seed(resolvedContainer, targetPoint);
                    }
                }

                if (!decision.ShouldTrigger)
                    return;

                _animator.Start(decision.Start, decision.End, _config, nowMs);
                BeginAnimationLoop();
                RenderCurrentFrame(nowMs);
            }

            private void OnConfigReloadTick(object sender, EventArgs e)
            {
                _reloadDebounceTimer.Stop();
                TrailConfig updated;
                if (!TrailConfig.TryLoadFromFile(_configPath, out updated))
                    return;

                bool wasActionMode = IsActionMode();
                string oldUri = _config.IpcUri;
                _config = updated;
                bool isActionMode = IsActionMode();

                _detector.UpdateMinJumpDistance(_config.MinJumpDistance);
                _useVsync = _config.Vsync;
                _targetFrameMs = ComputeFrameIntervalMs(_config.Fps);
                _cursorTimer.Interval = isActionMode ? 250 : 25;

                if (wasActionMode != isActionMode)
                {
                    _focusGeneration++;
                    CancelActiveResolve();
                    _settleTimer.Stop();
                    _pendingContainer = null;
                    _settleAttemptsRemaining = 0;

                    if (isActionMode)
                    {
                        if (_lastSeenContainer != null)
                        {
                            _actionState.Seed(_lastSeenContainer, _lastSeenContainer.Center);
                        }
                    }
                    else
                    {
                        PointF2 nowPt = GetCurrentCursor();
                        _detector.RecordCursor(_clock.ElapsedMilliseconds, nowPt.X, nowPt.Y);
                    }
                }

                if (!string.Equals(oldUri, _config.IpcUri, StringComparison.OrdinalIgnoreCase))
                {
                    if (_ipc != null)
                        _ipc.Dispose();
                    _ipc = new GlazeIpcClient(_config.IpcUri, OnIpcFocusChanged, OnIpcInitialFocused, LogError);
                    _ipc.Start();
                }
            }

            private void OnCursorSampleTick(object sender, EventArgs e)
            {
                if (IsActionMode())
                {
                    FocusContainer current = _actionState.LastContainer;
                    if (current != null)
                    {
                        PointF2? win32Caret = _actionResolver.TryGetWin32CaretForContainer(current);
                        if (win32Caret.HasValue)
                        {
                            _actionState.UpdateLastActionPointIfSame(current.Id, win32Caret.Value);
                        }
                    }
                    return;
                }

                PointF2 pt = GetCurrentCursor();
                _detector.RecordCursor(_clock.ElapsedMilliseconds, pt.X, pt.Y);
            }

            private void OnIpcInitialFocused(FocusContainer container)
            {
                MarshalToUi(delegate
                {
                    if (_disposed || container == null)
                        return;

                    if (_lastSeenContainer == null)
                        _lastSeenContainer = container;

                    if (!IsActionMode() || _focusGeneration > 0 || _actionState.LastContainer != null)
                        return;

                    DateTime eventUtc = DateTime.UtcNow;
                    Task.Run(async () =>
                    {
                        try
                        {
                            PointF2 pt = await _actionResolver.ResolveTargetAsync(container, null, eventUtc, CancellationToken.None).ConfigureAwait(false);
                            MarshalToUi(delegate
                            {
                                if (!_disposed && IsActionMode() && _focusGeneration == 0 && _actionState.LastContainer == null)
                                {
                                    _actionState.Seed(container, pt);
                                }
                            });
                        }
                        catch (Exception ex)
                        {
                            LogError("Initial focus seed error: " + ex.Message);
                        }
                    });
                });
            }

            private void OnIpcFocusChanged(FocusContainer container)
            {
                MarshalToUi(delegate
                {
                    HandleFocusChanged(container);
                });
            }

            private void HandleFocusChanged(FocusContainer container)
            {
                if (container == null)
                    return;

                _lastSeenContainer = container;

                if (IsActionMode())
                {
                    HandleActionFocusChanged(container);
                    return;
                }

                PointF2 current = GetCurrentCursor();
                if (_detector.IsNearContainerCenter(container, current))
                {
                    _settleTimer.Stop();
                    _pendingContainer = null;
                    _settleAttemptsRemaining = 0;
                    EvaluateAndStart(container, current, true);
                }
                else
                {
                    // Record exact pre-jump cursor position in case cursor_jump arrives up to ~60ms after IPC
                    _detector.RecordCursor(_clock.ElapsedMilliseconds, current.X, current.Y);
                    _pendingContainer = container;
                    _settleAttemptsRemaining = 4;
                    _settleTimer.Stop();
                    _settleTimer.Start();
                }
            }

            private void CancelActiveResolve()
            {
                CancellationTokenSource prev = _resolveCts;
                _resolveCts = null;
                if (prev != null)
                {
                    try { prev.Cancel(); } catch { }
                }
            }

            private void HandleActionFocusChanged(FocusContainer container)
            {
                _settleTimer.Stop();
                _pendingContainer = null;
                _settleAttemptsRemaining = 0;

                long gen = ++_focusGeneration;
                CancelActiveResolve();

                CancellationTokenSource ownCts = new CancellationTokenSource();
                _resolveCts = ownCts;
                CancellationToken ct = ownCts.Token;

                DateTime eventUtc = DateTime.UtcNow;
                FocusContainer prevContainer = _actionState.LastContainer;

                Task.Run(async () =>
                {
                    try
                    {
                        PointF2 resolvedTarget = await _actionResolver.ResolveTargetAsync(container, prevContainer, eventUtc, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested)
                            return;

                        PointF2? outgoingPoint = _actionResolver.TryReadOutgoingWezTermPoint(prevContainer, eventUtc);

                        MarshalToUi(delegate
                        {
                            if (_disposed || !IsActionMode() || gen != _focusGeneration)
                                return;

                            long nowMs = _clock.ElapsedMilliseconds;
                            JumpDecision decision = _actionState.EvaluateTransition(
                                container,
                                resolvedTarget,
                                outgoingPoint,
                                _animator.GetHeadAt(nowMs),
                                _config.MinJumpDistance);

                            if (!decision.ShouldTrigger)
                                return;

                            _animator.Start(decision.Start, decision.End, _config, nowMs);
                            BeginAnimationLoop();
                            RenderCurrentFrame(nowMs);
                        });
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        LogError("Action target resolve error: " + ex.Message);
                    }
                    finally
                    {
                        try { ownCts.Dispose(); } catch { }
                    }
                });
            }

            private void OnSettleTick(object sender, EventArgs e)
            {
                if (IsActionMode())
                {
                    _settleTimer.Stop();
                    _pendingContainer = null;
                    _settleAttemptsRemaining = 0;
                    return;
                }

                FocusContainer pending = _pendingContainer;
                if (pending == null)
                {
                    _settleTimer.Stop();
                    return;
                }

                _settleAttemptsRemaining--;
                PointF2 current = GetCurrentCursor();
                bool isFinalAttempt = (_settleAttemptsRemaining <= 0);

                if (_detector.IsNearContainerCenter(pending, current) || isFinalAttempt)
                {
                    _settleTimer.Stop();
                    _pendingContainer = null;
                    _settleAttemptsRemaining = 0;
                    EvaluateAndStart(pending, current, true);
                }
                else
                {
                    EvaluateAndStart(pending, current, false);
                }
            }

            private void EvaluateAndStart(FocusContainer container, PointF2 currentCursor, bool commitIfNotNearCenter)
            {
                long nowMs = _clock.ElapsedMilliseconds;
                JumpDecision decision = _detector.EvaluateFocusChange(
                    container,
                    currentCursor,
                    nowMs,
                    _animator.GetHeadAt(nowMs),
                    commitIfNotNearCenter);

                if (decision.ShouldTrigger || commitIfNotNearCenter)
                {
                    _detector.RecordCursor(nowMs, currentCursor.X, currentCursor.Y);
                }

                if (!decision.ShouldTrigger)
                    return;

                _animator.Start(decision.Start, decision.End, _config, nowMs);
                BeginAnimationLoop();
                RenderCurrentFrame(nowMs);
            }

            private void BeginAnimationLoop()
            {
                if (!_highResTimerActive)
                {
                    timeBeginPeriod(1);
                    _highResTimerActive = true;
                }
                if (!_animRunning)
                {
                    _animRunning = true;
                    Interlocked.Exchange(ref _framePending, 0);
                    _pacerWake.Set();
                }
            }

            private void EndAnimationLoop()
            {
                if (_animRunning)
                {
                    _animRunning = false;
                    _pacerWake.Reset();
                }
                _overlay.HideOverlay();
                if (_highResTimerActive)
                {
                    timeEndPeriod(1);
                    _highResTimerActive = false;
                }
            }

            private void PacerLoop()
            {
                while (!_pacerShutdown)
                {
                    try
                    {
                        _pacerWake.Wait();
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }

                    if (_pacerShutdown)
                        break;

                    while (_animRunning && !_pacerShutdown)
                    {
                        WaitNextFrame(_clock, _useVsync, _targetFrameMs);

                        if (!_animRunning || _pacerShutdown)
                            break;

                        if (Interlocked.CompareExchange(ref _framePending, 1, 0) == 0)
                        {
                            if (!MarshalToUi(OnPacedFrameTick))
                            {
                                Interlocked.Exchange(ref _framePending, 0);
                            }
                        }
                    }
                }
            }

            private void OnPacedFrameTick()
            {
                Interlocked.Exchange(ref _framePending, 0);
                if (!_animRunning || _disposed)
                    return;

                RenderCurrentFrame(_clock.ElapsedMilliseconds);
            }

            private void RenderCurrentFrame(long nowMs)
            {
                TrailFrame frame = _animator.Sample(nowMs);
                if (frame.IsFinished)
                {
                    EndAnimationLoop();
                    return;
                }

                _overlay.RenderFrame(frame.Bounds, frame, _config);
            }

            private bool MarshalToUi(Action action)
            {
                if (_disposed || !_invoker.IsHandleCreated || _invoker.IsDisposed)
                    return false;

                try
                {
                    _invoker.BeginInvoke(action);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            private static int ComputeFrameIntervalMs(int fps)
            {
                int safeFps = Math.Max(15, Math.Min(240, fps));
                return Math.Max(4, (int)Math.Round(1000.0 / safeFps));
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;

                EndAnimationLoop();
                _pacerShutdown = true;
                try { _pacerWake.Set(); } catch { }
                if (_pacerThread != null && _pacerThread.IsAlive)
                {
                    try { _pacerThread.Join(500); } catch { }
                }
                _pacerWake.Dispose();

                _cursorTimer.Stop();
                _settleTimer.Stop();
                _reloadDebounceTimer.Stop();

                CancelActiveResolve();

                if (_configWatcher != null)
                    _configWatcher.Dispose();
                if (_wezTermPaneWatcher != null)
                    _wezTermPaneWatcher.Dispose();
                if (_ipc != null)
                    _ipc.Dispose();

                _cursorTimer.Dispose();
                _settleTimer.Dispose();
                _reloadDebounceTimer.Dispose();
                _overlay.Dispose();
                _invoker.Dispose();
            }
        }
    }
}
