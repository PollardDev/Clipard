using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using Clipard.Core;
using Clipard.Core.Diagnostics;

namespace Clipard.App
{
    public sealed class UpdateService
    {
        public string LatestVersion { get; private set; }

        public bool UpdateAvailable =>
            LatestVersion != null && CompareVersions(LatestVersion, AppInfo.Version) > 0;

        public async Task<string> CheckAsync()
        {
            try
            {
                EnableTls12();
                using (var client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.UserAgent] = "Clipard/" + AppInfo.Version;
                    string text = await client.DownloadStringTaskAsync(AppInfo.LatestVersionUrl);
                    string latest = (text ?? string.Empty).Trim().TrimStart('v', 'V');
                    if (string.IsNullOrWhiteSpace(latest)) return null;
                    LatestVersion = latest;
                    Log.Info("Update check: current " + AppInfo.Version + ", latest " + latest +
                             (UpdateAvailable ? " (update available)" : " (up to date)"));
                    return latest;
                }
            }
            catch (Exception error)
            {
                Log.Debug("Update check could not be completed: " + error.Message);
                return null;
            }
        }

        public async Task InstallUpdateAsync(Action<int> progress, Action onReadyToRestart)
        {
            EnableTls12();
            string root = Path.Combine(Path.GetTempPath(), "ClipardUpdate");
            string stage = Path.Combine(root, "stage");
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(stage);

            string zipPath = Path.Combine(root, "Clipard.zip");
            progress?.Invoke(0);
            await DownloadFileAsync(AppInfo.LatestReleaseDownloadUrl, zipPath,
                percent => progress?.Invoke((int)(percent * 0.9)));

            progress?.Invoke(92);
            ZipFile.ExtractToDirectory(zipPath, stage);
            string packageDir = FindPackageDir(stage);
            if (packageDir == null)
            {
                throw new InvalidOperationException(
                    "The downloaded package did not contain Clipard.exe, so nothing was changed.");
            }

            string targetDir = Path.GetDirectoryName(Application.ExecutablePath);
            string arguments = "--clipard-update \"" + packageDir + "\" \"" + targetDir + "\" " +
                               Process.GetCurrentProcess().Id;
            Process.Start(new ProcessStartInfo
            {
                FileName = Application.ExecutablePath,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = targetDir
            });
            Log.Info("Update helper started; closing so files can be replaced.");
            progress?.Invoke(100);
            onReadyToRestart?.Invoke();
        }

        private static string FindPackageDir(string stage)
        {
            if (File.Exists(Path.Combine(stage, "Clipard.exe"))) return stage;
            foreach (string sub in Directory.GetDirectories(stage))
            {
                if (File.Exists(Path.Combine(sub, "Clipard.exe"))) return sub;
            }
            return null;
        }

        private static Task DownloadFileAsync(string url, string path, Action<int> progress)
        {
            var completion = new TaskCompletionSource<bool>();
            var client = new WebClient();
            client.Headers[HttpRequestHeader.UserAgent] = "Clipard/" + AppInfo.Version;
            client.DownloadProgressChanged += (sender, args) =>
            {
                if (args.TotalBytesToReceive > 0)
                {
                    progress?.Invoke((int)(args.BytesReceived * 100L / args.TotalBytesToReceive));
                }
            };
            client.DownloadFileCompleted += (sender, args) =>
            {
                client.Dispose();
                if (args.Error != null) completion.TrySetException(args.Error);
                else completion.TrySetResult(true);
            };
            client.DownloadFileAsync(new Uri(url), path);
            return completion.Task;
        }

        public static int CompareVersions(string a, string b)
        {
            int[] pa = ParseVersion(a);
            int[] pb = ParseVersion(b);
            int count = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < count; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        private static int[] ParseVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return new int[0];
            string[] parts = version.Trim().TrimStart('v', 'V').Split('.');
            var numbers = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                string digits = string.Empty;
                foreach (char c in parts[i])
                {
                    if (char.IsDigit(c)) digits += c;
                    else break;
                }
                int value;
                numbers[i] = int.TryParse(digits, out value) ? value : 0;
            }
            return numbers;
        }

        private static void EnableTls12()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }
    }
}
