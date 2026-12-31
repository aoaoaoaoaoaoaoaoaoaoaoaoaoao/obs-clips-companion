using System;
using System.IO;
using System.Text;

namespace ObsClipsCompanion
{
    public static class AppLog
    {
        private const long MaxBytes = 256 * 1024;
        private static readonly object LockObj = new object();

        public static string LogPath
        {
            get { return Path.Combine(CompanionSettings.DataDir, "companion.log"); }
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Warn(string message)
        {
            Write("WARN", message);
        }

        public static void Error(string context, Exception ex)
        {
            Write("ERROR", context + ": " + (ex != null ? ex.Message : "unknown error"));
        }

        public static void Error(string message)
        {
            Write("ERROR", message);
        }

        private static void Write(string level, string message)
        {
            lock (LockObj)
            {
                try
                {
                    Directory.CreateDirectory(CompanionSettings.DataDir);
                    string path = LogPath;
                    if (File.Exists(path))
                    {
                        var fi = new FileInfo(path);
                        if (fi.Length > MaxBytes)
                        {
                            string bak = path + ".old";
                            if (File.Exists(bak)) File.Delete(bak);
                            File.Move(path, bak);
                        }
                    }

                    string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] [{1}] {2}{3}",
                        DateTime.Now, level, message, Environment.NewLine);
                    File.AppendAllText(path, line, new UTF8Encoding(false));
                }
                catch
                {
                    // Logging itself must never crash the app
                }
            }
        }
    }
}
