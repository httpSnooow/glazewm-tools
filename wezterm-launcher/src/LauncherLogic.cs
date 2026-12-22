using System;
using System.Collections.Generic;
using System.Globalization;

namespace GlazeWezTermLauncher
{
    public enum LaunchMode
    {
        WarmCliSpawn,
        ColdGui
    }

    public enum GuardAction
    {
        None,
        CaptureOnly,
        CloakThenHideRegion,
        SkipWindow,
        RevealAfterPaint,
        RevealNow
    }

    public sealed class SocketCandidate
    {
        public string FileName { get; private set; }
        public string FullPath { get; private set; }
        public DateTime LastWriteUtc { get; private set; }

        public SocketCandidate(string fileName, string fullPath, DateTime lastWriteUtc)
        {
            FileName = fileName;
            FullPath = fullPath;
            LastWriteUtc = lastWriteUtc;
        }
    }

    public static class SocketResolver
    {
        private const string Prefix = "gui-sock-";

        public static string FindLiveSocket(IEnumerable<SocketCandidate> candidates, Func<int, bool> isPidAlive)
        {
            if (candidates == null || isPidAlive == null)
                return null;

            SocketCandidate best = null;
            int bestPid = -1;

            foreach (SocketCandidate candidate in candidates)
            {
                if (candidate == null || string.IsNullOrEmpty(candidate.FileName) || string.IsNullOrEmpty(candidate.FullPath))
                    continue;

                int pid;
                if (!TryParseSocketPid(candidate.FileName, out pid))
                    continue;

                if (!isPidAlive(pid))
                    continue;

                if (best == null ||
                    candidate.LastWriteUtc > best.LastWriteUtc ||
                    (candidate.LastWriteUtc == best.LastWriteUtc && pid > bestPid))
                {
                    best = candidate;
                    bestPid = pid;
                }
            }

            return best != null ? best.FullPath : null;
        }

        public static bool MatchesExpectedExecutable(string actualPath, string expectedPath)
        {
            if (string.IsNullOrWhiteSpace(expectedPath))
                return true;

            if (string.IsNullOrWhiteSpace(actualPath))
                return false;

            string normActual = NormalizePath(actualPath);
            string normExpected = NormalizePath(expectedPath);
            return string.Equals(normActual, normExpected, StringComparison.OrdinalIgnoreCase);
        }

        public static string SelectWezTermInstallDir(
            string localProgramsDir,
            string programFilesDir,
            IEnumerable<string> pathDirs,
            Func<string, bool> hasGuiBinary)
        {
            if (hasGuiBinary == null)
                return localProgramsDir;

            string[] preferred = new string[] { localProgramsDir, programFilesDir };
            for (int i = 0; i < preferred.Length; i++)
            {
                string dir = preferred[i];
                if (!string.IsNullOrWhiteSpace(dir) && hasGuiBinary(dir))
                    return dir;
            }

            if (pathDirs != null)
            {
                foreach (string raw in pathDirs)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                        continue;

                    string dir = raw.Trim();
                    if (hasGuiBinary(dir))
                        return dir;
                }
            }

            return !string.IsNullOrWhiteSpace(localProgramsDir) ? localProgramsDir : programFilesDir;
        }

        private static string NormalizePath(string path)
        {
            string trimmed = path.Trim().Replace('/', '\\');
            while (trimmed.Length > 3 && trimmed.EndsWith("\\", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 1);
            }
            return trimmed;
        }

        private static bool TryParseSocketPid(string fileName, out int pid)
        {
            pid = 0;
            if (!fileName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                return false;

            string suffix = fileName.Substring(Prefix.Length);
            if (string.IsNullOrEmpty(suffix))
                return false;

            int parsed;
            if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) || parsed <= 0)
                return false;

