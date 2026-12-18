using System;
using System.IO;

namespace QuickLook.Plugin.NxCreoViewer
{
    /// <summary>
    /// 本插件完全独立的目录约定：缓存、数据库、日志、WebView2 配置都不与
    /// QuickLook.Plugin.StepViewer（以及其它 CAD 插件）共用，卸载时删目录即可清干净。
    /// </summary>
    internal static class AppPaths
    {
        private const string DataFolderName = "QuickLook.Plugin.NxCreoViewer";
        private static readonly object Sync = new object();

        private static string _dataRoot;
        private static string _cacheDir;
        private static string _logDir;
        private static string _webView2Dir;
        private static string _shotDir;

        public static string PluginDir
        {
            get { return Path.GetDirectoryName(typeof(AppPaths).Assembly.Location); }
        }

        public static string AssetsDir
        {
            get { return Path.Combine(PluginDir, "Assets"); }
        }

        public static string ToolsDir
        {
            get { return Path.Combine(PluginDir, "tools"); }
        }

        public static string CadmpegExe
        {
            get { return Path.Combine(ToolsDir, "cadmpeg.exe"); }
        }

        public static string WebView2LoaderNativeDir
        {
            get
            {
                string arch = Environment.Is64BitProcess ? "win-x64" : "win-x86";
                return Path.Combine(PluginDir, "runtimes", arch, "native");
            }
        }

        /// <summary>%LOCALAPPDATA%\QuickLook.Plugin.NxCreoViewer</summary>
        public static string DataRoot
        {
            get
            {
                lock (Sync)
                {
                    if (_dataRoot == null)
                    {
                        string p = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            DataFolderName);
                        Directory.CreateDirectory(p);
                        _dataRoot = p;
                    }
                    return _dataRoot;
                }
            }
        }

        public static string CacheDir
        {
            get
            {
                lock (Sync)
                {
                    if (_cacheDir == null)
                    {
                        string p = Path.Combine(DataRoot, "ConvertedCache");
                        Directory.CreateDirectory(p);
                        _cacheDir = p;
                    }
                    return _cacheDir;
                }
            }
        }

        public static string LogDir
        {
            get
            {
                lock (Sync)
                {
                    if (_logDir == null)
                    {
                        string p = Path.Combine(DataRoot, "Logs");
                        Directory.CreateDirectory(p);
                        _logDir = p;
                    }
                    return _logDir;
                }
            }
        }

        public static string WebView2UserDataDir
        {
            get
            {
                lock (Sync)
                {
                    if (_webView2Dir == null)
                    {
                        string p = Path.Combine(DataRoot, "WebView2Profile");
                        Directory.CreateDirectory(p);
                        _webView2Dir = p;
                    }
                    return _webView2Dir;
                }
            }
        }

        /// <summary>截图默认落盘位置：%USERPROFILE%\Pictures\NX-Creo 预览。</summary>
        public static string SnapshotDir
        {
            get
            {
                lock (Sync)
                {
                    if (_shotDir == null)
                    {
                        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                        if (string.IsNullOrEmpty(pictures))
                            pictures = DataRoot;
                        string p = Path.Combine(pictures, "NX-Creo 预览");
                        Directory.CreateDirectory(p);
                        _shotDir = p;
                    }
                    return _shotDir;
                }
            }
        }

        public static string DatabasePath
        {
            get { return Path.Combine(DataRoot, "cache.db"); }
        }

        /// <summary>「这台机器用过 CAD 预览」的标记：存在才在启动时预热 WebView2 环境。</summary>
        public static string WarmMarker
        {
            get { return Path.Combine(DataRoot, "warm.ok"); }
        }

        public static string LogFilePath
        {
            get { return Path.Combine(LogDir, "nxcreo-viewer.log"); }
        }
    }
}

