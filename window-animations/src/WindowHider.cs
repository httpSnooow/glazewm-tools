using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GlazeWindowAnimations
{
    public sealed class HiddenWindowSnapshot
    {
        public IntPtr Handle { get; private set; }
        public bool HadLayeredStyle { get; private set; }
        public long OriginalExStyle { get; private set; }
        public bool HadLwa { get; private set; }
        public uint OriginalColorKey { get; private set; }
        public byte OriginalAlpha { get; private set; }
        public uint OriginalLwaFlags { get; private set; }

        public HiddenWindowSnapshot(
            IntPtr handle,
            bool hadLayeredStyle,
            long originalExStyle,
            bool hadLwa,
            uint originalColorKey,
            byte originalAlpha,
            uint originalLwaFlags)
        {
            Handle = handle;
            HadLayeredStyle = hadLayeredStyle;
            OriginalExStyle = originalExStyle;
            HadLwa = hadLwa;
            OriginalColorKey = originalColorKey;
            OriginalAlpha = originalAlpha;
            OriginalLwaFlags = originalLwaFlags;
        }

        public string SerializeLine()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                Handle.ToInt64(),
                HadLayeredStyle ? 1 : 0,
                OriginalExStyle,
                HadLwa ? 1 : 0,
                OriginalColorKey,
                OriginalAlpha,
                OriginalLwaFlags);
        }

        public static bool TryParseLine(string line, out HiddenWindowSnapshot snapshot)
        {
            snapshot = null;
            if (string.IsNullOrWhiteSpace(line))
                return false;

            string[] parts = line.Trim().Split('|');
            if (parts.Length != 7)
                return false;

            long hwndLong;
            int hadLayeredInt;
            long origExStyle;
            int hadLwaInt;
            uint crKey;
            byte alpha;
            uint lwaFlags;

            if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out hwndLong) || hwndLong == 0)
                return false;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out hadLayeredInt))
                return false;
            if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out origExStyle))
                return false;
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out hadLwaInt))
                return false;
            if (!uint.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out crKey))
                return false;
            if (!byte.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out alpha))
                return false;
            if (!uint.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out lwaFlags))
                return false;

            // A valid Hide snapshot never has WS_EX_LAYERED without LWA attributes (UpdateLayeredWindow).
            if (hadLayeredInt != 0 && hadLwaInt == 0)
                return false;

            snapshot = new HiddenWindowSnapshot(
                new IntPtr(hwndLong),
                hadLayeredInt != 0,
                origExStyle,
                hadLwaInt != 0,
                crKey,
                alpha,
                lwaFlags);
            return true;
        }
    }

    public interface IWindowStyleBackend
    {
        bool IsWindow(IntPtr hwnd);
        bool IsWindowCloaked(IntPtr hwnd);
        long GetExStyle(IntPtr hwnd);
        bool SetExStyle(IntPtr hwnd, long exStyle);
        bool TryGetLayeredAttributes(IntPtr hwnd, out uint colorKey, out byte alpha, out uint flags);
        bool TrySetLayeredAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags);
    }

    public sealed class Win32WindowStyleBackend : IWindowStyleBackend
    {
        private const int GWL_EXSTYLE = -20;
        private const int DWMWA_CLOAKED = 14;

        [DllImport("kernel32.dll")]
        private static extern void SetLastError(uint dwErrCode);

        [DllImport("user32.dll", EntryPoint = "IsWindow")]
        private static extern bool Win32IsWindow(IntPtr hWnd);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint pcrKey, out byte pbAlpha, out uint pdwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        public bool IsWindow(IntPtr hwnd)
        {
            return hwnd != IntPtr.Zero && Win32IsWindow(hwnd);
        }

        public bool IsWindowCloaked(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return false;

            int cloaked = 0;
            int hr = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int));
            return hr == 0 && cloaked != 0;
        }

        public long GetExStyle(IntPtr hwnd)
        {
            if (IntPtr.Size == 8)
                return GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
            return GetWindowLong32(hwnd, GWL_EXSTYLE);
        }

        public bool SetExStyle(IntPtr hwnd, long exStyle)
        {
            SetLastError(0);
            if (IntPtr.Size == 8)
            {
                IntPtr prev = SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
                return prev != IntPtr.Zero || Marshal.GetLastWin32Error() == 0;
            }
            else
            {
                int prev = SetWindowLong32(hwnd, GWL_EXSTYLE, (int)exStyle);
                return prev != 0 || Marshal.GetLastWin32Error() == 0;
            }
        }

        public bool TryGetLayeredAttributes(IntPtr hwnd, out uint colorKey, out byte alpha, out uint flags)
        {
            return GetLayeredWindowAttributes(hwnd, out colorKey, out alpha, out flags);
        }

        public bool TrySetLayeredAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags)
        {
            return SetLayeredWindowAttributes(hwnd, colorKey, alpha, flags);
        }
    }

    public sealed class WindowHider : IDisposable
    {
        private const long WS_EX_LAYERED = 0x00080000L;
        private const uint LWA_ALPHA = 0x00000002;

        private readonly IWindowStyleBackend _backend;
        private readonly string _journalPath;
        private readonly Dictionary<IntPtr, HiddenWindowSnapshot> _hidden = new Dictionary<IntPtr, HiddenWindowSnapshot>();
        private int _batchDepth;
        private bool _journalDirty;
        private bool _disposed;

        private static readonly object _tackyCacheLock = new object();
        private static HashSet<uint> _cachedTackyPids = new HashSet<uint>();
        private static long _cachedTackyTicks;

        private const uint MOVEFILE_REPLACE_EXISTING = 0x00000001;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        public static List<IntPtr> FindVisibleTackyBorderHandles()
        {
            List<IntPtr> handles = new List<IntPtr>();
            HashSet<uint> tackyPids = GetCachedTackyPids(false);

            if (tackyPids.Count > 0)
            {
                CollectBorderHandlesForPids(tackyPids, handles);
                if (handles.Count > 0)
                    return handles;
            }

            // Refresh once if cache was empty or tacky-borders restarted.
            tackyPids = GetCachedTackyPids(true);
            if (tackyPids.Count > 0)
            {
                CollectBorderHandlesForPids(tackyPids, handles);
            }
            return handles;
        }

        private static HashSet<uint> GetCachedTackyPids(bool forceRefresh)
        {
            long now = Environment.TickCount;
            lock (_tackyCacheLock)
            {
                if (!forceRefresh && _cachedTackyPids.Count > 0 && unchecked(now - _cachedTackyTicks) < 5000)
                {
                    return new HashSet<uint>(_cachedTackyPids);
                }

                HashSet<uint> refreshed = new HashSet<uint>();
                try
                {
                    Process[] procs = Process.GetProcessesByName("tacky-borders");
                    for (int i = 0; i < procs.Length; i++)
                    {
                        try { refreshed.Add((uint)procs[i].Id); } catch { }
                        try { procs[i].Dispose(); } catch { }
                    }
                }
                catch
                {
                }

                _cachedTackyPids = refreshed;
                _cachedTackyTicks = now;
                return new HashSet<uint>(refreshed);
            }
        }

        private static void CollectBorderHandlesForPids(HashSet<uint> tackyPids, List<IntPtr> handles)
        {
            StringBuilder cls = new StringBuilder(64);
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (!tackyPids.Contains(pid) || !IsWindowVisible(hWnd))
                    return true;

                cls.Length = 0;
                if (GetClassNameW(hWnd, cls, cls.Capacity) > 0 &&
                    string.Equals(cls.ToString(), "border", StringComparison.OrdinalIgnoreCase))
                {
                    handles.Add(hWnd);
                }
                return true;
            }, IntPtr.Zero);
        }

        public void BeginBatch()
        {
            _batchDepth++;
        }

        public void EndBatch()
        {
            if (_batchDepth > 0)
                _batchDepth--;

            if (_batchDepth == 0 && _journalDirty)
            {
                _journalDirty = false;
                PersistJournalNow();
            }
        }

        public static string DefaultJournalPath
        {
            get { return Path.Combine(Path.GetTempPath(), "glazewm-window-animations-active.txt"); }
        }

        public int HiddenCount
        {
            get { return _hidden.Count; }
        }

        public WindowHider(IWindowStyleBackend backend, string journalPath)
        {
            _backend = backend ?? new Win32WindowStyleBackend();
            _journalPath = string.IsNullOrWhiteSpace(journalPath) ? DefaultJournalPath : journalPath;
        }

        public bool TryHide(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero)
                return false;

            if (_hidden.ContainsKey(hwnd))
                return true;

            if (!_backend.IsWindow(hwnd) || _backend.IsWindowCloaked(hwnd))
                return false;

            long origExStyle = _backend.GetExStyle(hwnd);
            bool hadLayered = (origExStyle & WS_EX_LAYERED) != 0;

            uint origCrKey = 0;
            byte origAlpha = 255;
            uint origLwaFlags = 0;
            bool hadLwa = false;

            if (hadLayered)
            {
                hadLwa = _backend.TryGetLayeredAttributes(hwnd, out origCrKey, out origAlpha, out origLwaFlags);
                if (!hadLwa)
                {
                    // Window uses UpdateLayeredWindow (per-pixel alpha); mutating LWA would corrupt it.
                    return false;
                }
            }
            else
            {
                if (!_backend.SetExStyle(hwnd, origExStyle | WS_EX_LAYERED))
                    return false;
            }

            if (!_backend.TrySetLayeredAttributes(hwnd, 0, 0, LWA_ALPHA))
            {
                if (!hadLayered)
                    _backend.SetExStyle(hwnd, origExStyle);
                return false;
            }

            _hidden[hwnd] = new HiddenWindowSnapshot(hwnd, hadLayered, origExStyle, hadLwa, origCrKey, origAlpha, origLwaFlags);
            PersistJournal();
            return true;
        }

        public void ReassertHidden()
        {
            if (_disposed || _hidden.Count == 0)
                return;

            foreach (KeyValuePair<IntPtr, HiddenWindowSnapshot> kv in _hidden)
            {
                if (!_backend.IsWindow(kv.Key))
                    continue;

                long curEx = _backend.GetExStyle(kv.Key);
                if ((curEx & WS_EX_LAYERED) == 0)
                    _backend.SetExStyle(kv.Key, curEx | WS_EX_LAYERED);

                _backend.TrySetLayeredAttributes(kv.Key, 0, 0, LWA_ALPHA);
            }
        }

        public void Restore(IntPtr hwnd)
        {
            HiddenWindowSnapshot snap;
            if (!_hidden.TryGetValue(hwnd, out snap))
                return;

            _hidden.Remove(hwnd);
            RestoreSnapshot(snap);
            PersistJournal();
        }

        public void RestoreAll()
        {
            if (_hidden.Count > 0)
            {
                List<HiddenWindowSnapshot> list = new List<HiddenWindowSnapshot>(_hidden.Values);
                _hidden.Clear();
                for (int i = 0; i < list.Count; i++)
                {
                    RestoreSnapshot(list[i]);
                }
            }

            DeleteJournalQuietly();
        }

        public int RecoverFromJournal()
        {
            if (string.IsNullOrWhiteSpace(_journalPath) || !File.Exists(_journalPath))
                return 0;

            int restored = 0;
            try
            {
                string[] lines = File.ReadAllLines(_journalPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    HiddenWindowSnapshot snap;
                    if (!HiddenWindowSnapshot.TryParseLine(lines[i], out snap))
                        continue;

                    if (_backend.IsWindow(snap.Handle))
                    {
                        RestoreSnapshot(snap);
                        restored++;
                    }
                }
            }
            catch
            {
            }
            finally
            {
                DeleteJournalQuietly();
            }

            return restored;
        }

        private void RestoreSnapshot(HiddenWindowSnapshot snap)
        {
            if (snap == null || !_backend.IsWindow(snap.Handle))
                return;

            // Never mutate an UpdateLayeredWindow snapshot even if constructed externally.
            if (snap.HadLayeredStyle && !snap.HadLwa)
                return;

            try
            {
                if (snap.HadLayeredStyle && snap.HadLwa)
                {
                    _backend.TrySetLayeredAttributes(
                        snap.Handle,
                        snap.OriginalColorKey,
                        snap.OriginalAlpha,
                        snap.OriginalLwaFlags);
                }
                else
                {
                    // Restore full opacity before removing WS_EX_LAYERED to prevent stale alpha state.
                    _backend.TrySetLayeredAttributes(snap.Handle, 0, 255, LWA_ALPHA);
                    if (!snap.HadLayeredStyle)
                    {
                        _backend.SetExStyle(snap.Handle, snap.OriginalExStyle);
                    }
                }
            }
            catch
            {
            }
        }

        private void PersistJournal()
        {
            if (_batchDepth > 0)
            {
                _journalDirty = true;
                return;
            }
            PersistJournalNow();
        }

        private void PersistJournalNow()
        {
            if (string.IsNullOrWhiteSpace(_journalPath))
                return;

            if (_hidden.Count == 0)
            {
                DeleteJournalQuietly();
                return;
            }

            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (HiddenWindowSnapshot snap in _hidden.Values)
                {
                    sb.AppendLine(snap.SerializeLine());
                }
                string tmpPath = _journalPath + ".tmp";
                File.WriteAllText(tmpPath, sb.ToString());
                if (!MoveFileExW(tmpPath, _journalPath, MOVEFILE_REPLACE_EXISTING))
                {
                    if (File.Exists(_journalPath))
                        File.Delete(_journalPath);
                    File.Move(tmpPath, _journalPath);
                }
            }
            catch
            {
                try
                {
                    string tmpPath = _journalPath + ".tmp";
                    if (File.Exists(tmpPath))
                        File.Delete(tmpPath);
                }
                catch
                {
                }
            }
        }

        private void DeleteJournalQuietly()
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(_journalPath) && File.Exists(_journalPath))
                    File.Delete(_journalPath);
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            RestoreAll();
        }
    }
}
