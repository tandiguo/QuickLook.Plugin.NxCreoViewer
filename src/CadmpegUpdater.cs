using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace QuickLook.Plugin.NxCreoViewer
{
    /// <summary>
    /// cadmpeg 转换器的版本探测与自动更新。
    ///
    /// 流程：探测本机版本（cadmpeg --version，结果缓存到 data\cadmpeg.version）
    ///       → 查 GitHub releases（https://github.com/cadmpeg/cadmpeg）
    ///       → 有更高版本就下载 Windows 包、按官方 .sha256 校验
    ///       → 解出 cadmpeg.exe、跑一次 --version 自检、替换 tools\cadmpeg.exe（旧文件改名为 .old 后删除）。
    ///
    /// 全过程在一个后台线程上跑，进度通过回调交给界面上的版本按钮显示。
    /// </summary>
    internal static class CadmpegUpdater
    {
        private const string ReleasesApi = "https://api.github.com/repos/cadmpeg/cadmpeg/releases?per_page=10";
        public const string RepoUrl = "https://github.com/cadmpeg/cadmpeg";

        private const string WindowsAssetName = "cadmpeg-x86_64-pc-windows-msvc.zip";

        private static readonly object Sync = new object();
        private static string _version;
        private static int _busy;

        public static bool IsBusy
        {
            get { return Volatile.Read(ref _busy) == 1; }
        }

        /// <summary>本机 cadmpeg 版本（可能为空：还没探测过）。</summary>
        public static string Version
        {
            get
            {
                lock (Sync)
                {
                    // 调试用：NXCREO_CADMPEG_FAKE_CURRENT=0.7.7 可以把「本机版本」伪装成旧版，
                    // 用来完整跑一遍下载 + 校验 + 替换流程（不影响正常使用）。
                    string fake = Environment.GetEnvironmentVariable("NXCREO_CADMPEG_FAKE_CURRENT");
                    if (!string.IsNullOrEmpty(fake)) return fake;

                    if (_version != null) return _version;
                    _version = ReadCachedVersion();
                    return _version;
                }
            }
        }

        /// <summary>启动预热时在后台调一次，之后界面按钮直接拿缓存的版本号。</summary>
        public static void Probe()
        {
            try
            {
                string v = RunVersion(AppPaths.CadmpegExe);
                if (!string.IsNullOrEmpty(v))
                {
                    lock (Sync) { _version = v; }
                    WriteCachedVersion(v);
                    return;
                }
            }
            catch (Exception ex)
            {
                Log.Info("探测 cadmpeg 版本失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 检查并更新到最新版。progress 会在后台线程上被调用：
        ///   phase = checking / downloading / verifying / done / latest / error / busy
        /// </summary>
        public static void Update(Action<string, string, int> progress)
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            {
                Report(progress, "busy", "正在更新，请稍候…", 0);
                return;
            }

            string current = Version;
            try
            {
                PrepareTls();

                Report(progress, "checking", "正在检查最新版本…", 0);
                ReleaseInfo latest = FindLatestRelease();
                if (latest == null)
                {
                    Report(progress, "error", "没查到可用的发布版本", 0);
                    return;
                }

                int cmp = CompareVersion(latest.Version, current);
                if (cmp <= 0)
                {
                    Log.Info("cadmpeg 已是最新：" + current + "（远端 " + latest.Tag + "）");
                    Report(progress, "latest", "已是最新 v" + (string.IsNullOrEmpty(current) ? latest.Version : current), 100);
                    return;
                }

                if (string.IsNullOrEmpty(latest.WindowsUrl))
                {
                    Report(progress, "error", "该版本没有 Windows 包", 0);
                    return;
                }

                Log.Info("发现 cadmpeg 新版本 " + latest.Tag + "（本机 " + current + "），开始下载");

                string tempDir = Path.Combine(Path.GetTempPath(), "nxcreo-cadmpeg-update");
                Directory.CreateDirectory(tempDir);
                string zipPath = Path.Combine(tempDir, WindowsAssetName);

                // 先拿校验值：优先官方发布的 .sha256 文件，其次 API 里的 digest
                Report(progress, "checking", "正在获取安装包信息…", 0);
                string expected = null;
                if (!string.IsNullOrEmpty(latest.WindowsShaUrl))
                {
                    try { expected = FirstToken(HttpGetText(latest.WindowsShaUrl)); }
                    catch (Exception ex) { Log.Info("下载 sha256 失败：" + ex.Message); }
                }
                if (string.IsNullOrEmpty(expected)) expected = latest.WindowsSha256;

                // 上次已经下载好并校验通过的包就直接复用（一次 96 MB，别重复下）
                bool reuse = false;
                if (!string.IsNullOrEmpty(expected) && File.Exists(zipPath))
                {
                    try
                    {
                        if (string.Equals(Sha256File(zipPath), expected.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            reuse = true;
                            Log.Info("检测到已校验的安装包，跳过下载：" + zipPath);
                            Report(progress, "verifying", "已有安装包，跳过下载", 100);
                        }
                    }
                    catch { }
                }

                if (!reuse)
                {
                    Report(progress, "downloading", "正在下载 v" + latest.Version + " …", 0);
                    HttpDownload(latest.WindowsUrl, zipPath, delegate(int percent, long got, long total)
                    {
                        Report(progress, "downloading",
                            "下载中 " + percent + "%（" + (got / (1024 * 1024)) + "/" + (total / (1024 * 1024)) + " MB）", percent);
                    });
                }

                Report(progress, "verifying", "正在校验安装包…", 100);
                if (!string.IsNullOrEmpty(expected))
                {
                    string actual = Sha256File(zipPath);
                    if (!string.Equals(actual, expected.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Info("安装包校验不一致：期望 " + expected + " 实际 " + actual);
                        Report(progress, "error", "安装包校验失败，已取消更新", 0);
                        try { File.Delete(zipPath); } catch { }
                        return;
                    }
                    Log.Info("安装包 sha256 校验通过");
                }
                else
                {
                    Log.Info("该版本没有提供 sha256，跳过校验");
                }

                Report(progress, "verifying", "正在解压 cadmpeg.exe…", 100);
                string newExe = Path.Combine(tempDir, "cadmpeg-" + latest.Version + ".exe");
                ExtractExe(zipPath, newExe);

                string newVersion = RunVersion(newExe);
                if (string.IsNullOrEmpty(newVersion))
                {
                    Report(progress, "error", "新版本无法运行，已取消更新", 0);
                    return;
                }
                if (CompareVersion(newVersion, latest.Version) < 0)
                {
                    Log.Info("解出的版本 " + newVersion + " 低于发布版本 " + latest.Version);
                }
                Log.Info("新 cadmpeg 自检通过：" + newVersion);

                Report(progress, "verifying", "正在替换旧转换器…", 100);
                ReplaceExe(newExe);

                lock (Sync) { _version = newVersion; }
                WriteCachedVersion(newVersion);
                try { File.Delete(zipPath); } catch { }

                Log.Info("cadmpeg 已更新到 " + newVersion + "（原 " + current + "）");
                Report(progress, "done", "已更新到 v" + newVersion + "，重开文件生效", 100);
            }
            catch (Exception ex)
            {
                Log.Error("cadmpeg 更新失败", ex);
                Report(progress, "error", "更新失败：" + Shorten(ex.Message), 0);
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
            }
        }

        private static void Report(Action<string, string, int> progress, string phase, string text, int percent)
        {
            Log.Info("[cadmpeg 更新] " + phase + " | " + text);
            if (progress == null) return;
            try { progress(phase, text, percent); } catch { }
        }

        private static string Shorten(string text)
        {
            if (string.IsNullOrEmpty(text)) return "未知错误";
            return text.Length <= 60 ? text : text.Substring(0, 60) + "…";
        }

        // ── 版本号 ─────────────────────────────────────────────────────────────

        private static string RunVersion(string exePath)
        {
            if (!File.Exists(exePath)) return null;

            var info = new ProcessStartInfo(exePath, "--version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using (Process p = Process.Start(info))
            {
                if (p == null) return null;
                string text = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(15000))
                {
                    try { p.Kill(); } catch { }
                    return null;
                }
                Match m = Regex.Match(text ?? string.Empty, @"(\d+\.\d+(?:\.\d+)?)");
                return m.Success ? m.Groups[1].Value : null;
            }
        }

        private static int CompareVersion(string a, string b)
        {
            int[] pa = ParseVersion(a), pb = ParseVersion(b);
            if (pb == null) return pa == null ? 0 : 1;
            if (pa == null) return -1;
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                int x = i < pa.Length ? pa[i] : 0;
                int y = i < pb.Length ? pb[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }
            return 0;
        }

        private static int[] ParseVersion(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Match m = Regex.Match(text, @"(\d+)(?:\.(\d+))?(?:\.(\d+))?");
            if (!m.Success) return null;
            var parts = new List<int>();
            for (int i = 1; i <= 3; i++)
            {
                Group g = m.Groups[i];
                parts.Add(g.Success ? int.Parse(g.Value, CultureInfo.InvariantCulture) : 0);
            }
            return parts.ToArray();
        }

        private static string VersionCachePath
        {
            get { return Path.Combine(AppPaths.DataRoot, "cadmpeg.version"); }
        }

        private static string ReadCachedVersion()
        {
            try
            {
                string path = VersionCachePath;
                if (!File.Exists(path)) return string.Empty;

                string[] lines = File.ReadAllLines(path);
                if (lines.Length >= 2)
                {
                    string cachedVersion = lines[0].Trim();
                    long cachedTicks;
                    if (long.TryParse(lines[1].Trim(), out cachedTicks))
                    {
                        var exe = new FileInfo(AppPaths.CadmpegExe);
                        // 转换器被换过（时间戳变了）就不再相信缓存
                        if (exe.Exists && exe.LastWriteTimeUtc.Ticks == cachedTicks) return cachedVersion;
                    }
                }
            }
            catch { }
            return string.Empty;
        }

        private static void WriteCachedVersion(string version)
        {
            try
            {
                var exe = new FileInfo(AppPaths.CadmpegExe);
                if (!exe.Exists) return;
                File.WriteAllText(VersionCachePath,
                    version + Environment.NewLine + exe.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture),
                    new UTF8Encoding(false));
            }
            catch { }
        }

        // ── GitHub releases ───────────────────────────────────────────────────

        private sealed class ReleaseInfo
        {
            public string Tag;
            public string Version;
            public bool Prerelease;
            public string WindowsUrl;
            public string WindowsShaUrl;
            public string WindowsSha256;
        }

        private static ReleaseInfo FindLatestRelease()
        {
            string json = HttpGetText(ReleasesApi);
            if (string.IsNullOrEmpty(json)) return null;

            // 每个 release 对象里 tag_name 都在 assets 之前，按 tag_name 切块足够稳。
            MatchCollection tags = Regex.Matches(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (tags.Count == 0) return null;

            var blocks = new List<string>();
            for (int i = 0; i < tags.Count; i++)
            {
                int start = tags[i].Index;
                int end = i + 1 < tags.Count ? tags[i + 1].Index : json.Length;
                blocks.Add(json.Substring(start, end - start));
            }

            ReleaseInfo best = null;
            for (int i = 0; i < blocks.Count; i++)
            {
                string block = blocks[i];
                var info = new ReleaseInfo
                {
                    Tag = tags[i].Groups[1].Value,
                    Version = NormalizeVersion(tags[i].Groups[1].Value),
                    Prerelease = block.IndexOf("\"prerelease\": true", StringComparison.OrdinalIgnoreCase) >= 0
                };

                // assets 里每个对象是 name → … → browser_download_url → … → digest，
                // 按「name 后面 1200 个字符内」定位，才不会把别的平台的 digest 认成 Windows 包的。
                info.WindowsUrl = AssetUrl(block, WindowsAssetName);
                info.WindowsShaUrl = AssetUrl(block, WindowsAssetName + ".sha256");
                info.WindowsSha256 = AssetDigest(block, WindowsAssetName);

                if (info.Prerelease) continue;
                if (string.IsNullOrEmpty(info.WindowsUrl)) continue;
                if (best == null || CompareVersion(info.Version, best.Version) > 0) best = info;
            }

            return best;
        }

        private static string AssetUrl(string block, string assetName)
        {
            Match m = Regex.Match(block,
                "\"name\"\\s*:\\s*\"" + Regex.Escape(assetName) + "\"" +
                "[\\s\\S]{0,1500}?\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string AssetDigest(string block, string assetName)
        {
            Match m = Regex.Match(block,
                "\"name\"\\s*:\\s*\"" + Regex.Escape(assetName) + "\"" +
                "[\\s\\S]{0,1500}?\"digest\"\\s*:\\s*\"sha256:([0-9a-fA-F]{64})\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string NormalizeVersion(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return string.Empty;
            Match m = Regex.Match(tag, @"\d+(?:\.\d+){1,2}");
            return m.Success ? m.Value : tag.TrimStart('v', 'V');
        }

        // ── 下载 / 校验 / 替换 ────────────────────────────────────────────────

        private static void PrepareTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // Tls12
                ServicePointManager.Expect100Continue = false;
            }
            catch { }
        }

        private static HttpWebRequest CreateRequest(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "QuickLook.Plugin.NxCreoViewer";
            request.Accept = "application/vnd.github+json";
            request.AllowAutoRedirect = true;
            request.Timeout = 30000;
            request.ReadWriteTimeout = 120000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Proxy = null; // 直连，别继承系统代理里的 autoconfig 脚本（首次请求会卡几百毫秒）
            return request;
        }

        private static string HttpGetText(string url)
        {
            HttpWebRequest request = CreateRequest(url);
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static string FirstToken(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[0] : null;
        }

        /// <summary>
        /// 下载安装包。GitHub 单连接只有几十 KB/s，这里在支持 Range 的情况下开 8 段并行，
        /// 最后按顺序拼成一个文件；不支持 Range 或出异常时退回单连接。
        /// </summary>
        private static void HttpDownload(string url, string targetPath, Action<int, long, long> progress)
        {
            long total = -1;
            bool supportsRanges = false;

            // 只取 1 MB 测一次：拿 Content-Range 里的总大小，顺带确认服务器支持分段
            try
            {
                ProbeRange(url, out total, out supportsRanges);
                Log.Info("安装包大小 " + (total > 0 ? (total / (1024 * 1024)) + " MB" : "未知")
                         + "，分段下载：" + (supportsRanges ? "支持" : "不支持"));
            }
            catch (Exception ex)
            {
                Log.Info("探测下载大小失败，改用单连接：" + ex.Message);
            }

            if (supportsRanges && total > 6L * 1024 * 1024)
            {
                try
                {
                    DownloadParallel(url, targetPath, total, progress);
                    return;
                }
                catch (Exception ex)
                {
                    Log.Info("多段下载失败，退回单连接：" + ex.Message);
                }
            }

            DownloadSingle(url, targetPath, progress);
        }

        private static void ProbeRange(string url, out long total, out bool ranged)
        {
            total = -1;
            ranged = false;

            HttpWebRequest request = CreateRequest(url);
            request.AddRange(0, 1024 * 1024 - 1);
            request.Timeout = 90000;

            using (var response = (HttpWebResponse)request.GetResponse())
            {
                string contentRange = response.Headers["Content-Range"];
                if (response.StatusCode == HttpStatusCode.PartialContent && !string.IsNullOrEmpty(contentRange))
                {
                    int slash = contentRange.LastIndexOf('/');
                    if (slash > 0 && long.TryParse(contentRange.Substring(slash + 1), out total) && total > 0)
                        ranged = true;
                }
                else if (response.ContentLength > 0)
                {
                    total = response.ContentLength;
                }
            }
        }

        private static void DownloadSingle(string url, string targetPath, Action<int, long, long> progress)
        {
            HttpWebRequest request = CreateRequest(url);
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                using (Stream input = response.GetResponseStream())
                using (var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 256 * 1024))
                {
                    long total = response.ContentLength;
                    var buffer = new byte[256 * 1024];
                    long got = 0;
                    int lastPercent = -1;
                    int read;
                    while (input != null && (read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        got += read;
                        if (progress != null && total > 0)
                        {
                            int percent = (int)(got * 100 / total);
                            if (percent != lastPercent)
                            {
                                lastPercent = percent;
                                progress(percent, got, total);
                            }
                        }
                    }
                    if (progress != null) progress(100, got, total);
                }
            }
            catch (Exception)
            {
                try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
                throw;
            }
        }

        /// <summary>
        /// 分段并行下载：4 段，每段断线后从「已经写下去的位置」续传（Range 续），
        /// 进度只增不减，避免某一段重试时百分比往回跳。
        /// </summary>
        private static void DownloadParallel(string url, string targetPath, long total, Action<int, long, long> progress)
        {
            const int parts = 4;
            long chunk = total / parts;
            string[] partPaths = new string[parts];
            long[] partGot = new long[parts];
            var errors = new List<Exception>();
            int lastPercent = -1;
            var sync = new object();

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath));

            var threads = new Thread[parts];
            for (int i = 0; i < parts; i++)
            {
                int index = i;
                long partStart = index * chunk;
                long partEnd = index == parts - 1 ? total - 1 : (index + 1) * chunk - 1;
                long partLength = partEnd - partStart + 1;
                partPaths[index] = targetPath + ".part" + index;

                threads[index] = new Thread(delegate()
                {
                    for (int attempt = 0; attempt < 6; attempt++)
                    {
                        long have = partGot[index];
                        if (have >= partLength) return;

                        try
                        {
                            HttpWebRequest request = CreateRequest(url);
                            request.AddRange(partStart + have, partEnd);
                            request.Timeout = 60000;
                            request.ReadWriteTimeout = 120000;

                            using (var response = (HttpWebResponse)request.GetResponse())
                            using (Stream input = response.GetResponseStream())
                            using (var output = new FileStream(partPaths[index],
                                       have > 0 ? FileMode.Append : FileMode.Create,
                                       FileAccess.Write, FileShare.None, 256 * 1024))
                            {
                                var buffer = new byte[256 * 1024];
                                int read;
                                while (input != null && (read = input.Read(buffer, 0, buffer.Length)) > 0)
                                {
                                    output.Write(buffer, 0, read);
                                    have += read;

                                    long sum = 0;
                                    if (have > partGot[index]) partGot[index] = have;
                                    lock (sync)
                                    {
                                        for (int k = 0; k < parts; k++) sum += partGot[k];
                                        if (progress != null && total > 0)
                                        {
                                            int percent = (int)(sum * 100 / total);
                                            if (percent > lastPercent)
                                            {
                                                lastPercent = percent;
                                                progress(percent, sum, total);
                                            }
                                        }
                                    }
                                }
                            }

                            if (have >= partLength) return;
                            Log.Info("分段 " + index + " 提前结束（" + have + "/" + partLength + "），续传");
                        }
                        catch (Exception ex)
                        {
                            lock (sync) { errors.Add(ex); }
                            Log.Info("分段 " + index + " 第 " + (attempt + 1) + " 次失败：" + ex.Message);
                            Thread.Sleep(700 * (attempt + 1));
                        }
                    }
                });
                threads[index].IsBackground = true;
                threads[index].Start();
            }

            foreach (Thread t in threads) t.Join();

            for (int i = 0; i < parts; i++)
            {
                if (partGot[i] < (i == parts - 1 ? total - 1 - i * chunk + 1 : chunk))
                    throw new IOException("分段 " + i + " 未下载完整");
            }

            // 按顺序拼接
            using (var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024))
            {
                for (int i = 0; i < parts; i++)
                {
                    using (var part = new FileStream(partPaths[i], FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024))
                    {
                        part.CopyTo(output, 1024 * 1024);
                    }
                    try { File.Delete(partPaths[i]); } catch { }
                }
            }

            if (progress != null) progress(100, total, total);
        }

        private static string Sha256File(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(stream);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        private static void ExtractExe(string zipPath, string targetPath)
        {
            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry entry = null;
                foreach (ZipArchiveEntry e in archive.Entries)
                {
                    string name = e.FullName.Replace('\\', '/');
                    if (name.EndsWith("cadmpeg.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        entry = e;
                        break;
                    }
                }

                if (entry == null)
                    throw new InvalidOperationException("安装包里没有 cadmpeg.exe");

                try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }

                // 300 MB，边解边写，避免一次性占内存
                using (Stream input = entry.Open())
                using (var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024))
                {
                    input.CopyTo(output, 1024 * 1024);
                }
            }
        }

        private static void ReplaceExe(string newExePath)
        {
            string toolsDir = AppPaths.ToolsDir;
            string exePath = AppPaths.CadmpegExe;
            if (newExePath.StartsWith(toolsDir, StringComparison.OrdinalIgnoreCase))
            {
                // 已经在目标目录里了，直接改名即可
                TryDelete(exePath + ".old");
                if (File.Exists(exePath))
                {
                    File.Move(exePath, exePath + ".old");
                }
                File.Move(newExePath, exePath);
                TryDelete(exePath + ".old");
                return;
            }

            Directory.CreateDirectory(toolsDir);
            string staged = Path.Combine(toolsDir, "cadmpeg.new.exe");
            TryDelete(staged);
            File.Copy(newExePath, staged, true);

            // 被占用时（正在转换 / 杀毒软件扫描）重试几次
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    TryDelete(exePath + ".old");
                    if (File.Exists(exePath)) File.Move(exePath, exePath + ".old");
                    File.Move(staged, exePath);
                    TryDelete(exePath + ".old");
                    try { File.Delete(newExePath); } catch { }
                    return;
                }
                catch (Exception ex)
                {
                    if (attempt == 5) throw;
                    Log.Info("替换 cadmpeg.exe 第 " + (attempt + 1) + " 次失败：" + ex.Message + "，稍后重试");
                    Thread.Sleep(400);
                }
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