            pid = parsed;
            return true;
        }
    }

    public sealed class LaunchPlan
    {
        public LaunchMode Mode { get; private set; }
        public string ExecutablePath { get; private set; }
        public string Arguments { get; private set; }
        public string WorkingDirectory { get; private set; }
        public string UnixSocketPath { get; private set; }
        public bool CreateNoWindow { get; private set; }

        public LaunchPlan(
            LaunchMode mode,
            string executablePath,
            string arguments,
            string workingDirectory,
            string unixSocketPath,
            bool createNoWindow)
        {
            Mode = mode;
            ExecutablePath = executablePath;
            Arguments = arguments;
            WorkingDirectory = workingDirectory;
            UnixSocketPath = unixSocketPath;
            CreateNoWindow = createNoWindow;
        }
    }

    public static class LaunchPlanBuilder
    {
        public static LaunchPlan Build(
            string liveSocketPath,
            string weztermCliPath,
            string weztermGuiPath,
            string cwd)
        {
            string safeCwd = string.IsNullOrWhiteSpace(cwd) ? null : cwd.Trim();

            if (!string.IsNullOrWhiteSpace(liveSocketPath) && !string.IsNullOrWhiteSpace(weztermCliPath))
            {
                string args = "-n cli spawn --new-window";
                if (safeCwd != null)
                {
                    args += " --cwd " + QuoteArg(safeCwd);
                }

                return new LaunchPlan(
                    LaunchMode.WarmCliSpawn,
                    weztermCliPath,
                    args,
                    safeCwd,
                    liveSocketPath,
                    createNoWindow: true);
            }

            string coldArgs = "start --position=-32000,-32000";
            if (safeCwd != null)
            {
                coldArgs += " --cwd " + QuoteArg(safeCwd);
            }

            return new LaunchPlan(
                LaunchMode.ColdGui,
                weztermGuiPath,
                coldArgs,
                safeCwd,
                unixSocketPath: null,
                createNoWindow: false);
        }

        private static string QuoteArg(string value)
        {
            // Double trailing backslashes so Windows CRT argv parsing does not escape the closing quote.
            int trailingBackslashes = 0;
            for (int i = value.Length - 1; i >= 0 && value[i] == '\\'; i--)
            {
                trailingBackslashes++;
            }

            string escaped = value.Replace("\"", "\\\"");
            if (trailingBackslashes > 0)
            {
                escaped += new string('\\', trailingBackslashes);
            }
            return "\"" + escaped + "\"";
        }
    }

    public struct WindowRect
    {
        public int Left { get; private set; }
        public int Top { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }

        public WindowRect(int left, int top, int width, int height)
            : this()
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }
    }

    public sealed class FlashGuardStateMachine
    {
        private readonly long _maxHideAfterShowMs;
        private readonly long _maxHideWithoutShowMs;
        private WindowRect _initialRect;
        private long _createdAtMs;
        private long? _shownAtMs;

        public bool IsCaptured { get; private set; }
        public bool IsHidden { get; private set; }
        public bool IsRevealed { get; private set; }

        public FlashGuardStateMachine(long maxHideAfterShowMs, long maxHideWithoutShowMs)
        {
            _maxHideAfterShowMs = maxHideAfterShowMs;
            _maxHideWithoutShowMs = maxHideWithoutShowMs;
        }

        public GuardAction OnWindowCreated(WindowRect rect, long nowMs, bool alreadyHidden)
        {
            if (IsRevealed || IsCaptured)
                return GuardAction.None;

            if (alreadyHidden)
                return GuardAction.SkipWindow;

            _initialRect = rect;
            _createdAtMs = nowMs;
            IsCaptured = true;
            return GuardAction.CaptureOnly;
        }

        public void MarkRegionHidden()
        {
            IsHidden = true;
        }

        public GuardAction OnWindowShown(WindowRect rect, long nowMs)
        {
            return HandleVisibleEvent(rect, nowMs);
        }

        public GuardAction OnWindowMoved(WindowRect rect, bool isVisible, long nowMs)
        {
            if (!isVisible)
                return GuardAction.None;

            return HandleVisibleEvent(rect, nowMs);
        }

        public GuardAction OnTick(long nowMs)
        {
            if (!IsHidden || IsRevealed)
                return GuardAction.None;

            if (_shownAtMs.HasValue && (nowMs - _shownAtMs.Value) >= _maxHideAfterShowMs)
                return GuardAction.RevealNow;

            if (!_shownAtMs.HasValue && (nowMs - _createdAtMs) >= _maxHideWithoutShowMs)
                return GuardAction.RevealNow;

            return GuardAction.None;
        }

        public void MarkRevealed()
        {
            IsHidden = false;
            IsRevealed = true;
        }

        private GuardAction HandleVisibleEvent(WindowRect rect, long nowMs)
        {
            if (!IsCaptured || IsRevealed)
                return GuardAction.None;

            if (!_shownAtMs.HasValue)
            {
                _shownAtMs = nowMs;
            }

            bool moved = HasMovedFromInitialPosition(rect);

            if (!IsHidden)
            {
                if (moved)
                {
                    IsRevealed = true;
                    return GuardAction.None;
                }
                return GuardAction.CloakThenHideRegion;
            }

            if (moved)
                return GuardAction.RevealAfterPaint;

            return GuardAction.None;
        }

        public static bool IsOffscreen(WindowRect rect)
        {
            return rect.Left <= -10000 || rect.Top <= -10000;
        }

        private bool HasMovedFromInitialPosition(WindowRect rect)
        {
            return rect.Left != _initialRect.Left || rect.Top != _initialRect.Top;
        }
    }
}
