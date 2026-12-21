using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GlazePowerMenu
{
    internal static class Program
    {
        private const string InstanceMutexName = "Local\\GlazeWMPowerMenu_Instance";
        private const string CloseSignalName = "Local\\GlazeWMPowerMenu_CloseSignal";
        private static string _logPath;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static int Main(string[] args)
        {
            EnablePerMonitorDpiV2();

            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                ?? AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(exeDir, "power-menu.log");

            PowerMenuOptions options = PowerMenuOptions.ParseArgs(args);

            bool createdNew;
            using (Mutex mutex = new Mutex(true, InstanceMutexName, out createdNew))
            using (EventWaitHandle closeSignal = new EventWaitHandle(false, EventResetMode.AutoReset, CloseSignalName))
            {
                if (!createdNew)
                {
                    // Toggle behavior: pressing Alt+X while menu is open closes the existing instance
                    try { closeSignal.Set(); } catch { }
                    return 0;
                }

                // Clear any stale signal before showing
                closeSignal.Reset();

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                PowerMenuTheme theme = PowerMenuTheme.LoadFromFile(Path.Combine(exeDir, "theme.json"));
                PowerMenuController controller = new PowerMenuController(theme);
                PowerActionItem chosen = null;

                using (PowerMenuForm form = new PowerMenuForm(controller, theme, closeSignal, options.AutoCloseMs))
                {
                    Application.Run(form);
                    chosen = form.SelectedAction;
                }

                if (chosen != null)
                {
                    ExecuteAction(chosen, options.DryRun);
                }

                return 0;
            }
        }

        private static void ExecuteAction(PowerActionItem action, bool dryRun)
        {
            if (dryRun)
            {
                Log("DRY-RUN: " + action.Id + " -> " + action.FileName + " " + action.Arguments);
                return;
            }

            try
            {
                if (action.Id == PowerActionId.Sleep)
                {
                    // Native WinForms suspend respects S3/Modern Standby instead of forcing hibernation
                    Application.SetSuspendState(PowerState.Suspend, false, false);
                    return;
                }

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = action.FileName,
                    Arguments = action.Arguments ?? string.Empty,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Log("Failed executing " + action.Id + ": " + ex.Message);
            }
        }

        private static void EnablePerMonitorDpiV2()
        {
            try
            {
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    SetProcessDPIAware();
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        private static void Log(string message)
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
