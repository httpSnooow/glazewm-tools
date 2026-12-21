using System;
using System.IO;
using System.Reflection;
using System.Threading;

namespace GlazeAutoTiling
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = "Local\\GlazeWMAutoTiling_SingleInstance";
        private static readonly object _logLock = new object();
        private static string _logPath;

        public static int Main(string[] args)
        {
            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                ?? AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(exeDir, "auto-tiling.log");

            string ipcUri = "ws://127.0.0.1:6123";
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--uri", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    ipcUri = args[++i];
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
                    using (ManualResetEventSlim shutdownEvent = new ManualResetEventSlim(false))
                    using (GlazeAutoTilingIpcClient client = new GlazeAutoTilingIpcClient(ipcUri, new AutoTilerEngine(), LogError))
                    {
                        AppDomain.CurrentDomain.ProcessExit += delegate { shutdownEvent.Set(); };
                        client.Start();
                        shutdownEvent.Wait();
                        client.Stop();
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

        private static void LogError(string message)
        {
            if (string.IsNullOrEmpty(_logPath))
                return;

            try
            {
                lock (_logLock)
                {
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine;
                    File.AppendAllText(_logPath, line);
                }
            }
            catch
            {
            }
        }
    }
}
