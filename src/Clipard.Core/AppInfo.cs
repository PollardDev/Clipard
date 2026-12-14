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
        public const string Version = "0.1.0";

        /// <summary>GitHub owner/repo that holds version.txt and the releases (see VERSIONING.md).</summary>
        public const string GitHubOwnerRepo = "PollardDev/Clipard";

        public const string RepositoryUrl = "https://github.com/" + GitHubOwnerRepo;

        /// <summary>Raw version.txt on the main branch: a single line with the latest version number.</summary>
        public const string LatestVersionUrl = "https://raw.githubusercontent.com/" + GitHubOwnerRepo + "/main/version.txt";

        /// <summary>GitHub's latest-release download link for the update package (Clipard.zip asset).</summary>
        public const string LatestReleaseDownloadUrl = RepositoryUrl + "/releases/latest/download/Clipard.zip";

        public const string LatestReleasePageUrl = RepositoryUrl + "/releases/latest";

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
