using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Clipard.Core.Diagnostics;
using Clipard.Core.Services;

namespace Clipard.App
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // Self-update helper mode: UpdateService launches a second copy of
            // this exe with --clipard-update <packageDir> <targetDir> <appPid>.
            // It must run before the single-instance mutex below, and needs no UI.
            if (args != null && args.Length >= 4 && args[0] == "--clipard-update")
            {
                int appPid;
                if (int.TryParse(args[3], out appPid)) RunUpdateHelper(args[1], args[2], appPid);
                return;
            }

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

        /// <summary>
        /// Waits for the running app to exit, replaces its files with the
        /// staged package (old files are deleted, no backup copy is kept),
        /// removes the staging folder, then relaunches Clipard.
        /// </summary>
        private static void RunUpdateHelper(string packageDir, string targetDir, int appPid)
        {
            try
            {
                var deadline = DateTime.UtcNow.AddSeconds(60);
                while (DateTime.UtcNow < deadline)
                {
                    try
                    {
                        var app = Process.GetProcessById(appPid);
                        if (app.HasExited) break;
                    }
                    catch (ArgumentException) { break; } // process is gone
                    Thread.Sleep(200);
                }
                Thread.Sleep(500); // let Windows release the file locks

                string exe = Path.Combine(targetDir, "Clipard.exe");
                // Remove the current app files first (the running helper's own
                // exe can be deleted from disk; it keeps running from memory).
                foreach (string name in AppFileNames(targetDir))
                {
                    try { File.Delete(Path.Combine(targetDir, name)); } catch { }
                }

                int copied = 0;
                foreach (string file in Directory.GetFiles(packageDir, "*", SearchOption.AllDirectories))
                {
                    string relative = file.Substring(packageDir.Length).TrimStart(Path.DirectorySeparatorChar);
                    string destination = Path.Combine(targetDir, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(file, destination, true);
                    copied++;
                }
                Log.Info("Update applied: " + copied + " files replaced in " + targetDir);

                // Clean up the staging copy and the temp root; no old version is kept.
                try
                {
                    string root = Directory.GetParent(packageDir)?.FullName;
                    string updateRoot = Path.Combine(Path.GetTempPath(), "ClipardUpdate");
                    if (root != null && string.Equals(root, updateRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        Directory.Delete(updateRoot, true);
                    }
                    else
                    {
                        Directory.Delete(packageDir, true);
                    }
                }
                catch { }

                Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    WorkingDirectory = targetDir,
                    UseShellExecute = true
                });
            }
            catch (Exception error)
            {
                Log.Warning("Update helper could not finish.", error);
            }
        }

        private static System.Collections.Generic.List<string> AppFileNames(string targetDir)
        {
            var names = new System.Collections.Generic.List<string>
            {
                "Clipard.exe", "Clipard.exe.config",
                "Clipard.Core.dll", "Clipard.Capture.dll", "Clipard.Encoding.dll",
                "Newtonsoft.Json.dll"
            };
            try
            {
                foreach (string file in Directory.GetFiles(targetDir, "SharpDX*.dll"))
                {
                    names.Add(Path.GetFileName(file));
                }
            }
            catch { }
            return names;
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
