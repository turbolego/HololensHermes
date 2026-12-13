using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Windows.Storage;

namespace HololensHermes.Services
{
    /// <summary>
    /// Central diagnostic logger. Writes UTF-8 lines to
    /// LocalCacheFolder/Logs/HololensHermes-yyyy-MM-dd.log with daily rotation,
    /// ~5 MB per file and ~7 day retention, and mirrors each line to Debug output.
    /// Never throws: logging failures are written to Debug output and ignored, so
    /// a logging problem cannot crash the app.
    ///
    /// Redaction by policy: never log the API hash, login codes, two-step
    /// password, QR links/tokens, phone numbers, database keys, session
    /// credentials, or message/media contents. Log event types, result codes,
    /// timing and exception details instead.
    /// </summary>
    internal static class AppLogger
    {
        private static readonly object Sync = new object();
        private static string logDirectory;
        private static string currentLogPath;
        private static string sessionId;
        private static bool initialized;

        public static void Initialize()
        {
            lock (Sync)
            {
                if (initialized) return;
                try
                {
                    logDirectory = Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "Logs");
                    Directory.CreateDirectory(logDirectory);
                    sessionId = LogFormatter.NewSessionId();
                    currentLogPath = Path.Combine(logDirectory, LogFormatter.LogFileName(DateTime.UtcNow));
                    CleanupOldLogs();
                    initialized = true;

                    LogStartupLine("================================");
                    LogStartupLine("HoloLensHermes session started");
                    LogStartupLine("Session ID: " + sessionId);
                    LogStartupLine("Version: " + GetAppVersion() + "; Device: " + Environment.MachineName);
                    LogStartupLine("================================");
                    LogStartupLine("Logging initialized. Logs: " + logDirectory);
                }
                catch (Exception ex)
                {
                    initialized = false;
                    Debug.WriteLine("Logger initialization failed: " + ex);
                }
            }
        }

        public static void Info(string category, string message)
        {
            Write("INFO", category, message, null);
        }

        public static void Warning(string category, string message)
        {
            Write("WARN", category, message, null);
        }

        public static void Error(string category, string message, Exception ex = null)
        {
            Write("ERROR", category, message, ex);
        }

        public static void Critical(string category, string message, Exception ex = null)
        {
            Write("CRITICAL", category, message, ex);
        }

        private static void Write(string level, string category, string message, Exception exception)
        {
            lock (Sync)
            {
                try
                {
                    if (!initialized) Initialize();
                    if (!initialized)
                    {
                        Debug.WriteLine(level + " [Session:" + sessionId + "] [" + category + "] " + message);
                        return;
                    }

                    var existing = new FileInfo(currentLogPath);
                    if (existing.Exists && LogFormatter.NeedsRotation(existing.Length))
                    {
                        var archive = Path.Combine(logDirectory, LogFormatter.ArchiveFileName(DateTime.UtcNow));
                        File.Move(currentLogPath, archive);
                        currentLogPath = Path.Combine(logDirectory, LogFormatter.LogFileName(DateTime.UtcNow));
                    }

                    var line = LogFormatter.FormatLine(DateTime.UtcNow, sessionId, level, category, message, exception);
                    Debug.WriteLine(line);
                    AppendLine(line);
                }
                catch (Exception loggingException)
                {
                    // Never let a logging failure crash the application.
                    Debug.WriteLine("LOGGING FAILURE: " + loggingException);
                }
            }
        }

        private static void LogStartupLine(string message)
        {
            try
            {
                var line = LogFormatter.FormatLine(DateTime.UtcNow, sessionId, "INFO", "Startup", message, null);
                Debug.WriteLine(line);
                AppendLine(line);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LOGGING FAILURE: " + ex);
            }
        }

        private static void AppendLine(string line)
        {
            using (var stream = new FileStream(currentLogPath, FileMode.Append, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, Encoding.UTF8))
            {
                writer.WriteLine(line);
                writer.Flush();
            }
        }

        private static void CleanupOldLogs()
        {
            try
            {
                var entries = new List<KeyValuePair<string, DateTime>>();
                foreach (var path in Directory.GetFiles(logDirectory, "HololensHermes-*"))
                {
                    entries.Add(new KeyValuePair<string, DateTime>(
                        Path.GetFileName(path), File.GetLastWriteTimeUtc(path)));
                }
                foreach (var name in LogFormatter.FilesToDelete(entries, DateTime.UtcNow))
                {
                    try { File.Delete(Path.Combine(logDirectory, name)); }
                    catch (Exception ex) { Debug.WriteLine("Log cleanup failed for " + name + ": " + ex); }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Log cleanup failed: " + ex);
            }
        }

        private static string GetAppVersion()
        {
            try
            {
                var v = Windows.ApplicationModel.Package.Current.Id.Version;
                return v.Major + "." + v.Minor + "." + v.Build + "." + v.Revision;
            }
            catch
            {
                return "unknown";
            }
        }
    }
}