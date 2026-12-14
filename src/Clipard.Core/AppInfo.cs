using System;
using System.IO;

namespace Clipard.Core
{
    /// <summary>
    /// Static application identity and the well-known folders Clipard uses.
    /// </summary>
    public static class AppInfo
    {
        public const string Name = "Clipard";
        public const string Tagline = "Instant game clips, without the overhead.";
        public const string Version = "1.0.0";

        public static string DataFolder
        {
            get
            {
                var path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Name);
                Directory.CreateDirectory(path);
                return path;
            }
        }

        public static string LogFolder
        {
            get
            {
                var path = Path.Combine(DataFolder, "Logs");
                Directory.CreateDirectory(path);
                return path;
            }
        }

        public static string SettingsFile => Path.Combine(DataFolder, "settings.json");

        public static string DefaultOutputFolder
        {
            get
            {
                var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if (string.IsNullOrWhiteSpace(videos))
                {
                    videos = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                }
                var path = Path.Combine(videos, Name);
                Directory.CreateDirectory(path);
                return path;
            }
        }
    }
}
