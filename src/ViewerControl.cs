using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace QuickLook.Plugin.NxCreoViewer
{
    /// <summary>
    /// 预览界面：WPF 控件 + WebView2。
    ///
    /// 前端直接使用 QuickLook.Plugin.StepViewer 3.0.2 的原版 Assets（viewer.html 及其 js/css），
    /// 因此界面、操作逻辑、功能与 3.0.2 逐像素一致，本插件只负责「把原生 CAD 转成 STEP 并递过去」。
    ///
    /// 与 StepViewer 的隔离点：插件命名空间、安装目录、缓存目录、WebView2 用户数据目录、
    /// 虚拟主机名全部独立；接管的扩展名与 StepViewer 完全不重叠。
    /// </summary>
    public class ViewerControl : UserControl, IDisposable
    {
        /// <summary>页面所在虚拟主机。</summary>
        private const string ViewerHost = "nxcreo-viewer.local";

        /// <summary>页面地址：虚拟主机根下的 viewer.html（资源由 WebResourceRequested 从插件 Assets 直供）。</summary>
        private const string ViewerUrl = "https://" + ViewerHost + "/viewer.html";

        /// <summary>
        /// 转换出的 STEP 在同一主机下的 c 目录（联接指向 ConvertedCache）：
        /// 与页面同源，fetch 不会被跨域策略拦掉，也不用把缓存写进插件安装目录。
        /// </summary>
        private const string CacheUrlPrefix = "https://" + ViewerHost + "/c/";

        private readonly WebView2 _webView;
        private CacheDb _db;
        private readonly object _dbLock = new object();
        private bool _dbResolved;
        private readonly object _sync = new object();
        private readonly Queue<string> _outbox = new Queue<string>();
        private bool _canPost;

        /// <summary>WebView2 环境在进程内只建一次，第二次预览直接复用（省掉 0.3–0.8 秒）。</summary>
        private static Task<CoreWebView2Environment> _sharedEnvironment;
        private static readonly object _environmentLock = new object();

        private bool _initialized;
        private bool _jsReady;
        private bool _readyRaised;
        private bool _disposed;
        private string _filePath;
        private string _stepPath;
        private string _extension = string.Empty;
        private string _formatLabel = string.Empty;
        private string _familyName = "auto";
        private CadFamily _family = CadFamily.Unknown;
        private CancellationTokenSource _cts;
        private System.Windows.Threading.DispatcherTimer _watchdog;

        /// <summary>
        /// 页面已握手（或已确定失败）。宿主必须据此把 ContextObject.IsBusy 置回 false，
        /// 否则 QuickLook 的内容层会一直保持隐藏，只剩转圈。
        /// </summary>
        public event EventHandler Ready;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string fileName);

        public ViewerControl()
        {
            Background = new SolidColorBrush(Color.FromRgb(255, 255, 255));

            _webView = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 255, 255)
            };

            Content = _webView;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            MinWidth = 320;
            MinHeight = 240;
        }

        /// <summary>
        /// 缓存索引数据库按需打开：只有真的要转换/写缓存时才付 SQLite 的打开成本，
        /// 纯缓存命中的打开路径上完全不碰数据库。
        /// </summary>
        private CacheDb Database
        {
            get
            {
                lock (_dbLock)
                {
                    if (_dbResolved) return _db;
                    _dbResolved = true;
                    try
                    {
                        _db = new CacheDb(AppPaths.DatabasePath);
                        if (!_db.Enabled)
                            Log.Info("缓存数据库不可用（仅文件缓存）：" + _db.LastError);
                    }
                    catch (Exception ex)
                    {
                        Log.Error("打开缓存数据库失败", ex);
                        _db = null;
                    }
                    return _db;
                }
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            base.MeasureOverride(availableSize);
            double w = double.IsInfinity(availableSize.Width) ? 1100 : availableSize.Width;
            double h = double.IsInfinity(availableSize.Height) ? 800 : availableSize.Height;
            if (w < MinWidth) w = MinWidth;
            if (h < MinHeight) h = MinHeight;
            return new Size(w, h);
        }

        /// <summary>由 Plugin.View 调用，指定要预览的文件。</summary>
        public void Load(string path)
        {
            _filePath = path;
            _extension = FormatCatalog.Describe(path);
            _family = CadDialect.Detect(path);
            _formatLabel = CadDialect.ProductLabel(_family, path);
            _familyName = _family == CadFamily.Nx ? "nx" : (_family == CadFamily.Creo ? "creo" : "auto");

            Log.Info("开始预览 " + path + "（" + _formatLabel + "）");

            // 转换和页面启动并行跑：页面还没握手时消息先排队，握手后按序发出。
            StartConversion();
        }

        private static Task<CoreWebView2Environment> GetEnvironmentAsync()
        {
            lock (_environmentLock)
            {
                if (_sharedEnvironment == null)
                {
                    string arguments = "--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows";

                    // 调试用：设置环境变量 NXCREO_CDP=端口 时打开远端调试，方便自动化验证页面
                    string debugPort = Environment.GetEnvironmentVariable("NXCREO_CDP");
                    if (!string.IsNullOrEmpty(debugPort))
                        arguments += " --remote-debugging-port=" + debugPort;

                    var options = new CoreWebView2EnvironmentOptions
                    {
                        // 前台预览不需要后台节流，压低首帧等待
                        AdditionalBrowserArguments = arguments
                    };
                    _sharedEnvironment = CoreWebView2Environment.CreateAsync(null, AppPaths.WebView2UserDataDir, options);
                    _sharedEnvironment.ContinueWith(delegate(Task<CoreWebView2Environment> t)
                    {
                        if (t.IsFaulted || t.IsCanceled)
                        {
                            lock (_environmentLock) { _sharedEnvironment = null; }
                        }
                    });
                }
                return _sharedEnvironment;
            }
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_initialized) return;
            _initialized = true;

            _watchdog = new System.Windows.Threading.DispatcherTimer();
            _watchdog.Interval = TimeSpan.FromSeconds(12);
            _watchdog.Tick += delegate
            {
                if (_watchdog != null) _watchdog.Stop();
                if (_jsReady || _disposed) return;
                Log.Info("页面握手超时（12 秒）");
                ShowFatal("预览内核没有响应",
                    "WebView2 页面在 12 秒内没有完成初始化。可以重新按一次空格，或查看日志：" + AppPaths.LogFilePath);
            };
            _watchdog.Start();

            try
            {
                PreloadWebView2Loader();

                CoreWebView2Environment environment = await GetEnvironmentAsync();
                await _webView.EnsureCoreWebView2Async(environment);

                CoreWebView2 core = _webView.CoreWebView2;
                if (core == null)
                {
                    ShowFatal("WebView2 初始化失败", "请确认系统已安装 Microsoft Edge WebView2 运行时。");
                    return;
                }

                CoreWebView2Settings settings = core.Settings;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreDevToolsEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = true;
                settings.AreBrowserAcceleratorKeysEnabled = true;
                settings.IsSwipeNavigationEnabled = false;

                core.AddWebResourceRequestedFilter("https://" + ViewerHost + "/*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += OnWebResourceRequested;

                // 右下角 cadmpeg 版本按钮：用注入脚本挂到页面上，原版 Assets 一个字节都不改
                try
                {
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(BuildCadmpegPillScript());
                }
                catch (Exception ex)
                {
                    Log.Info("挂载 cadmpeg 版本按钮失败：" + ex.Message);
                }

                core.WebMessageReceived += OnWebMessageReceived;
                core.NavigationCompleted += OnNavigationCompleted;
                core.Navigate(ViewerUrl);

                Log.Info("查看器已启动，资源目录：" + AppPaths.AssetsDir);
            }
            catch (Exception ex)
            {
                Log.Error("WebView2 启动失败", ex);
                ShowFatal("无法启动预览内核", ex.Message);
            }
        }

        /// <summary>
        /// 页面与模型全部由本方法用内存响应提供（同一个虚拟主机、同一个源）：
        ///   https://nxcreo-viewer.local/...               → 插件 Assets
        ///   https://nxcreo-viewer.local/c/...             → ConvertedCache（转换出的 STEP）
        /// 这样即使插件装在只读目录、缓存放在 %LOCALAPPDATA%，页面 fetch 依旧是同源请求。
        /// </summary>
        private void OnWebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                string uri = e.Request.Uri ?? string.Empty;
                if (!uri.StartsWith("https://" + ViewerHost + "/", StringComparison.OrdinalIgnoreCase))
                    return;

                string path = uri.Substring(("https://" + ViewerHost).Length);
                int q = path.IndexOf('?');
                if (q >= 0) path = path.Substring(0, q);
                if (path.Length == 0 || path == "/") path = "/viewer.html";

                string root;
                string relative;
                bool isAsset;
                if (path.StartsWith("/c/", StringComparison.OrdinalIgnoreCase))
                {
                    root = AppPaths.CacheDir;
                    relative = path.Substring(3);
                    isAsset = false;
                }
                else
                {
                    root = AppPaths.AssetsDir;
                    relative = path.TrimStart('/');
                    isAsset = true;
                }

                relative = Uri.UnescapeDataString(relative).Replace('/', '\\');
                string full = Path.GetFullPath(Path.Combine(root, relative));

                CoreWebView2Deferral deferral = e.GetDeferral();

                if (!full.StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                {
                    Log.Info("未找到请求的资源：" + uri);
                    Respond(e, deferral, null, "text/plain", null, false, false);
                    return;
                }

                string mime = MimeFor(full);

                // 页面静态资源带 ETag + no-cache：第二次打开时浏览器发 If-None-Match，
                // 我们回 304（不传 7.7MB 的 wasm），Chromium 才能复用磁盘缓存与已编译的 wasm 代码。
                string etag = null;
                if (isAsset)
                {
                    var fi = new FileInfo(full);
                    etag = "\"" + fi.Length.ToString("x", CultureInfo.InvariantCulture) + "-"
                           + fi.LastWriteTimeUtc.Ticks.ToString("x", CultureInfo.InvariantCulture) + "\"";

                    string inm = null;
                    try { inm = e.Request.Headers.GetHeader("If-None-Match"); } catch { }
                    if (!string.IsNullOrEmpty(inm) && inm.IndexOf(etag, StringComparison.Ordinal) >= 0)
                    {
                        Respond(e, deferral, null, mime, etag, false, true);
                        return;
                    }

                    byte[] hot = PeekAssetBytes(full);
                    if (hot != null)
                    {
                        Respond(e, deferral, hot, mime, etag, true, false);
                        return;
                    }
                }

                bool asset = isAsset;
                Task.Run(delegate
                {
                    byte[] bytes = null;
                    try { bytes = asset ? GetAssetBytes(full) : File.ReadAllBytes(full); }
                    catch (Exception ex) { Log.Info("读取资源失败：" + full + " " + ex.Message); }

                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        Respond(e, deferral, bytes, mime, etag, asset, false);
                    }));
                });
            }
            catch (Exception ex)
            {
                Log.Info("资源请求处理失败：" + ex.Message);
            }
        }

        private static string MimeFor(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": return "text/javascript; charset=utf-8";
                case ".mjs": return "text/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".wasm": return "application/wasm";
                case ".json": return "application/json; charset=utf-8";
                case ".png": return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".svg": return "image/svg+xml";
                case ".ico": return "image/x-icon";
                case ".woff": return "font/woff";
                case ".woff2": return "font/woff2";
                case ".ttf": return "font/ttf";
                default: return "application/octet-stream";
            }
        }

        private void Respond(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral,
            byte[] bytes, string mime, string etag, bool cacheable, bool notModified)
        {
            try
            {
                CoreWebView2 core = _webView == null ? null : _webView.CoreWebView2;
                if (core == null) return;

                Stream stream = bytes != null ? new MemoryStream(bytes, false) : null;
                var headers = new StringBuilder();
                headers.Append("Content-Type: ").Append(mime ?? "application/octet-stream").Append("\r\n");
                // 5 分钟内同一份页面资源不再向宿主发请求（省掉十几个本地往返），
                // 超过 5 分钟走 If-None-Match 校验，插件升级后也不会长期显示旧界面。
                headers.Append(cacheable || notModified ? "Cache-Control: public, max-age=300\r\n" : "Cache-Control: no-store\r\n");
                if (!string.IsNullOrEmpty(etag)) headers.Append("ETag: ").Append(etag).Append("\r\n");
                headers.Append("Access-Control-Allow-Origin: *");

                int status = notModified ? 304 : (bytes != null ? 200 : 404);
                string reason = notModified ? "Not Modified" : (bytes != null ? "OK" : "Not Found");

                e.Response = core.Environment.CreateWebResourceResponse(
                    notModified ? null : stream, status, reason, headers.ToString());
            }
            catch (Exception ex)
            {
                Log.Info("构造资源响应失败：" + ex.Message);
            }
            finally
            {
                try { deferral.Complete(); } catch { }
            }
        }

        // ── 页面静态资源的内存缓存：7.7 MB 的 occt wasm 不再每次打开都从磁盘读一遍 ──
        private static readonly object AssetLock = new object();
        private static readonly Dictionary<string, byte[]> AssetStore =
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private static long _assetBytesTotal;
        private const long AssetBudget = 96L * 1024 * 1024;

        private static byte[] PeekAssetBytes(string full)
        {
            lock (AssetLock)
            {
                byte[] hit;
                return AssetStore.TryGetValue(full, out hit) ? hit : null;
            }
        }

        private static byte[] GetAssetBytes(string full)
        {
            byte[] hit = PeekAssetBytes(full);
            if (hit != null) return hit;

            byte[] bytes;
            try { bytes = File.ReadAllBytes(full); }
            catch { return null; }

            lock (AssetLock)
            {
                if (AssetStore.ContainsKey(full)) return AssetStore[full];
                if (_assetBytesTotal + bytes.Length <= AssetBudget)
                {
                    AssetStore[full] = bytes;
                    _assetBytesTotal += bytes.Length;
                }
            }
            return bytes;
        }

        /// <summary>
        /// 插件启动时在后台预热：把 WebView2Loader 先加载进来、把页面主资源读进内存，
        /// 已经用过 CAD 预览的机器还把 WebView2 环境先建好（首次打开省 50–100 ms）。
        /// 不预热浏览器内核本身时几乎不占内存，只在后台线程上读磁盘。
        /// </summary>
        internal static void WarmUp()
        {
            try
            {
                var watch = Stopwatch.StartNew();
                PreloadWebView2Loader();
                CadmpegUpdater.Probe();

                string assets = AppPaths.AssetsDir;
                if (Directory.Exists(assets))
                {
                    string[] hot =
                    {
                        "viewer.html", "three.min.js", "OrbitControls.js", "occt-import-js.js",
                        "occt-import-js.wasm", "stepWorker.js", "solidworksWorker.js", "stlWorker.js"
                    };
                    foreach (string name in hot)
                    {
                        string full = Path.Combine(assets, name);
                        if (File.Exists(full)) GetAssetBytes(full);
                    }

                    // css / js 子目录里的小文件一并读进来（几十 KB，但每次打开都要读）
                    try
                    {
                        foreach (string full in Directory.GetFiles(assets, "*.*", SearchOption.AllDirectories))
                        {
                            var fi = new FileInfo(full);
                            if (fi.Length <= 1024 * 1024) GetAssetBytes(full);
                        }
                    }
                    catch { }
                }

                if (File.Exists(AppPaths.WarmMarker))
                {
                    try { GetEnvironmentAsync(); } catch { }
                }

                Log.Info("启动预热完成（" + watch.ElapsedMilliseconds + " ms，资源常驻 "
                         + (_assetBytesTotal / (1024 * 1024)) + " MB）");
            }
            catch (Exception ex)
            {
                Log.Info("启动预热异常：" + ex.Message);
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            CancelWork();
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (!e.IsSuccess) Log.Info("页面加载未成功 status=" + e.WebErrorStatus);
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                string json = e.WebMessageAsJson ?? string.Empty;

                if (json.IndexOf("VIEWPORT_READY", StringComparison.Ordinal) >= 0)
                {
                    lock (_sync) { _jsReady = true; }
                    Log.Info("页面握手完成（VIEWPORT_READY）");
                    FlushOutbox();
                    return;
                }

                if (json.IndexOf("SAVE_SNAPSHOT", StringComparison.Ordinal) >= 0)
                {
                    HandleSavePayload(json, "png", "截图");
                    return;
                }

                if (json.IndexOf("COPY_SNAPSHOT_CLIPBOARD", StringComparison.Ordinal) >= 0)
                {
                    HandleCopyToClipboard(json);
                    return;
                }

                if (json.IndexOf("CADMPEG_UPDATE", StringComparison.Ordinal) >= 0)
                {
                    Log.Info("页面上点了 cadmpeg 版本按钮，开始检查更新");
                    StartCadmpegUpdate();
                    return;
                }

                if (json.IndexOf("EXPORT_MODEL", StringComparison.Ordinal) >= 0)
                {
                    string format = ReadStringField(json, "format");
                    HandleSavePayload(json, string.IsNullOrEmpty(format) ? "stl" : format, "模型");
                    return;
                }

                if (json.IndexOf("\"LOADED\"", StringComparison.Ordinal) >= 0)
                {
                    Log.Info("模型已渲染：" + json);
                    MarkWarm();
                    RaiseReady("模型渲染完成");
                    return;
                }

                if (json.IndexOf("\"ERROR\"", StringComparison.Ordinal) >= 0)
                {
                    Log.Info("页面报告错误：" + json);
                    RaiseReady("解析失败");
                    return;
                }

                Log.Info("其它页面消息：" + (json.Length > 600 ? json.Substring(0, 600) : json));
            }
            catch (Exception ex)
            {
                Log.Error("处理页面消息失败", ex);
            }
        }

        /// <summary>从 JSON 里取一个字符串字段（页面消息都是扁平结构，够用）。</summary>
        private static string ReadStringField(string json, string name)
        {
            int idx = json.IndexOf("\"" + name + "\"", StringComparison.Ordinal);
            if (idx < 0) return null;

            int colon = json.IndexOf(':', idx + name.Length + 2);
            if (colon < 0) return null;

            int start = json.IndexOf('"', colon);
            if (start < 0) return null;

            var sb = new StringBuilder();
            for (int i = start + 1; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '\\' && i + 1 < json.Length)
                {
                    char n = json[i + 1];
                    switch (n)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 5 < json.Length)
                            {
                                int code;
                                if (int.TryParse(json.Substring(i + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                {
                                    sb.Append((char)code);
                                    i += 4;
                                }
                            }
                            break;
                        default: sb.Append(n); break;
                    }
                    i++;
                    continue;
                }
                if (c == '"') break;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static byte[] DecodeDataUrl(string dataUrl)
        {
            if (string.IsNullOrEmpty(dataUrl)) return null;
            int comma = dataUrl.IndexOf(',');
            string payload = comma > 0 ? dataUrl.Substring(comma + 1) : dataUrl;
            return Convert.FromBase64String(payload);
        }

        private static string SafeBaseName(string desired, string fallback)
        {
            string name = string.IsNullOrWhiteSpace(desired) ? fallback : desired;
            foreach (char bad in Path.GetInvalidFileNameChars())
                name = name.Replace(bad, '_');
            return name;
        }

        /// <summary>页面把截图/模型数据回传：优先用页面给的 targetPath，否则存到「图片\NX-Creo 预览」。</summary>
        private void HandleSavePayload(string json, string fallbackExt, string label)
        {
            string file = null;
            try
            {
                string dataUrl = ReadStringField(json, "data");
                byte[] bytes = DecodeDataUrl(dataUrl);
                if (bytes == null || bytes.Length == 0)
                {
                    Log.Info(label + "数据为空，忽略");
                    return;
                }

                string targetPath = ReadStringField(json, "targetPath");
                string defaultName = ReadStringField(json, "defaultName");

                if (!string.IsNullOrWhiteSpace(targetPath))
                {
                    string dir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        file = targetPath;
                    }
                }

                if (file == null)
                {
                    string baseName = SafeBaseName(
                        Path.GetFileNameWithoutExtension(string.IsNullOrEmpty(defaultName) ? (_filePath ?? "model") : defaultName),
                        "model");
                    string ext = Path.GetExtension(string.IsNullOrEmpty(defaultName) ? string.Empty : defaultName);
                    if (string.IsNullOrEmpty(ext)) ext = "." + fallbackExt;

                    file = Path.Combine(AppPaths.SnapshotDir,
                        baseName + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ext);
                }

                string folder = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

                File.WriteAllBytes(file, bytes);
                Log.Info(label + "已保存：" + file + "（" + bytes.Length + " 字节）");
            }
            catch (Exception ex)
            {
                Log.Error("保存" + label + "失败", ex);
                return;
            }

            try { Process.Start("explorer.exe", "/select,\"" + file + "\""); } catch { }
        }

        private void HandleCopyToClipboard(string json)
        {
            try
            {
                byte[] bytes = DecodeDataUrl(ReadStringField(json, "data"));
                if (bytes == null || bytes.Length == 0) return;

                var decoder = new PngBitmapDecoder(new MemoryStream(bytes),
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource frame = decoder.Frames.Count > 0 ? decoder.Frames[0] : null;
                if (frame == null) return;

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        Clipboard.SetImage(frame);
                        Log.Info("截图已复制到剪贴板");
                    }
                    catch (Exception ex) { Log.Info("复制到剪贴板失败：" + ex.Message); }
                }));
            }
            catch (Exception ex)
            {
                Log.Error("处理剪贴板数据失败", ex);
            }
        }

        /// <summary>第一次成功出图后落一个标记，下次 QuickLook 启动时就可以预热 WebView2 环境。</summary>
        private static void MarkWarm()
        {
            try
            {
                string marker = AppPaths.WarmMarker;
                if (!File.Exists(marker)) File.WriteAllText(marker, DateTime.Now.ToString("s", CultureInfo.InvariantCulture));
            }
            catch { }
        }

        private void RaiseReady(string reason)
        {
            if (_readyRaised) return;
            _readyRaised = true;

            if (_watchdog != null)
            {
                try { _watchdog.Stop(); } catch { }
                _watchdog = null;
            }

            Log.Info("界面就绪（" + reason + "），通知宿主隐藏加载指示");
            ScheduleDebugSnap();
            EventHandler handler = Ready;
            if (handler == null) return;
            try { handler(this, EventArgs.Empty); }
            catch (Exception ex) { Log.Info("通知宿主失败：" + ex.Message); }
        }

        private void StartConversion()
        {
            string path;
            string ext;
            string label;
            string familyName;
            CadFamily family;
            lock (_sync)
            {
                if (_disposed || string.IsNullOrEmpty(_filePath)) return;
                path = _filePath;
                ext = _extension;
                label = _formatLabel;
                family = _family;
                familyName = _familyName;
            }

            CancelWork();
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            Log.Info("转换开始：" + path + " / " + label + " / 家族 " + familyName);

            Task.Run(() =>
            {
                var outcome = ConversionService.Convert(path, family, Database, token, PostStatus);

                if (token.IsCancellationRequested || _disposed) return;

                if (outcome.Ok)
                {
                    _stepPath = outcome.StepPath;
                    string url = BuildCacheUrl(outcome.StepPath);
                    string fileName = Path.GetFileName(path);

                    // 3.0.2 原版页面的入参：{action:'LOAD_URL', url, fileName}，几何由页面自己的 OCCT 解析。
                    Post("{\"action\":\"LOAD_URL\",\"url\":" + Json(url) +
                         ",\"fileName\":" + Json(fileName) + "}");

                    Log.Info("已把模型交给页面：" + url + "（" + (outcome.FromCache ? "复用转换缓存" : "本次转换") +
                             "，" + outcome.Seconds.ToString("0.00", CultureInfo.InvariantCulture) + " 秒）");
                }
                else
                {
                    Log.Info("转换失败：" + outcome.Message + " / " + outcome.Detail);
                    PostStatus("转换失败：" + outcome.Message);
                    RaiseReady("转换失败");
                }
            });
        }

        /// <summary>调试用：设置环境变量 NXCREO_SNAP=&lt;png路径&gt; 时，就绪 6 秒后截取页面。</summary>
        private void ScheduleDebugSnap()
        {
            string path = Environment.GetEnvironmentVariable("NXCREO_SNAP");
            if (string.IsNullOrEmpty(path)) return;

            var timer = new System.Windows.Threading.DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(6);
            timer.Tick += async delegate
            {
                try { timer.Stop(); } catch { }
                try
                {
                    CoreWebView2 core = _webView.CoreWebView2;
                    if (core == null) return;
                    using (FileStream fs = File.Create(path))
                    {
                        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
                    }
                    Log.Info("调试截图已保存：" + path);
                }
                catch (Exception ex) { Log.Info("调试截图失败：" + ex.Message); }
            };
            timer.Start();
        }

        /// <summary>
        /// 右下角的 cadmpeg 版本按钮。
        /// 用注入脚本挂上去，原版 Assets 一个字节都不改；点击后由宿主去 GitHub 查最新版并自动替换转换器。
        /// </summary>
        private string BuildCadmpegPillScript()
        {
            string version = CadmpegUpdater.Version ?? string.Empty;

            return @"
(function () {
  if (window.__nxcreoPillInstalled) return;
  window.__nxcreoPillInstalled = true;

  var REPO = __REPO__;
  var VER = __VER__;
  var pill = null, busy = false, resetTimer = null;

  // 版式微调：底部最下面一行从右到左排成「更新转换器 v0.7.8」→「?」→（让位后的）快捷键提示条
  // 注意：document-created 阶段 documentElement 可能还不存在，必须包 try 并且等 DOM 就绪再注入
  function installLayoutFix() {
    try {
      if (!document.body || document.getElementById('nxcreo-layout-fix')) return;
      var st = document.createElement('style');
      st.id = 'nxcreo-layout-fix';
      st.setAttribute('data-nxcreo', 'layout-fix');
      st.textContent =
        '.bottom-hud-cluster .hud-shortcuts-btn{height:21px !important;padding:0 4px !important;display:inline-flex !important;align-items:center !important;justify-content:center !important;}' +
        '.bottom-hud-cluster .hud-shortcuts-btn .hud-shortcuts-badge{width:16px !important;height:16px !important;line-height:16px !important;}' +
        '.bottom-hud-cluster{transition:transform .25s ease !important;}' +
        '#cadmpeg-ver-pill{transition:transform .25s ease, color .15s ease !important;}';
      (document.head || document.body).appendChild(st);
    } catch (e) { }
  }

  // 常态与底部信息条同色同字重（11px/400，rgb(51,65,85)），悬停/进行中只换颜色、不换底色
  function onStyle(el) { el.style.color = '#1477c8'; }
  function offStyle(el) { el.style.color = '#334155'; }
  function idleText() { return VER ? ('更新转换器 v' + VER) : '更新转换器'; }

  function ensure() {
    if (pill && document.body && document.body.contains(pill)) return pill;
    if (!document.body) return null;

    pill = document.createElement('div');
    pill.id = 'cadmpeg-ver-pill';
    pill.setAttribute('data-nxcreo', 'cadmpeg-version');
    var s = pill.style;
    s.position = 'fixed'; s.right = '16px'; s.bottom = '26px';
    s.height = '16px'; s.padding = '0';
    s.display = 'flex'; s.alignItems = 'center';
    s.borderRadius = '0';
    s.border = 'none';
    s.background = 'transparent'; s.color = '#334155';
    s.font = '400 11px/16px ""Microsoft YaHei"", ""Segoe UI"", system-ui, sans-serif';
    s.cursor = 'pointer'; s.zIndex = '2147483000'; s.userSelect = 'none';
    s.boxShadow = 'none'; s.whiteSpace = 'nowrap';
    s.transition = 'transform .25s ease, color .15s ease';
    pill.textContent = idleText();
    pill.title = '点击检查并自动更新 cadmpeg 转换器' + (REPO ? ('（' + REPO + '）') : '');

    pill.addEventListener('mouseenter', function () { if (!busy) onStyle(pill); });
    pill.addEventListener('mouseleave', function () { if (!busy) offStyle(pill); });
    pill.addEventListener('click', function (ev) {
      ev.preventDefault(); ev.stopPropagation();
      if (busy) return;
      busy = true; onStyle(pill);
      pill.textContent = '正在检查更新…';
      layoutBottomRight();
      try { window.chrome.webview.postMessage({ action: 'CADMPEG_UPDATE' }); }
      catch (e) { busy = false; offStyle(pill); pill.textContent = '无法连接宿主'; }
    });

    document.body.appendChild(pill);
    layoutBottomRight();
    window.addEventListener('resize', layoutBottomRight);
    setTimeout(layoutBottomRight, 300);
    setTimeout(layoutBottomRight, 1200);
    try {
      // 抽屉开关只是给 body 加/去 drawer-open，用 MutationObserver 跟着重排
      new MutationObserver(function () { layoutBottomRight(); }).observe(document.body, { attributes: true, attributeFilter: ['class'] });
    } catch (e) { }
    return pill;
  }

  // 底部最下面一行：右端固定「更新转换器 v0.7.8」，它左边 8px 是「?」，再往左是让位的快捷键提示条
  // 抽屉展开时整组随抽屉左移 380px（和右侧竖排浮条同一节奏）
  function layoutBottomRight() {
    try {
      if (!pill) return;
      var hints = document.getElementById('hints-bar');
      var cluster = document.getElementById('bottom-hud-cluster');
      var open = document.body.classList.contains('drawer-open');
      var shift = open ? 380 : 0;
      var RIGHT = 16, GAP = 8;

      // 1) 转换器按钮：贴右边，垂直方向与快捷键提示条同一水平中心
      pill.style.setProperty('right', RIGHT + 'px', 'important');
      pill.style.setProperty('transform', 'translateX(-' + shift + 'px)', 'important');
      if (hints && hints.offsetHeight) {
        var hr0 = hints.getBoundingClientRect();
        var cy = hr0.top + hr0.height / 2;
        pill.style.setProperty('bottom', (Math.round((window.innerHeight - cy - (pill.offsetHeight || 16) / 2) * 10) / 10) + 'px', 'important');
      }

      // 2)「?」按钮：排在转换器按钮左边，两者竖向中心对齐
      if (cluster) {
        var pw = pill.offsetWidth || 96;
        var pbot = parseFloat(pill.style.bottom) || 2;
        var ch = cluster.offsetHeight || 21;
        cluster.style.setProperty('right', (RIGHT + pw + GAP) + 'px', 'important');
        cluster.style.setProperty('bottom', (Math.round((pbot + ((pill.offsetHeight || 16) - ch) / 2) * 10) / 10) + 'px', 'important');
        cluster.style.setProperty('transform', 'translateX(-' + shift + 'px)', 'important');
      }

      // 3) 快捷键提示条：整体左移，右端给「?」让出位置（用 offset 宽度算，不受上一帧 transform 影响）
      if (hints && cluster) {
        var cw = cluster.offsetWidth || 24;
        var cLeft = window.innerWidth - (RIGHT + (pill.offsetWidth || 96) + GAP) - cw - shift;
        var W = hints.offsetWidth || 0;
        var base = open ? 190 : 0;
        var barRight = (window.innerWidth + W) / 2 - base;
        var barLeft = (window.innerWidth - W) / 2 - base;
        var need = Math.max(0, Math.round(barRight - (cLeft - 12)));
        var room = Math.max(0, Math.round(barLeft - 12));   // 别把提示条推到左边缘出界
        var k = Math.min(need, room);
        hints.style.setProperty('transform', 'translateX(calc(-50% - ' + (base + k) + 'px))', 'important');
      }
    } catch (e) { }
  }

  window.__nxcreoPillStatus = function (data) {
    if (!ensure()) return;
    var phase = data.phase || '', text = data.text || '';
    if (data.version) VER = data.version;

    if (phase === 'checking' || phase === 'downloading' || phase === 'verifying' || phase === 'busy') {
      busy = true; onStyle(pill);
      pill.textContent = text || '处理中…';
      pill.title = text || '';
      layoutBottomRight();
      return;
    }

    busy = false;
    pill.textContent = text || (phase === 'error' ? '更新失败' : idleText());
    pill.title = text || '';
    offStyle(pill);
    layoutBottomRight();
    clearTimeout(resetTimer);
    resetTimer = setTimeout(function () {
      pill.textContent = idleText();
      pill.title = '点击检查并自动更新 cadmpeg 转换器' + (REPO ? ('（' + REPO + '）') : '');
      offStyle(pill);
      layoutBottomRight();
    }, phase === 'done' ? 8000 : 4000);
  };

  try {
    window.chrome.webview.addEventListener('message', function (ev) {
      var d = ev.data;
      if (d && d.type === 'CADMPEG_UPDATE_STATUS') {
        try { window.__nxcreoPillStatus(d); } catch (e) { }
      }
    });
  } catch (e) { }

  function boot() { installLayoutFix(); ensure(); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
  else boot();
})();
"
                .Replace("__REPO__", Json(CadmpegUpdater.RepoUrl))
                .Replace("__VER__", Json(version));
        }

        private void StartCadmpegUpdate()
        {
            if (CadmpegUpdater.IsBusy)
            {
                SendPillStatus("busy", "正在更新，请稍候…", 0);
                return;
            }

            Task.Run(delegate
            {
                CadmpegUpdater.Update(delegate(string phase, string text, int percent)
                {
                    SendPillStatus(phase, text, percent);
                });
            });
        }

        private void SendPillStatus(string phase, string text, int percent)
        {
            var sb = new StringBuilder(192);
            sb.Append("{\"type\":\"CADMPEG_UPDATE_STATUS\",\"phase\":").Append(Json(phase));
            sb.Append(",\"text\":").Append(Json(text));
            sb.Append(",\"percent\":").Append(percent.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"version\":").Append(Json(CadmpegUpdater.Version ?? string.Empty));
            sb.Append('}');
            Post(sb.ToString());
        }

        private void PostStatus(string text)
        {
            Log.Info("[状态] " + text);
        }

        private string BuildCacheUrl(string stepPath)
        {
            string root = AppPaths.CacheDir;
            string relative = stepPath;
            if (relative.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                relative = relative.Substring(root.Length);

            relative = relative.Replace('\\', '/').TrimStart('/');
            string[] segments = relative.Split('/');
            for (int i = 0; i < segments.Length; i++)
                segments[i] = Uri.EscapeDataString(segments[i]);

            return CacheUrlPrefix + string.Join("/", segments);
        }

        /// <summary>
        /// 发消息给页面。页面还没握手时先排队，握手后由 FlushOutbox 按原顺序补发，
        /// 这样「转换比页面启动快」的情况下结果不会丢。
        /// </summary>
        private void Post(string json)
        {
            if (_disposed) return;

            lock (_sync)
            {
                if (!_canPost)
                {
                    _outbox.Enqueue(json);
                    return;
                }
            }

            PostNow(json);
        }

        private void FlushOutbox()
        {
            string[] pending;
            lock (_sync)
            {
                _canPost = true;
                if (_outbox.Count == 0) return;
                pending = _outbox.ToArray();
                _outbox.Clear();
            }

            Log.Info("补发排队消息 " + pending.Length + " 条");
            for (int i = 0; i < pending.Length; i++) PostNow(pending[i]);
        }

        private void PostNow(string json)
        {
            if (_disposed) return;

            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        CoreWebView2 core = _webView.CoreWebView2;
                        if (core != null) core.PostWebMessageAsJson(json);
                    }
                    catch (Exception ex)
                    {
                        Log.Info("页面消息发送失败（可能已关闭）：" + ex.Message);
                    }
                }));
            }
            catch (Exception ex)
            {
                Log.Info("页面消息入队失败（预览窗口可能已关闭）：" + ex.Message);
            }
        }

        private static string Json(string value)
        {
            if (value == null) value = string.Empty;
            var sb = new StringBuilder(value.Length + 16);
            sb.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static bool _loaderLoaded;

        private static void PreloadWebView2Loader()
        {
            if (_loaderLoaded) return;
            _loaderLoaded = true;
            try
            {
                string candidate = Path.Combine(AppPaths.WebView2LoaderNativeDir, "WebView2Loader.dll");
                if (File.Exists(candidate))
                {
                    IntPtr handle = LoadLibraryW(candidate);
                    Log.Info("WebView2Loader 预加载 " + (handle != IntPtr.Zero ? "成功" : "失败") + "：" + candidate);
                }
            }
            catch (Exception ex)
            {
                Log.Info("WebView2Loader 预加载异常：" + ex.Message);
            }
        }

        private void ShowFatal(string title, string detail)
        {
            RaiseReady("错误提示");

            Dispatcher.BeginInvoke(new Action(() =>
            {
                var panel = new StackPanel { Margin = new Thickness(28), VerticalAlignment = VerticalAlignment.Center };
                panel.Children.Add(new TextBlock
                {
                    Text = title,
                    Foreground = new SolidColorBrush(Color.FromRgb(200, 60, 60)),
                    FontSize = 18,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 10)
                });
                panel.Children.Add(new TextBlock
                {
                    Text = detail ?? string.Empty,
                    Foreground = new SolidColorBrush(Color.FromRgb(90, 95, 105)),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13
                });
                Content = panel;
            }));
        }

        private void CancelWork()
        {
            try
            {
                CancellationTokenSource cts = _cts;
                if (cts != null)
                {
                    cts.Cancel();
                    cts.Dispose();
                }
            }
            catch { }
            _cts = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            CancelWork();

            try
            {
                if (_webView.CoreWebView2 != null)
                {
                    try { _webView.CoreWebView2.WebMessageReceived -= OnWebMessageReceived; } catch { }
                    try { _webView.CoreWebView2.NavigationCompleted -= OnNavigationCompleted; } catch { }
                }
                _webView.Dispose();
            }
            catch (Exception ex)
            {
                Log.Info("释放 WebView2 异常：" + ex.Message);
            }

            try
            {
                if (_db != null) _db.Dispose();
            }
            catch { }
        }
    }
}
