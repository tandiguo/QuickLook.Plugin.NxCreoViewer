using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickLook.Plugin.NxCreoViewer
{
    internal sealed class CacheEntry
    {
        public string Key;
        public string SourcePath;
        public string Extension;
        public string Format;
        public string StepPath;
        public long SourceSize;
        public long StepSize;
        public long SourceTicks;
        public long CreatedUtcTicks;
        public long ElapsedMs;
        public string Status;
        public string Message;
    }

    /// <summary>
    /// 独立的 SQLite 缓存索引数据库（%LOCALAPPDATA%\QuickLook.Plugin.NxCreoViewer\cache.db）。
    /// 通过 Windows 自带的 winsqlite3.dll 访问，不依赖任何第三方 SQLite 组件，也不碰原版插件的任何数据。
    /// 若系统缺失 winsqlite3.dll，则自动降级为"仅文件缓存"，预览功能不受影响。
    /// </summary>
    internal sealed class CacheDb : IDisposable
    {
        private const int SqliteOk = 0;
        private const int SqliteRow = 100;
        private const int SqliteDone = 101;
        private const int OpenFlags = 0x00000002 | 0x00000004 | 0x00010000; // READWRITE | CREATE | FULLMUTEX
        private static readonly IntPtr SqliteTransient = new IntPtr(-1);

        private IntPtr _db = IntPtr.Zero;
        private readonly object _sync = new object();

        public bool Enabled { get; private set; }
        public string LastError { get; private set; }

        public CacheDb(string path)
        {
            try
            {
                IntPtr handle;
                int rc = Native.sqlite3_open_v2(Native.Utf8(path), out handle, OpenFlags, IntPtr.Zero);
                if (rc != SqliteOk || handle == IntPtr.Zero)
                {
                    LastError = "sqlite3_open_v2 failed rc=" + rc;
                    SafeClose(handle);
                    return;
                }

                _db = handle;
                Exec("PRAGMA journal_mode=WAL;");
                Exec("PRAGMA synchronous=NORMAL;");
                Exec("CREATE TABLE IF NOT EXISTS converted_files (" +
                     "cache_key TEXT PRIMARY KEY," +
                     "source_path TEXT," +
                     "extension TEXT," +
                     "format TEXT," +
                     "step_path TEXT," +
                     "source_size INTEGER," +
                     "step_size INTEGER," +
                     "source_ticks INTEGER," +
                     "created_utc INTEGER," +
                     "elapsed_ms INTEGER," +
                     "status TEXT," +
                     "message TEXT);");
                Enabled = true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Log.Error("缓存数据库初始化失败，降级为仅文件缓存", ex);
            }
        }

        public CacheEntry Get(string key)
        {
            if (!Enabled || string.IsNullOrEmpty(key))
                return null;

            lock (_sync)
            {
                IntPtr stmt = IntPtr.Zero;
                try
                {
                    int rc = Native.sqlite3_prepare_v2(_db,
                        Native.Utf8("SELECT cache_key,source_path,extension,format,step_path,source_size,step_size,source_ticks,created_utc,elapsed_ms,status,message FROM converted_files WHERE cache_key=?1;"),
                        -1, out stmt, IntPtr.Zero);
                    if (rc != SqliteOk)
                        return null;

                    Native.sqlite3_bind_text(stmt, 1, Native.Utf8(key), -1, SqliteTransient);
                    rc = Native.sqlite3_step(stmt);
                    if (rc != SqliteRow)
                        return null;

                    var entry = new CacheEntry();
                    entry.Key = Native.ColText(stmt, 0);
                    entry.SourcePath = Native.ColText(stmt, 1);
                    entry.Extension = Native.ColText(stmt, 2);
                    entry.Format = Native.ColText(stmt, 3);
                    entry.StepPath = Native.ColText(stmt, 4);
                    entry.SourceSize = Native.sqlite3_column_int64(stmt, 5);
                    entry.StepSize = Native.sqlite3_column_int64(stmt, 6);
                    entry.SourceTicks = Native.sqlite3_column_int64(stmt, 7);
                    entry.CreatedUtcTicks = Native.sqlite3_column_int64(stmt, 8);
                    entry.ElapsedMs = Native.sqlite3_column_int64(stmt, 9);
                    entry.Status = Native.ColText(stmt, 10);
                    entry.Message = Native.ColText(stmt, 11);
                    return entry;
                }
                catch (Exception ex)
                {
                    Log.Error("缓存查询失败", ex);
                    return null;
                }
                finally
                {
                    if (stmt != IntPtr.Zero) Native.sqlite3_finalize(stmt);
                }
            }
        }

        public void Put(CacheEntry e)
        {
            if (!Enabled || e == null)
                return;

            lock (_sync)
            {
                IntPtr stmt = IntPtr.Zero;
                try
                {
                    int rc = Native.sqlite3_prepare_v2(_db,
                        Native.Utf8("INSERT OR REPLACE INTO converted_files (cache_key,source_path,extension,format,step_path,source_size,step_size,source_ticks,created_utc,elapsed_ms,status,message) " +
                                   "VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9,?10,?11,?12);"),
                        -1, out stmt, IntPtr.Zero);
                    if (rc != SqliteOk)
                        return;

                    Native.sqlite3_bind_text(stmt, 1, Native.Utf8(e.Key), -1, SqliteTransient);
                    Native.sqlite3_bind_text(stmt, 2, Native.Utf8(e.SourcePath), -1, SqliteTransient);
                    Native.sqlite3_bind_text(stmt, 3, Native.Utf8(e.Extension), -1, SqliteTransient);
                    Native.sqlite3_bind_text(stmt, 4, Native.Utf8(e.Format), -1, SqliteTransient);
                    Native.sqlite3_bind_text(stmt, 5, Native.Utf8(e.StepPath), -1, SqliteTransient);
                    Native.sqlite3_bind_int64(stmt, 6, e.SourceSize);
                    Native.sqlite3_bind_int64(stmt, 7, e.StepSize);
                    Native.sqlite3_bind_int64(stmt, 8, e.SourceTicks);
                    Native.sqlite3_bind_int64(stmt, 9, e.CreatedUtcTicks == 0 ? DateTime.UtcNow.Ticks : e.CreatedUtcTicks);
                    Native.sqlite3_bind_int64(stmt, 10, e.ElapsedMs);
                    Native.sqlite3_bind_text(stmt, 11, Native.Utf8(e.Status), -1, SqliteTransient);
                    Native.sqlite3_bind_text(stmt, 12, Native.Utf8(e.Message), -1, SqliteTransient);

                    rc = Native.sqlite3_step(stmt);
                    if (rc != SqliteDone && rc != SqliteRow)
                        Log.Info("缓存写入未完成 rc=" + rc + " err=" + ErrMsg());
                }
                catch (Exception ex)
                {
                    Log.Error("缓存写入失败", ex);
                }
                finally
                {
                    if (stmt != IntPtr.Zero) Native.sqlite3_finalize(stmt);
                }
            }
        }

        public int Count()
        {
            if (!Enabled)
                return 0;

            lock (_sync)
            {
                IntPtr stmt = IntPtr.Zero;
                try
                {
                    if (Native.sqlite3_prepare_v2(_db, Native.Utf8("SELECT COUNT(*) FROM converted_files;"), -1, out stmt, IntPtr.Zero) != SqliteOk)
                        return 0;
                    return Native.sqlite3_step(stmt) == SqliteRow ? (int)Native.sqlite3_column_int64(stmt, 0) : 0;
                }
                catch
                {
                    return 0;
                }
                finally
                {
                    if (stmt != IntPtr.Zero) Native.sqlite3_finalize(stmt);
                }
            }
        }

        /// <summary>返回数据库中按创建时间从旧到新的缓存键，供缓存清理使用。</summary>
        public List<string> OldestKeys(int limit)
        {
            var keys = new List<string>();
            if (!Enabled || limit <= 0)
                return keys;

            lock (_sync)
            {
                IntPtr stmt = IntPtr.Zero;
                try
                {
                    if (Native.sqlite3_prepare_v2(_db,
                        Native.Utf8("SELECT cache_key FROM converted_files ORDER BY created_utc ASC LIMIT ?1;"),
                        -1, out stmt, IntPtr.Zero) != SqliteOk)
                        return keys;

                    Native.sqlite3_bind_int64(stmt, 1, limit);
                    while (Native.sqlite3_step(stmt) == SqliteRow)
                        keys.Add(Native.ColText(stmt, 0));
                }
                catch (Exception ex)
                {
                    Log.Error("缓存清理查询失败", ex);
                }
                finally
                {
                    if (stmt != IntPtr.Zero) Native.sqlite3_finalize(stmt);
                }
            }
            return keys;
        }

        public void Remove(string key)
        {
            if (!Enabled || string.IsNullOrEmpty(key))
                return;

            lock (_sync)
            {
                IntPtr stmt = IntPtr.Zero;
                try
                {
                    if (Native.sqlite3_prepare_v2(_db, Native.Utf8("DELETE FROM converted_files WHERE cache_key=?1;"), -1, out stmt, IntPtr.Zero) != SqliteOk)
                        return;
                    Native.sqlite3_bind_text(stmt, 1, Native.Utf8(key), -1, SqliteTransient);
                    Native.sqlite3_step(stmt);
                }
                catch (Exception ex)
                {
                    Log.Error("缓存删除失败", ex);
                }
                finally
                {
                    if (stmt != IntPtr.Zero) Native.sqlite3_finalize(stmt);
                }
            }
        }

        private void Exec(string sql)
        {
            IntPtr errmsg;
            int rc = Native.sqlite3_exec(_db, Native.Utf8(sql), IntPtr.Zero, IntPtr.Zero, out errmsg);
            if (rc != SqliteOk)
            {
                string msg = errmsg == IntPtr.Zero ? string.Empty : Marshal.PtrToStringAnsi(errmsg);
                if (errmsg != IntPtr.Zero) Native.sqlite3_free(errmsg);
                throw new InvalidOperationException("SQL 执行失败: " + sql + " :: " + msg);
            }
        }

        private string ErrMsg()
        {
            IntPtr p = Native.sqlite3_errmsg(_db);
            return p == IntPtr.Zero ? string.Empty : Marshal.PtrToStringAnsi(p);
        }

        private static void SafeClose(IntPtr handle)
        {
            if (handle != IntPtr.Zero)
            {
                try { Native.sqlite3_close(handle); } catch { }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_db != IntPtr.Zero)
                {
                    try { Native.sqlite3_close(_db); } catch { }
                    _db = IntPtr.Zero;
                }
                Enabled = false;
            }
        }

        private static class Native
        {
            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_close(IntPtr db);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr errmsg);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern void sqlite3_free(IntPtr p);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int numBytes, out IntPtr stmt, IntPtr tail);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_bind_text(IntPtr stmt, int index, byte[] value, int numBytes, IntPtr destructor);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_step(IntPtr stmt);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern IntPtr sqlite3_column_text(IntPtr stmt, int column);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_column_bytes(IntPtr stmt, int column);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            [return: MarshalAs(UnmanagedType.I8)]
            internal static extern long sqlite3_column_int64(IntPtr stmt, int column);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_finalize(IntPtr stmt);

            [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
            internal static extern IntPtr sqlite3_errmsg(IntPtr db);

            internal static byte[] Utf8(string s)
            {
                if (s == null) s = string.Empty;
                int count = Encoding.UTF8.GetByteCount(s);
                var buffer = new byte[count + 1];
                Encoding.UTF8.GetBytes(s, 0, s.Length, buffer, 0);
                buffer[count] = 0;
                return buffer;
            }

            internal static string ColText(IntPtr stmt, int column)
            {
                IntPtr p = sqlite3_column_text(stmt, column);
                if (p == IntPtr.Zero)
                    return null;
                int len = sqlite3_column_bytes(stmt, column);
                if (len <= 0)
                    return string.Empty;
                var buffer = new byte[len];
                Marshal.Copy(p, buffer, 0, len);
                return Encoding.UTF8.GetString(buffer);
            }
        }
    }
}

