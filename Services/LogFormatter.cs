using System;
using System.Collections.Generic;
using System.Globalization;

namespace HololensHermes.Services
{
    /// <summary>
    /// Pure log formatting, file naming, rotation and retention logic. Kept free
    /// of UWP APIs so it can be unit-tested on any platform; AppLogger applies it
    /// to the real file store under LocalCacheFolder/Logs.
    /// </summary>
    internal static class LogFormatter
    {
        public const long MaxLogBytes = 5 * 1024 * 1024; // rotate a day file past ~5 MB
        public const int RetentionDays = 7;

        public static string NewSessionId()
        {
            return Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        public static string FormatLine(
            DateTime utcNow, string sessionId, string level, string category, string message, Exception exception)
        {
            var line = utcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fffZ", CultureInfo.InvariantCulture)
                + " [" + level + "] [Session:" + sessionId + "] [" + category + "] " + message;
            if (exception != null)
                line += Environment.NewLine + exception;
            return line;
        }

        public static string LogFileName(DateTime utcNow)
        {
            return "HololensHermes-" + utcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log";
        }

        public static string ArchiveFileName(DateTime utcNow)
        {
            return "HololensHermes-" + utcNow.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture) + ".previous.log";
        }

        public static bool NeedsRotation(long currentLength)
        {
            return currentLength > MaxLogBytes;
        }

        /// <summary>
        /// Names of log files whose last write is older than the retention window.
        /// </summary>
        public static List<string> FilesToDelete(
            IEnumerable<KeyValuePair<string, DateTime>> entries, DateTime utcNow)
        {
            var result = new List<string>();
            var cutoff = utcNow.AddDays(-RetentionDays);
            foreach (var entry in entries)
            {
                if (entry.Value < cutoff)
                    result.Add(entry.Key);
            }
            return result;
        }
    }
}