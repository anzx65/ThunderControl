using System;
using System.Diagnostics;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace ThunderControl
{
    public static class Program
    {
        private const string MutexName = @"Local\ThunderControl_SingleInstance_Mutex";
        private const string ShowEventName = @"Local\ThunderControl_ShowWindow_Event";

        private static Mutex _singleInstance;
        private static EventWaitHandle _showEvent;

        public static bool AlreadyTriedElevate { get; private set; }

        /// <summary>
        /// Signals an already-running (possibly elevated) ThunderControl instance to show its window.
        /// </summary>
        private static bool TrySignalExistingInstance()
        {
            try
            {
                using (var ev = EventWaitHandle.OpenExisting(ShowEventName, EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize))
                {
                    ev.Set();
                    return true;
                }
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return false;
            }
            catch
            {
                // Event exists or inaccessible (still try fallback)
                return false;
            }
        }

        private static EventWaitHandle CreateUserAccessibleEvent(string name)
        {
            try
            {
                var sec = new EventWaitHandleSecurity();
                var userSid = WindowsIdentity.GetCurrent().User;
                sec.AddAccessRule(new EventWaitHandleAccessRule(
                    userSid,
                    EventWaitHandleRights.FullControl,
                    AccessControlType.Allow));
                bool created;
                return new EventWaitHandle(false, EventResetMode.AutoReset, name, out created, sec);
            }
            catch
            {
                return new EventWaitHandle(false, EventResetMode.AutoReset, name);
            }
        }

        public static bool TryRelaunchElevated(bool startInTray)
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                string args = "--elevated-retry" + (startInTray ? " --tray" : "");
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            bool startInTray = args != null && args.Any(a =>
                string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

            AlreadyTriedElevate = args != null && args.Any(a =>
                string.Equals(a, "--elevated-retry", StringComparison.OrdinalIgnoreCase));

            // 1. First, if an elevated background tray instance is already running, wake it up immediately (NO UAC prompt!)
            if (TrySignalExistingInstance())
            {
                return;
            }

            // 2. Single-instance mutex check (allow current user to open/inspect safely)
            bool createdNew;
            try
            {
                var mSec = new MutexSecurity();
                var userSid = WindowsIdentity.GetCurrent().User;
                mSec.AddAccessRule(new MutexAccessRule(userSid, MutexRights.FullControl, AccessControlType.Allow));
                _singleInstance = new Mutex(true, MutexName, out createdNew, mSec);
            }
            catch
            {
                _singleInstance = new Mutex(true, MutexName, out createdNew);
            }

            if (!createdNew)
            {
                // Race condition: existing instance is starting up or busy; try signaling once more
                TrySignalExistingInstance();
                return;
            }

            _showEvent = CreateUserAccessibleEvent(ShowEventName);

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true;
                MessageBox.Show("发生未处理异常:\n" + e.Exception.Message, "ThunderControl", MessageBoxButton.OK, MessageBoxImage.Warning);
            };

            var win = new MainWindow(startInTray, _showEvent);
            app.Run(win);

            try { if (_showEvent != null) _showEvent.Dispose(); } catch { }
            try { _singleInstance.ReleaseMutex(); } catch { }
            _singleInstance.Dispose();
        }
    }
}
