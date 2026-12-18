using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace QuickLook.Plugin.NxCreoViewer
{
    internal sealed class ConversionOutcome
    {
        public bool Ok;
        public bool FromCache;
        public string StepPath;
        public string Message = string.Empty;
        public string Detail = string.Empty;
        public string Hint = string.Empty;
        public double Seconds;

        public static ConversionOutcome Fail(string message, string detail, string hint)
        {
            return new ConversionOutcome
            {
                Ok = false,
                Message = message,
                Detail = detail ?? string.Empty,
                Hint = hint ?? string.Empty
            };
        }
    }

    /// <summary>
    /// 用插件自带的 cadmpeg.exe 把 NX / Creo 原生文件解码成中性 STEP，
    /// 再交给内置的 occt-import-js（WebAssembly）在预览页里三角化显示。
    ///
    /// 速度策略（v2.2.0 起）：
    /// 1. 成功结果按「路径 + 大小 + 修改时间 + 引擎指纹」缓存，同一个零件第二次基本秒开；
    /// 2. 同内容不同路径（复制 / 改名 / 另存）走内容指纹二级索引，不再重复解码；
    /// 3. 解码不出实体的文件落一个 .nogeo 标记，再次打开立刻给出同样提示，不再白跑两遍解码；
    /// 4. 全量解码重试每个文件只做一次（.deep 标记），能省掉一半无效等待；
    /// 5. STEP 先写到临时名再原子改名，超时/取消不会留下半截文件被下次当真。
    /// </summary>
    internal static class ConversionService
    {
        private const int DefaultTimeoutMs = 240000;
        private const int MaxCacheFolders = 300;
        private const long MinUsefulStepBytes = 2000;

        private const string EmptyMarkerName = ".nogeo";
        private const string DeepMarkerName = ".deep";
        private const string DupFolderName = "_dup";
        private const int PartialHashBytes = 256 * 1024;

        public static ConversionOutcome Convert(string sourcePath, CadFamily family, CacheDb db,
            CancellationToken token, Action<string> progress)
        {
            var outcome = new ConversionOutcome();
            var watch = Stopwatch.StartNew();
            bool assembly = CadDialect.IsAssembly(sourcePath);

            try
            {
                if (!File.Exists(sourcePath))
                    return ConversionOutcome.Fail("文件不存在", sourcePath, string.Empty);

                string cadmpeg = AppPaths.CadmpegExe;
                if (!File.Exists(cadmpeg))
                {
                    return ConversionOutcome.Fail("缺少转换引擎 cadmpeg.exe",
                        "请确认插件目录下存在 tools\\cadmpeg.exe，路径：" + cadmpeg,
                        "重新解压插件包，或把 cadmpeg.exe 放回 tools 目录。");
                }

                var info = new FileInfo(sourcePath);
                string key = ComputeCacheKey(sourcePath, info.Length, info.LastWriteTimeUtc.Ticks);
                string folder = Path.Combine(AppPaths.CacheDir, key);
                string safeBase = MakeSafeFileName(Path.GetFileNameWithoutExtension(sourcePath));
                string stepPath = Path.Combine(folder, safeBase + ".step");
                string buildingPath = Path.Combine(folder, safeBase + ".building.step");
                string emptyMarker = Path.Combine(folder, EmptyMarkerName);
                string deepMarker = Path.Combine(folder, DeepMarkerName);

                // 1. 本文件已经转换好了
                if (File.Exists(stepPath) && new FileInfo(stepPath).Length >= MinUsefulStepBytes)
                {
                    outcome.Ok = true;
                    outcome.FromCache = true;
                    outcome.StepPath = stepPath;
                    outcome.Message = "已复用本地缓存";
                    outcome.Seconds = 0;
                    Log.Info("缓存命中: " + sourcePath + " -> " + stepPath);
                    TouchFolder(folder);
                    return outcome;
                }

                // 2. 这个文件上次就解不出实体，直接给同样的结论（不再白跑一遍解码）
                if (File.Exists(emptyMarker))
                {
                    string[] memo = ReadMarker(emptyMarker);
                    outcome.Ok = false;
                    outcome.FromCache = true;
                    outcome.StepPath = null;
                    outcome.Message = memo.Length > 0 ? memo[0] : "这个文件里没有可显示的实体";
                    outcome.Detail = memo.Length > 1 ? memo[1] : string.Empty;
                    outcome.Hint = memo.Length > 2 ? memo[2] : CadDialect.EmptyGeometryHint(family, assembly);
                    Log.Info("负结果命中（不再重复解码）: " + sourcePath + " | " + outcome.Message);
                    TouchFolder(folder);
                    return outcome;
                }

                Directory.CreateDirectory(folder);

                // 3. 同一份内容换个路径（复制/改名/另存）时，直接借用已有的 STEP
                string dupPath = Path.Combine(Path.Combine(AppPaths.CacheDir, DupFolderName), ContentHash(sourcePath, info.Length) + ".key");
                string dupHit = TryReadDup(dupPath);
                if (dupHit != null)
                {
                    outcome.Ok = true;
                    outcome.FromCache = true;
                    outcome.StepPath = dupHit;
                    outcome.Message = "已复用同内容缓存";
                    outcome.Seconds = 0;
                    Log.Info("同内容命中: " + sourcePath + " -> " + dupHit);
                    TouchFolder(Path.GetDirectoryName(dupHit));
                    return outcome;
                }

                if (progress != null)
                    progress("正在用 cadmpeg 解码 " + FormatCatalog.Describe(sourcePath) + " …");

                ProcessResult result = RunProcess(cadmpeg,
                    BuildConvertArguments(sourcePath, buildingPath, false), DefaultTimeoutMs, token);

                if (token.IsCancellationRequested)
                {
                    TryDeleteFile(buildingPath);
                    return ConversionOutcome.Fail("已取消", string.Empty, string.Empty);
                }

                if (result.TimedOut)
                {
                    TryDeleteFile(buildingPath);
                    return ConversionOutcome.Fail("转换超时",
                        "cadmpeg 超过 " + (DefaultTimeoutMs / 1000) + " 秒未返回。超大装配可以稍等后重试。",
                        string.Empty);
                }

                long stepBytes = File.Exists(buildingPath) ? new FileInfo(buildingPath).Length : 0;

                // 4. 只有「解码本身失败」或「一个面都没写出来」才值得放开全量解码重试；
                //    写出来了但很小（比如只有辅助几何）重试也拿不到实体，白等一次。
                //    每个文件最多重试一次，标记留在缓存目录里。
                bool worthRetry = (result.ExitCode != 0 || stepBytes == 0)
                                  && info.Length < 120L * 1024 * 1024;
                if (worthRetry && File.Exists(deepMarker))
                    worthRetry = false;

                if (worthRetry && !token.IsCancellationRequested)
                {
                    Log.Info("首次转换未拿到实体（exit=" + result.ExitCode + "，" + stepBytes
                             + " 字节），改用全量解码重试：" + sourcePath);
                    if (progress != null) progress("首次未取到实体，正在改用全量解码重试…");
                    TryDeleteFile(buildingPath);
                    WriteMarker(deepMarker, "tried");

                    ProcessResult deep = RunProcess(cadmpeg,
                        BuildConvertArguments(sourcePath, buildingPath, true), DefaultTimeoutMs, token);

                    if (!deep.TimedOut && (deep.ExitCode == 0 || File.Exists(buildingPath)))
                    {
                        long deepBytes = File.Exists(buildingPath) ? new FileInfo(buildingPath).Length : 0;
                        if (deepBytes > stepBytes)
                        {
                            result = deep;
                            stepBytes = deepBytes;
                            outcome.Message = "全量解码";
                        }
                    }
                }

                if (result.ExitCode != 0 || stepBytes == 0)
                {
                    string detail = ComposeDetail(result);
                    Log.Info("转换失败 exit=" + result.ExitCode + " file=" + sourcePath + " | "
                             + detail.Replace("\r", " ").Replace("\n", " "));
                    TryDeleteFile(buildingPath);
                    string hint = CadDialect.FailureHint(family, assembly);
                    WriteMarker(emptyMarker, "cadmpeg 无法解码此文件|" + Flatten(detail) + "|" + Flatten(hint));
                    return ConversionOutcome.Fail("cadmpeg 无法解码此文件", detail, hint);
                }

                if (stepBytes < MinUsefulStepBytes)
                {
                    Log.Info("转换结果为空几何（" + stepBytes + " 字节）：" + sourcePath);
                    TryDeleteFile(buildingPath);
                    string detail = "cadmpeg 解析成功，但导出的 STEP 只有 " + stepBytes + " 字节，没有实体面。";
                    string hint = CadDialect.EmptyGeometryHint(family, assembly);
                    WriteMarker(emptyMarker, "这个文件里没有可显示的实体|" + Flatten(detail) + "|" + Flatten(hint));
                    return ConversionOutcome.Fail("这个文件里没有可显示的实体", detail, hint);
                }

                // 5. 原子落盘：先写 .building.step，确认有实体再改名成正式缓存文件
                try
                {
                    TryDeleteFile(stepPath);
                    File.Move(buildingPath, stepPath);
                }
                catch (Exception ex)
                {
                    TryDeleteFile(buildingPath);
                    Log.Error("缓存改名失败: " + stepPath, ex);
                    return ConversionOutcome.Fail("转换结果写入失败", ex.Message, string.Empty);
                }

                watch.Stop();
                outcome.Ok = true;
                outcome.StepPath = stepPath;
                outcome.Seconds = watch.Elapsed.TotalSeconds;
                if (string.IsNullOrEmpty(outcome.Message)) outcome.Message = Summarize(result.StandardOutput);

                try { WriteDup(dupPath, stepPath); } catch { }

                if (db != null && db.Enabled)
                {
                    try
                    {
                        db.Put(new CacheEntry
                        {
                            Key = key,
                            SourcePath = sourcePath,
                            Extension = FormatCatalog.Describe(sourcePath),
                            Format = FamilyTag(family),
                            StepPath = stepPath,
                            SourceSize = info.Length,
                            StepSize = stepBytes,
                            SourceTicks = info.LastWriteTimeUtc.Ticks,
                            CreatedUtcTicks = DateTime.UtcNow.Ticks,
                            ElapsedMs = (long)watch.Elapsed.TotalMilliseconds,
                            Status = "ok",
                            Message = outcome.Message
                        });
                    }
                    catch (Exception ex)
                    {
                        Log.Error("写入缓存数据库失败", ex);
                    }
                }

                Log.Info("转换成功: " + sourcePath + " -> " + stepPath + " 用时 "
                         + outcome.Seconds.ToString("0.00", CultureInfo.InvariantCulture) + "s");
                EnforceCacheLimit(db);
                return outcome;
            }
            catch (Exception ex)
            {
                Log.Error("转换异常: " + sourcePath, ex);
                return ConversionOutcome.Fail("转换过程出错", ex.Message, string.Empty);
            }
        }

        private static string FamilyTag(CadFamily family)
        {
            switch (family)
            {
                case CadFamily.Nx: return "nx";
                case CadFamily.Creo: return "creo";
                case CadFamily.CreoView: return "pvz";
                case CadFamily.EDrawings: return "edrawings";
                default: return "auto";
            }
        }

        private static string BuildConvertArguments(string sourcePath, string stepPath, bool deep)
        {
            // 输出扩展名决定目标格式：STEP（occt-import-js 能直接三角化）
            // 常规档用 --limits desktop；重试档放开到 --limits service 并加 --full-decode
            string args = "convert " + Quote(sourcePath) + " -o " + Quote(stepPath) + " --force"
                          + (deep ? " --limits service --full-decode" : " --limits desktop");

            // .pvz / .easm / .eprt 都是 ZIP 包，cadmpeg 的自动嗅探容易判成其它 ZIP 系格式，这里直接点名格式
            string ext = FormatCatalog.GetLastExtension(sourcePath);
            if (string.Equals(ext, "pvz", StringComparison.OrdinalIgnoreCase))
                args += " --input-format pvz";
            else if (string.Equals(ext, "easm", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(ext, "eprt", StringComparison.OrdinalIgnoreCase))
                args += " --input-format edrawings";

            return args;
        }

        private static string Quote(string value)
        {
            if (value == null) return "\"\"";
            string v = value.Replace("\"", "\\\"");
            if (v.EndsWith("\\", StringComparison.Ordinal))
                v += "\\";
            return "\"" + v + "\"";
        }

        private sealed class ProcessResult
        {
            public int ExitCode = -1;
            public bool TimedOut;
            public string StandardOutput = string.Empty;
            public string StandardError = string.Empty;
        }

        private static ProcessResult RunProcess(string exe, string arguments, int timeoutMs, CancellationToken token)
        {
            var result = new ProcessResult();
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(exe)
            };

            using (var process = new Process())
            {
                process.StartInfo = psi;
                var stdout = new StringBuilder();
                var stderr = new StringBuilder();

                process.OutputDataReceived += (s, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };

                process.Start();
                // cadmpeg 解码/写 STEP 是纯 CPU 活，拉高优先级让它先吃饱，别被后台任务拖慢
                try { process.PriorityClass = ProcessPriorityClass.High; } catch { }
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                var sw = Stopwatch.StartNew();
                while (!process.HasExited)
                {
                    if (token.IsCancellationRequested)
                    {
                        try { process.Kill(); } catch { }
                        break;
                    }
                    if (sw.ElapsedMilliseconds > timeoutMs)
                    {
                        result.TimedOut = true;
                        try { process.Kill(); } catch { }
                        break;
                    }
                    Thread.Sleep(40);
                }

                try
                {
                    process.WaitForExit(5000);
                    result.ExitCode = process.HasExited ? process.ExitCode : -1;
                }
                catch
                {
                    result.ExitCode = -1;
                }

                result.StandardOutput = stdout.ToString();
                result.StandardError = stderr.ToString();
            }

            return result;
        }

        private static string ComposeDetail(ProcessResult result)
        {
            var sb = new StringBuilder();
            string stdout = (result.StandardOutput ?? string.Empty).Trim();
            string stderr = (result.StandardError ?? string.Empty).Trim();

            if (stderr.Length > 0) sb.AppendLine(stderr);
            if (stdout.Length > 0) sb.AppendLine(stdout);
            if (sb.Length == 0) sb.AppendLine("cadmpeg 退出码：" + result.ExitCode);

            string text = sb.ToString().Trim();
            const int limit = 1600;
            return text.Length > limit ? text.Substring(0, limit) + "…" : text;
        }

        private static string Summarize(string stdout)
        {
            if (string.IsNullOrEmpty(stdout)) return string.Empty;

            string[] lines = stdout.Replace("\r", string.Empty).Split('\n');
            var parts = new StringBuilder();
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("wrote ", StringComparison.OrdinalIgnoreCase)) continue;
                if (line.IndexOf("losses:", StringComparison.OrdinalIgnoreCase) >= 0
                    || line.StartsWith("entities:", StringComparison.OrdinalIgnoreCase))
                {
                    if (parts.Length > 0) parts.Append(" · ");
                    parts.Append(line);
                }
            }

            string text = parts.ToString();
            const int limit = 220;
            return text.Length > limit ? text.Substring(0, limit) + "…" : text;
        }

        public static string ComputeCacheKey(string path, long size, long ticks)
        {
            using (var sha = SHA1.Create())
            {
                string raw = path.ToLowerInvariant() + "|"
                             + size.ToString(CultureInfo.InvariantCulture) + "|"
                             + ticks.ToString(CultureInfo.InvariantCulture) + "|"
                             + ToolStamp();
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                var sb = new StringBuilder(20);
                for (int i = 0; i < 8; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>
        /// 内容指纹：大小 + 首尾各 256 KB + 引擎指纹。大文件也只读 512 KB，
        /// 用来识别「同一份模型换了路径」，避免重复解码。
        /// </summary>
        private static string ContentHash(string path, long size)
        {
            try
            {
                using (var sha = SHA1.Create())
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024))
                {
                    var head = new byte[(int)Math.Min(PartialHashBytes, size)];
                    int read = 0;
                    while (read < head.Length)
                    {
                        int n = fs.Read(head, read, head.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }

                    var tail = new byte[(int)Math.Min(PartialHashBytes, size)];
                    int tailRead = 0;
                    if (size > head.Length)
                    {
                        fs.Seek(Math.Max(0, size - tail.Length), SeekOrigin.Begin);
                        while (tailRead < tail.Length)
                        {
                            int n = fs.Read(tail, tailRead, tail.Length - tailRead);
                            if (n <= 0) break;
                            tailRead += n;
                        }
                    }

                    var buffer = new StringBuilder();
                    buffer.Append(size.ToString(CultureInfo.InvariantCulture)).Append('|').Append(ToolStamp());
                    sha.TransformBlock(Encoding.UTF8.GetBytes(buffer.ToString()), 0, buffer.Length, null, 0);
                    sha.TransformBlock(head, 0, read, null, 0);
                    if (tailRead > 0) sha.TransformBlock(tail, 0, tailRead, null, 0);
                    sha.TransformFinalBlock(new byte[0], 0, 0);

                    byte[] hash = sha.Hash;
                    var sb = new StringBuilder(20);
                    for (int i = 0; i < 8; i++)
                        sb.Append(hash[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch
            {
                return ComputeCacheKey(path, size, 0);
            }
        }

        private static string _toolStamp;

        /// <summary>把 cadmpeg 自身的大小/时间掺进缓存键：换引擎版本后旧 STEP 缓存自动失效。</summary>
        private static string ToolStamp()
        {
            if (_toolStamp != null) return _toolStamp;
            try
            {
                var info = new FileInfo(AppPaths.CadmpegExe);
                _toolStamp = info.Exists
                    ? info.Length.ToString(CultureInfo.InvariantCulture) + "@" + info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)
                    : "none";
            }
            catch { _toolStamp = "none"; }
            return _toolStamp;
        }

        private static string MakeSafeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "model";
            var sb = new StringBuilder(name.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in name)
            {
                bool bad = false;
                for (int i = 0; i < invalid.Length; i++)
                {
                    if (c == invalid[i]) { bad = true; break; }
                }
                sb.Append(bad ? '_' : c);
            }
            string result = sb.ToString().Trim();
            if (result.Length == 0) result = "model";
            if (result.Length > 60) result = result.Substring(0, 60);
            return result;
        }

        private static string Flatten(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private static void WriteMarker(string path, string content)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, content ?? string.Empty, new UTF8Encoding(false));
            }
            catch { }
        }

        private static string[] ReadMarker(string path)
        {
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                return text.Split('|');
            }
            catch { return new string[0]; }
        }

        private static string TryReadDup(string dupPath)
        {
            try
            {
                if (!File.Exists(dupPath)) return null;
                string target = File.ReadAllText(dupPath, Encoding.UTF8).Trim();
                if (target.Length == 0) return null;
                if (File.Exists(target) && new FileInfo(target).Length >= MinUsefulStepBytes)
                    return target;
                TryDeleteFile(dupPath);
            }
            catch { }
            return null;
        }

        private static void WriteDup(string dupPath, string stepPath)
        {
            string dir = Path.GetDirectoryName(dupPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(dupPath, stepPath, new UTF8Encoding(false));
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void TouchFolder(string folder)
        {
            try { if (!string.IsNullOrEmpty(folder)) Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow); } catch { }
        }

        private static void TryDeleteFolder(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch { }
        }

        /// <summary>缓存上限：目录超过 300 个时按最后访问时间淘汰最旧的；同内容索引里过期的条目一并清掉。</summary>
        private static void EnforceCacheLimit(CacheDb db)
        {
            try
            {
                string[] folders = Directory.GetDirectories(AppPaths.CacheDir);
                var real = new System.Collections.Generic.List<string>(folders.Length);
                foreach (string f in folders)
                {
                    if (string.Equals(Path.GetFileName(f), DupFolderName, StringComparison.OrdinalIgnoreCase)) continue;
                    real.Add(f);
                }

                if (real.Count > MaxCacheFolders)
                {
                    real.Sort(delegate(string a, string b)
                    {
                        return Directory.GetLastWriteTimeUtc(a).CompareTo(Directory.GetLastWriteTimeUtc(b));
                    });

                    int removeCount = real.Count - MaxCacheFolders;
                    for (int i = 0; i < removeCount; i++)
                    {
                        string key = Path.GetFileName(real[i]);
                        TryDeleteFolder(real[i]);
                        if (db != null) db.Remove(key);
                    }
                    Log.Info("缓存清理：删除 " + removeCount + " 个最旧的转换结果");
                }

                PurgeDupIndex();
            }
            catch (Exception ex)
            {
                Log.Error("缓存清理失败", ex);
            }
        }

        private static void PurgeDupIndex()
        {
            try
            {
                string dir = Path.Combine(AppPaths.CacheDir, DupFolderName);
                if (!Directory.Exists(dir)) return;

                DateTime limit = DateTime.UtcNow.AddDays(-14);
                int removed = 0;
                foreach (string f in Directory.GetFiles(dir, "*.key"))
                {
                    bool stale = File.GetLastWriteTimeUtc(f) < limit;
                    if (!stale)
                    {
                        string target = File.ReadAllText(f, Encoding.UTF8).Trim();
                        stale = target.Length == 0 || !File.Exists(target);
                    }
                    if (stale)
                    {
                        TryDeleteFile(f);
                        removed++;
                    }
                }
                if (removed > 0) Log.Info("同内容索引清理：" + removed + " 条");
            }
            catch { }
        }
    }
}
