using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Clipard.Core.Diagnostics
{
    public enum LogLevel
    {
        Debug,
        Info,
        Warning,
        Error
    }

    /// <summary>
    /// Small, thread-safe, rolling file log. Clipard writes here instead of
    /// ever showing a raw stack trace to the user.
    /// </summary>
    public static class Log
    {
        private static readonly object Gate = new object();
        private static readonly Queue<string> Recent = new Queue<string>();
        private const int RecentLimit = 300;

        public static event EventHandler<LogEntryEventArgs> EntryWritten;

        public static string FilePath
        {
            get { return Path.Combine(AppInfo.LogFolder, "clipard-" + DateTime.Now.ToString("yyyyMMdd") + ".log"); }
        }

        public static void Debug(string message) => Write(LogLevel.Debug, message, null);
        public static void Info(string message) => Write(LogLevel.Info, message, null);
        public static void Warning(string message) => Write(LogLevel.Warning, message, null);
        public static void Warning(string message, Exception error) => Write(LogLevel.Warning, message, error);
        public static void Error(string message) => Write(LogLevel.Error, message, null);
        public static void Error(string message, Exception error) => Write(LogLevel.Error, message, error);

        public static IReadOnlyList<string> GetRecent()
        {
            lock (Gate)
            {
                return Recent.ToList();
            }
        }

        private static void Write(LogLevel level, string message, Exception error)
        {
            if (message == null) message = string.Empty;

            var builder = new StringBuilder();
            builder.Append(DateTime.Now.ToString("HH:mm:ss.fff"))
                   .Append(" [").Append(level.ToString().ToUpperInvariant()).Append("] ")
                   .Append(message);
            if (error != null)
            {
                builder.Append(" | ").Append(error.GetType().Name).Append(": ").Append(error.Message);
            }
            var line = builder.ToString();

            lock (Gate)
            {
                Recent.Enqueue(line);
                while (Recent.Count > RecentLimit) Recent.Dequeue();

                try
                {
                    Directory.CreateDirectory(AppInfo.LogFolder);
                    File.AppendAllText(FilePath, line + Environment.NewLine);
                }
                catch
                {
                    // Logging must never take the app down.
                }
            }

            try
            {
                EntryWritten?.Invoke(null, new LogEntryEventArgs(level, line));
            }
            catch
            {
                // A broken subscriber is not allowed to break logging.
            }
        }
    }

    public sealed class LogEntryEventArgs : EventArgs
    {
        public LogEntryEventArgs(LogLevel level, string line)
        {
            Level = level;
            Line = line;
        }

        public LogLevel Level { get; }
        public string Line { get; }
    }
}
