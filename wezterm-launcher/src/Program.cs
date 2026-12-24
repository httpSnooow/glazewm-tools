using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GlazeWezTermLauncher
{
    internal static class Program
    {
        private const string WezTermWindowClass = "org.wezfurlong.wezterm";

        private const uint EVENT_OBJECT_CREATE = 0x8000;
        private const uint EVENT_OBJECT_SHOW = 0x8002;
        private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        private const int OBJID_WINDOW = 0;

        private const int NULLREGION = 1;
        private const int DWMWA_CLOAKED = 14;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint RDW_INVALIDATE = 0x0001;
        private const uint RDW_ALLCHILDREN = 0x0080;
        private const uint RDW_UPDATENOW = 0x0100;

        private const uint PM_REMOVE = 0x0001;
        private const uint QS_ALLINPUT = 0x04FF;

        private const long PaintSettleDelayMs = 20;
        private const long MaxHideAfterShowMs = 260;
        private const long MaxHideWithoutShowMs = 1400;
        private const long MaxLauncherLifetimeMs = 3000;

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            [PreserveSig]
            int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppvObject);
        }

        [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationViewCollection
        {
            int Unused1();
            int Unused2();
            int Unused3();
            [PreserveSig]
            int GetViewForHwnd(IntPtr hwnd, [MarshalAs(UnmanagedType.IUnknown)] out object view);
        }

        [ComImport, Guid("372E1D3B-38D3-42E4-A15B-8AB2B178F513"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationView
        {
            int Unused1();
            int Unused2();
            int Unused3();
            int Unused4();
            int Unused5();
            int Unused6();
            int Unused7();
            int Unused8();
            int Unused9();
            [PreserveSig]
            int SetCloak(uint cloakType, int cloakFlag);
        }

        private delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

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
        private static extern bool PeekMessage(
            out MSG lpMsg,
            IntPtr hWnd,
            uint wMsgFilterMin,
            uint wMsgFilterMax,
            uint wRemoveMsg);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern uint MsgWaitForMultipleObjects(
            uint nCount,
            IntPtr[] pHandles,
            bool bWaitAll,
            uint dwMilliseconds,
            uint dwWakeMask);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        [DllImport("user32.dll")]
        private static extern int GetWindowRgnBox(IntPtr hWnd, out RECT lprc);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        private static WinEventDelegate _winEventCallback;
        private static IApplicationViewCollection _viewCollection;

        [STAThread]
        public static int Main(string[] args)
        {
            EnablePerMonitorDpiV2();

            string cwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            bool forceCold = false;
            bool disableHide = false;
            string extraCmd = null;

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--cwd", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    cwd = args[++i];
                }
                else if (string.Equals(args[i], "--cold", StringComparison.OrdinalIgnoreCase))
                {
                    forceCold = true;
                }
                else if (string.Equals(args[i], "--no-hide", StringComparison.OrdinalIgnoreCase))
                {
                    disableHide = true;
                }
                else if (string.Equals(args[i], "--exec", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    extraCmd = args[++i];
                }
            }

            string wezDir = ResolveWezTermDir();
            string wezCli = Path.Combine(wezDir, "wezterm.exe");
            string wezGui = Path.Combine(wezDir, "wezterm-gui.exe");

            if (!File.Exists(wezGui))
                return 1;

            string liveSocket = forceCold ? null : FindLiveWezTermSocket(wezGui);
            LaunchPlan plan = LaunchPlanBuilder.Build(
                liveSocket,
                File.Exists(wezCli) ? wezCli : null,
                wezGui,
                cwd);

            if (disableHide)
            {
                StartPlan(plan, extraCmd);
                return 0;
            }

            InitShellViewCollection();
            RunWithFlashGuard(plan, wezGui, cwd, extraCmd);
            return 0;
        }

        private static void RunWithFlashGuard(LaunchPlan primaryPlan, string wezGuiPath, string cwd, string extraCmd)
        {
            HashSet<IntPtr> existingHwnds = SnapshotWezTermWindows();
            FlashGuardStateMachine guard = new FlashGuardStateMachine(MaxHideAfterShowMs, MaxHideWithoutShowMs);
            Stopwatch clock = Stopwatch.StartNew();

            IntPtr capturedHwnd = IntPtr.Zero;
            long? revealAtMs = null;
            bool done = false;

            Action restoreNow = delegate
            {
                if (capturedHwnd != IntPtr.Zero)
                {
                    if (guard.IsHidden)
                    {
                        SetWindowRgn(capturedHwnd, IntPtr.Zero, true);
                        RedrawWindow(capturedHwnd, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_UPDATENOW | RDW_ALLCHILDREN);
                        guard.MarkRevealed();
                    }
                    TrySetAppViewCloak(capturedHwnd, false);
                    WindowRect cur = ReadWindowRect(capturedHwnd);
                    if (FlashGuardStateMachine.IsOffscreen(cur))
                    {
                        SetWindowPos(capturedHwnd, IntPtr.Zero, 200, 150, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                    }
                }
                done = true;
            };

            Action<IntPtr, GuardAction> handleAction = delegate(IntPtr hwnd, GuardAction action)
            {
                if (action == GuardAction.CloakThenHideRegion)
                {
                    // 1. Instant non-blocking DWM cloak (~2ms) before VSync can show center flash
                    TrySetAppViewCloak(hwnd, true);
                    // 2. Apply empty 0x0 region while cloaked (preserves ExStyle / WS_EX_ACCEPTFILES)
                    HideWithEmptyRegion(hwnd);
                    guard.MarkRegionHidden();
                    // 3. Uncloak so GlazeWM manages and tiles the 0x0-clipped window immediately
                    TrySetAppViewCloak(hwnd, false);

                    // 4. Re-check rect in case GlazeWM already tiled while SetWindowRgn was syncing
                    WindowRect postRect = ReadWindowRect(hwnd);
                    if (guard.OnWindowMoved(postRect, IsWindowVisible(hwnd), clock.ElapsedMilliseconds) == GuardAction.RevealAfterPaint &&
                        !revealAtMs.HasValue)
                    {
                        revealAtMs = clock.ElapsedMilliseconds + PaintSettleDelayMs;
                    }
                }
                else if (action == GuardAction.RevealAfterPaint && !revealAtMs.HasValue)
                {
                    revealAtMs = clock.ElapsedMilliseconds + PaintSettleDelayMs;
                }
            };

            _winEventCallback = delegate(
                IntPtr hook,
                uint ev,
                IntPtr hwnd,
                int idObject,
                int idChild,
                uint threadId,
                uint eventTime)
            {
                if (done || idObject != OBJID_WINDOW || idChild != 0 || hwnd == IntPtr.Zero)
                    return;

                if (capturedHwnd == IntPtr.Zero)
                {
                    if (ev != EVENT_OBJECT_CREATE)
                        return;

                    if (existingHwnds.Contains(hwnd) || !IsWezTermWindow(hwnd))
                        return;

                    RECT rgnBox;
                    bool alreadyHidden = (GetWindowRgnBox(hwnd, out rgnBox) == NULLREGION) || IsWindowCloaked(hwnd);
                    WindowRect rect = ReadWindowRect(hwnd);
                    GuardAction action = guard.OnWindowCreated(rect, clock.ElapsedMilliseconds, alreadyHidden);
                    if (action == GuardAction.CaptureOnly)
                    {
                        capturedHwnd = hwnd;
                    }
                    else if (action == GuardAction.SkipWindow)
                    {
                        existingHwnds.Add(hwnd);
                    }
                    return;
                }

                if (hwnd != capturedHwnd || guard.IsRevealed)
                    return;

                if (ev == EVENT_OBJECT_SHOW)
                {
                    WindowRect rect = ReadWindowRect(hwnd);
                    GuardAction action = guard.OnWindowShown(rect, clock.ElapsedMilliseconds);
                    handleAction(hwnd, action);
                    if (guard.IsRevealed) done = true;
                }
                else if (ev == EVENT_OBJECT_LOCATIONCHANGE)
                {
                    WindowRect rect = ReadWindowRect(hwnd);
                    bool vis = IsWindowVisible(hwnd);
                    GuardAction action = guard.OnWindowMoved(rect, vis, clock.ElapsedMilliseconds);
                    handleAction(hwnd, action);
                    if (guard.IsRevealed) done = true;
                }
            };

            IntPtr hookHandle = SetWinEventHook(
                EVENT_OBJECT_CREATE,
                EVENT_OBJECT_LOCATIONCHANGE,
                IntPtr.Zero,
                _winEventCallback,
                0,
                0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

            Process launched = null;
            bool fallbackLaunched = false;
            timeBeginPeriod(1);

            try
            {
                launched = StartPlan(primaryPlan, extraCmd);

                while (!done && clock.ElapsedMilliseconds < MaxLauncherLifetimeMs)
                {
                    MSG msg;
                    while (PeekMessage(out msg, IntPtr.Zero, 0, 0, PM_REMOVE))
                    {
                        TranslateMessage(ref msg);
                        DispatchMessage(ref msg);
                    }

                    long now = clock.ElapsedMilliseconds;

                    if (revealAtMs.HasValue && now >= revealAtMs.Value)
                    {
                        restoreNow();
                        break;
                    }

                    if (guard.IsHidden)
                    {
                        if (capturedHwnd != IntPtr.Zero && !IsWindow(capturedHwnd))
                        {
                            guard.MarkRevealed();
                            break;
                        }

                        if (guard.OnTick(now) == GuardAction.RevealNow)
                        {
                            restoreNow();
                            break;
                        }
                    }
                    else if (primaryPlan.Mode == LaunchMode.WarmCliSpawn &&
                             !fallbackLaunched &&
                             capturedHwnd == IntPtr.Zero &&
                             launched != null &&
                             launched.HasExited &&
                             launched.ExitCode != 0)
                    {
                        fallbackLaunched = true;
                        LaunchPlan coldPlan = LaunchPlanBuilder.Build(null, null, wezGuiPath, cwd);
                        StartPlan(coldPlan, extraCmd);
                    }

                    MsgWaitForMultipleObjects(0, null, false, 4, QS_ALLINPUT);
                }
            }
            finally
            {
                timeEndPeriod(1);

                if (capturedHwnd != IntPtr.Zero && IsWindow(capturedHwnd))
                {
                    if (guard.IsHidden)
                    {
                        SetWindowRgn(capturedHwnd, IntPtr.Zero, true);
                        RedrawWindow(capturedHwnd, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_UPDATENOW | RDW_ALLCHILDREN);
                        guard.MarkRevealed();
                    }
                    TrySetAppViewCloak(capturedHwnd, false);
                    WindowRect cur = ReadWindowRect(capturedHwnd);
                    if (FlashGuardStateMachine.IsOffscreen(cur))
                    {
                        SetWindowPos(capturedHwnd, IntPtr.Zero, 200, 150, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                    }
                }

                if (hookHandle != IntPtr.Zero)
                {
                    UnhookWinEvent(hookHandle);
                }

                if (launched != null)
                {
                    try { launched.Dispose(); } catch { }
                }
            }
        }

        private static void InitShellViewCollection()
        {
            try
            {
                Type shellType = Type.GetTypeFromCLSID(new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239"));
                if (shellType == null)
                    return;

                IServiceProvider sp = Activator.CreateInstance(shellType) as IServiceProvider;
                if (sp == null)
                    return;

                Guid iid = new Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5");
                object obj;
                if (sp.QueryService(ref iid, ref iid, out obj) == 0)
                {
                    _viewCollection = obj as IApplicationViewCollection;
                }
            }
            catch
            {
                _viewCollection = null;
            }
        }

        private static bool TrySetAppViewCloak(IntPtr hwnd, bool cloak)
        {
            if (_viewCollection == null || hwnd == IntPtr.Zero)
                return false;

            int maxAttempts = cloak ? 8 : 1;
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                try
                {
                    object viewObj;
                    if (_viewCollection.GetViewForHwnd(hwnd, out viewObj) == 0 && viewObj != null)
                    {
                        IApplicationView view = viewObj as IApplicationView;
                        if (view != null && view.SetCloak(1, cloak ? 2 : 0) == 0)
                            return true;
                    }
                }
                catch
                {
                    return false;
                }

                if (attempt + 1 < maxAttempts)
                {
                    System.Threading.Thread.Sleep(1);
                }
            }

            return false;
        }

        private static bool IsWindowCloaked(IntPtr hwnd)
        {
            int cloaked;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) != 0)
                return false;
            return cloaked != 0;
        }

        private static void HideWithEmptyRegion(IntPtr hwnd)
        {
            IntPtr emptyRgn = CreateRectRgn(0, 0, 0, 0);
            if (emptyRgn == IntPtr.Zero)
                return;

            // On success, the OS owns the region handle; only delete on failure.
            if (SetWindowRgn(hwnd, emptyRgn, false) == 0)
            {
                DeleteObject(emptyRgn);
            }
        }

        private static Process StartPlan(LaunchPlan plan, string extraCmd)
        {
            string args = plan.Arguments ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(extraCmd))
            {
                if (plan.Mode == LaunchMode.WarmCliSpawn)
                {
                    args = args + " -- " + extraCmd;
                }
                else
                {
                    args = args + " --always-new-process -- " + extraCmd;
                }
            }

            ProcessStartInfo psi = new ProcessStartInfo(plan.ExecutablePath, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = plan.CreateNoWindow;
            if (!string.IsNullOrWhiteSpace(plan.WorkingDirectory) && Directory.Exists(plan.WorkingDirectory))
            {
                psi.WorkingDirectory = plan.WorkingDirectory;
            }

            psi.EnvironmentVariables.Remove("WEZTERM_PANE");
            if (!string.IsNullOrEmpty(plan.UnixSocketPath))
            {
                psi.EnvironmentVariables["WEZTERM_UNIX_SOCKET"] = plan.UnixSocketPath;
            }
            else
            {
                psi.EnvironmentVariables.Remove("WEZTERM_UNIX_SOCKET");
            }

            return Process.Start(psi);
        }

        private static string FindLiveWezTermSocket(string expectedGuiPath)
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string sockDir = Path.Combine(userProfile, @".local\share\wezterm");
            if (!Directory.Exists(sockDir))
                return null;

            string normalizedExpected = expectedGuiPath;
            if (!string.IsNullOrEmpty(expectedGuiPath))
            {
                try { normalizedExpected = Path.GetFullPath(expectedGuiPath); } catch { }
            }

            HashSet<int> alivePids = new HashSet<int>();
            Process[] procs = Process.GetProcessesByName("wezterm-gui");
            for (int i = 0; i < procs.Length; i++)
            {
                try
                {
                    if (!string.IsNullOrEmpty(normalizedExpected))
                    {
                        string procPath = Path.GetFullPath(procs[i].MainModule.FileName);
                        if (!SocketResolver.MatchesExpectedExecutable(procPath, normalizedExpected))
                            continue;
                    }
                    alivePids.Add(procs[i].Id);
                }
                catch
                {
                }
                finally
                {
                    try { procs[i].Dispose(); } catch { }
                }
            }

            if (alivePids.Count == 0)
                return null;

            string[] files;
            try
            {
                files = Directory.GetFiles(sockDir, "gui-sock-*");
            }
            catch
            {
                return null;
            }

            List<SocketCandidate> candidates = new List<SocketCandidate>(files.Length);
            for (int i = 0; i < files.Length; i++)
            {
                string fullPath = files[i];
                try
                {
                    candidates.Add(new SocketCandidate(
                        Path.GetFileName(fullPath),
                        fullPath,
                        File.GetLastWriteTimeUtc(fullPath)));
                }
                catch
                {
                }
            }

            return SocketResolver.FindLiveSocket(candidates, pid => alivePids.Contains(pid));
        }

        private static string ResolveWezTermDir()
        {
            string localPrograms = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Programs\WezTerm");
            string programFiles = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WezTerm");
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

            return SocketResolver.SelectWezTermInstallDir(
                localPrograms,
                programFiles,
                pathEnv.Split(';'),
                dir => File.Exists(Path.Combine(dir, "wezterm-gui.exe")));
        }

        private static HashSet<IntPtr> SnapshotWezTermWindows()
        {
            HashSet<IntPtr> result = new HashSet<IntPtr>();
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (IsWezTermWindow(hWnd))
                {
                    result.Add(hWnd);
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }

        private static bool IsWezTermWindow(IntPtr hWnd)
        {
            StringBuilder sb = new StringBuilder(64);
            int len = GetClassName(hWnd, sb, sb.Capacity);
            return len > 0 && string.Equals(sb.ToString(), WezTermWindowClass, StringComparison.Ordinal);
        }

        private static WindowRect ReadWindowRect(IntPtr hWnd)
        {
            RECT r;
            if (!GetWindowRect(hWnd, out r))
                return new WindowRect(0, 0, 0, 0);
            return new WindowRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        private static void EnablePerMonitorDpiV2()
        {
            try
            {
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
    }
}
