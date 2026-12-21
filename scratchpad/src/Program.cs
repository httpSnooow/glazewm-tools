using System;
using System.IO;
using System.Reflection;
using System.Threading;

namespace GlazeScratchpad
{
    internal static class Program
    {
        private const string InvocationMutexName = "Local\\GlazeWMScratchpad_Invocation";
        private static string _logPath;

        public static int Main(string[] args)
        {
            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                ?? AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(exeDir, "scratchpad.log");

            ScratchpadOptions options = ScratchpadOptions.ParseArgs(args);
            string statePath = string.IsNullOrWhiteSpace(options.StatePath)
                ? Path.Combine(exeDir, "scratchpad-state.json")
                : options.StatePath;

            using (Mutex mutex = new Mutex(false, InvocationMutexName))
            {
                bool acquired = false;
                try
                {
                    try
                    {
                        acquired = mutex.WaitOne(500);
                    }
                    catch (AbandonedMutexException)
                    {
                        acquired = true;
                    }

                    if (!acquired)
                        return 0;

                    ScratchpadState state = LoadState(statePath);
                    ScratchpadIpcRunner runner = new ScratchpadIpcRunner(options.IpcUri, LogError);
                    ScratchpadState updated = runner.Execute(options, state);
                    SaveStateAtomic(statePath, updated);
                    return 0;
                }
                catch (Exception ex)
                {
                    LogError("Error (" + options.Action + "): " + ex.Message);
                    return 1;
                }
                finally
                {
                    if (acquired)
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        private static ScratchpadState LoadState(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return new ScratchpadState();
                return ScratchpadStateCodec.Deserialize(File.ReadAllText(path));
            }
            catch
            {
                return new ScratchpadState();
            }
        }

        private static void SaveStateAtomic(string path, ScratchpadState state)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string tmp = path + ".tmp";
                File.WriteAllText(tmp, ScratchpadStateCodec.Serialize(state));
                if (File.Exists(path))
                    File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                LogError("Failed saving state: " + ex.Message);
            }
        }

        private static void LogError(string message)
        {
            if (string.IsNullOrEmpty(_logPath))
                return;

            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine;
                File.AppendAllText(_logPath, line);
            }
            catch
            {
            }
        }
    }
}
