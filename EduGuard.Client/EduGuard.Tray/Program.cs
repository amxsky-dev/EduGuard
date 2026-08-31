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

        // 与 TrayApplicationContext.Log 写同一份 agent.log：崩溃日志同样需要串行化，
        // 否则并发 AppendAllText 抛 IOException 被外层 catch 吞掉，关键的崩溃现场会丢失
        private static readonly object CrashLogLock = new object();

        private static void LogException(string source, Exception ex)
        {
            try
            {
                lock (CrashLogLock)
                {
                    var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EduGuard");
                    Directory.CreateDirectory(logDir);
                    var logFile = Path.Combine(logDir, "agent.log");
                    var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [CRASH/{source}] {ex}\n";
                    File.AppendAllText(logFile, line);
                }
            }
            catch { }
        }
    }
}