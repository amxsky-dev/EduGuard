using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace EduGuard.Tray
{
    internal static class Program
    {
        private const string MutexName = @"Global\EduGuard_Tray_SingleInstance_Mutex";

        [STAThread]
        static void Main()
        {
            Mutex? mutex = null;
            bool hasHandle = false;
            try
            {
                try
                {
                    mutex = new Mutex(false, MutexName);
                    hasHandle = mutex.WaitOne(3000, false);
                }
                catch (AbandonedMutexException)
                {
                    hasHandle = true;
                }
                catch (Exception ex)
                {
                    LogException("Mutex.Init", ex);
                    hasHandle = true;
                }

                if (!hasHandle)
                {
                    // 超过 3 秒仍有实例占用互斥量，安全退出防止冲突
                    return;
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) =>
                {
                    LogException("Application.ThreadException", e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                {
                    if (e.ExceptionObject is Exception ex)
                    {
                        LogException("AppDomain.UnhandledException", ex);
                    }
                };

                ApplicationConfiguration.Initialize();
                Application.Run(new TrayApplicationContext());
            }
            catch (Exception ex)
            {
                LogException("Program.Main", ex);
            }
            finally
            {
                if (hasHandle && mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                    try { mutex.Dispose(); } catch { }
                }
            }
        }

        private static void LogException(string source, Exception ex)
        {
            try
            {
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EduGuard");
                Directory.CreateDirectory(logDir);
                var logFile = Path.Combine(logDir, "agent.log");
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [CRASH/{source}] {ex}\n";
                File.AppendAllText(logFile, line);
            }
            catch { }
        }
    }
}