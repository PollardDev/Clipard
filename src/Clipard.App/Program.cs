using System;
using System.Threading;
using System.Windows.Forms;
using Clipard.Core.Diagnostics;
using Clipard.Core.Services;

namespace Clipard.App
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Application.ThreadException += (sender, args) => ReportFatal(args.Exception);
            AppDomain.CurrentDomain.UnhandledException += (sender, args) => ReportFatal(args.ExceptionObject as Exception);

            using (var instance = new Mutex(true, InstanceMutexName(), out bool isFirst))
            {
                if (!isFirst)
                {
                    MessageBox.Show(
                        "Clipard is already running. Look for it in the taskbar.",
                        "Clipard",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                try
                {
                    var settings = new SettingsService();
                    settings.Load();
                    Application.Run(new MainForm(settings));
                }
                catch (Exception error)
                {
                    ReportFatal(error);
                }
            }
        }

        private static string InstanceMutexName()
        {
            // One instance per installation. Different builds (for example a
            // development copy and an installed copy) may run side by side.
            uint hash = 2166136261;
            foreach (char c in Application.ExecutablePath.ToLowerInvariant())
            {
                hash ^= c;
                hash *= 16777619;
            }
            return @"Local\Clipard.SingleInstance." + hash.ToString("X8");
        }

        private static void ReportFatal(Exception error)
        {
            Log.Error("Unhandled application error.", error);
            var message = error == null
                ? "Something went wrong, but the details were not available."
                : error.Message;
            MessageBox.Show(
                "Clipard hit an unexpected problem:\n\n" + message +
                "\n\nDetails were written to:\n" + Log.FilePath,
                "Clipard",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
