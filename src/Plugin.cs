using System;
using System.IO;
using System.Windows;
using QuickLook.Common.Plugin;

namespace QuickLook.Plugin.NxCreoViewer
{
    /// <summary>
    /// QuickLook 预览插件入口：只负责西门子 NX 与 PTC Creo 的原生文件（.prt / .asm / 版本号写法）。
    /// STEP、IGES、SLDPRT、STL 等格式仍然交给原版 QuickLook.Plugin.StepViewer，
    /// 两个插件各管一段，互不抢文件。
    /// </summary>
    public class Plugin : IViewer
    {
        private ViewerControl _control;
        private ContextObject _context;

        /// <summary>
        /// 高于常见查看器的 0：本插件格式范围很窄（只有 NX/Creo），
        /// 让 .prt/.asm 稳定落到这里，不被泛用型插件抢走。
        /// </summary>
        public int Priority
        {
            get { return 20; }
        }

        public void Init()
        {
            Log.Info("NX / Creo 原生预览插件启动；接管 " + FormatCatalog.SupportedCount
                     + " 个后缀（cadmpeg 能读的原生 CAD，StepViewer 那批一律让开）："
                     + FormatCatalog.SupportedList());

            // 后台预热：加载 WebView2Loader、把页面主资源读进内存，
            // 用过 CAD 预览的机器顺带把 WebView2 环境先建好，首次打开更快。
            // 延迟 600 ms 再动手，避免和 QuickLook 自身的启动抢 CPU / 磁盘。
            try
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try { System.Threading.Thread.Sleep(600); } catch { }
                    ViewerControl.WarmUp();
                });
            }
            catch (Exception ex)
            {
                Log.Info("启动预热排队失败：" + ex.Message);
            }
        }

        public bool CanHandle(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || Directory.Exists(path))
                return false;

            return FormatCatalog.IsSupported(path);
        }

        public void Prepare(string path, ContextObject context)
        {
            context.PreferredSize = new Size(1240, 860);
            context.CanResize = true;
            // QuickLook 4.x：IsBusy=true 时内容层被隐藏、只显示转圈，界面就绪后再放开。
            context.IsBusy = true;
            _context = context;
        }

        public void View(string path, ContextObject context)
        {
            Cleanup();

            _context = context;

            var control = new ViewerControl();
            _control = control;
            control.Ready += OnViewerReady;

            context.Title = Path.GetFileName(path);
            context.ViewerContent = control;
            control.Load(path);
        }

        private void OnViewerReady(object sender, EventArgs e)
        {
            ContextObject context = _context;
            if (context == null) return;

            try
            {
                if (context.Source is System.Windows.Threading.DispatcherObject)
                {
                    ((System.Windows.Threading.DispatcherObject)context.Source).Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { context.IsBusy = false; } catch { }
                    }));
                }
                else
                {
                    context.IsBusy = false;
                }
            }
            catch (Exception ex)
            {
                Log.Info("清除加载状态失败：" + ex.Message);
            }
        }

        public void Cleanup()
        {
            ViewerControl control = _control;
            _control = null;
            if (control != null)
            {
                try { control.Ready -= OnViewerReady; } catch { }
                try { control.Dispose(); } catch { }
            }
            _context = null;
        }
    }
}
