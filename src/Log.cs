using System;
using System.IO;
using System.Text;

namespace QuickLook.Plugin.NxCreoViewer
{
    /// <summary>
    /// 日志：常驻一个 StreamWriter（AutoFlush），不再每次写都开/关文件。
    /// 打开一次文件的开销在 1–3 ms，一次预览要写十几行，累计就是几十毫秒。
    /// </summary>
    internal static class Log
    {
        private static readonly object Sync = new object();
        private const long MaxBytes = 2L * 1024 * 1024;

        private static StreamWriter _writer;
        private static string _writerPath;

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Error(string message, Exception ex)
        {
            Write("ERROR", ex == null
                ? message
                : message + " :: " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace);
        }

        private static void Write(string level, string message)
        {
            try
            {
                lock (Sync)
                {
                    StreamWriter writer = EnsureWriter();
                    if (writer == null) return;

                    writer.Write("[");
                    writer.Write(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                    writer.Write("] [");
                    writer.Write(level);
                    writer.Write("] ");
                    writer.Write(message);
                    writer.Write("\r\n");
                }
            }
            catch
            {
                // 日志失败绝不影响预览
            }
        }

        private static StreamWriter EnsureWriter()
        {
            string path = AppPaths.LogFilePath;

            if (_writer != null && string.Equals(_writerPath, path, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (_writer.BaseStream.Length <= MaxBytes) return _writer;
                }
                catch
                {
                    CloseWriter();
                }

                CloseWriter();
                try { File.Delete(path); } catch { }
            }

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096);
                if (stream.Length > MaxBytes)
                {
                    stream.Dispose();
                    try { File.Delete(path); } catch { }
                    stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096);
                }

                _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                _writerPath = path;
                return _writer;
            }
            catch
            {
                _writer = null;
                _writerPath = null;
                return null;
            }
        }

        private static void CloseWriter()
        {
            try { if (_writer != null) _writer.Dispose(); } catch { }
            _writer = null;
            _writerPath = null;
        }
    }
}
