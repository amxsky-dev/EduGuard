using System;
using System.Windows.Forms;

namespace EduGuard.Tray
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => { /* 避免崩溃 */ };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { /* 避免崩溃 */ };

                ApplicationConfiguration.Initialize();
                Application.Run(new TrayApplicationContext());
            }
            catch { }
        }
    }
}