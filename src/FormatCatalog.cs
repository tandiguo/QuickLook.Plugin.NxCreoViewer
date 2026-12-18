using System;
using System.IO;
using System.Text;

namespace QuickLook.Plugin.NxCreoViewer
{
    /// <summary>
    /// 本插件的格式范围：cadmpeg 能读的原生 CAD 格式全部接管，只让开原版 StepViewer 自己就能看的格式。
    ///
    /// 刻意不接管的格式（原版 QuickLook.Plugin.StepViewer 已经能看，接了就会抢文件）：
    ///   .step .stp .p21 .iges .igs .brep .sldprt .sldasm .stl .3mf .obj .ply .glb .gltf
    /// 另外故意不接管 .json：cadmpeg 的 cadir 方言虽然也认 json，但那会把系统里所有 JSON 文件都抢过来。
    ///
    /// 支持两种命名：
    ///   1) 常规名：part.prt、asm.asm
    ///   2) Creo 的版本号命名：part.prt.1 … part.prt.9、asm.asm.1（Creo 保存时会自动加序号）
    /// 另外兼容把 Creo 文件手工改名成 .creo 的习惯用法。
    /// </summary>
    internal static class FormatCatalog
    {
        /// <summary>StepViewer 原生支持的扩展名，本插件一律让行（双保险）。</summary>
        private static readonly string[] StepViewerExtensions = new string[]
        {
            ".step", ".stp", ".p21", ".iges", ".igs", ".brep",
            ".sldprt", ".sldasm",
            ".stl", ".3mf", ".obj", ".ply", ".glb", ".gltf"
        };

        /// <summary>
        /// 本插件接管的全部后缀。原则：只要 StepViewer 不认识、cadmpeg 能读，就收进来。
        /// （.sldprt/.sldasm 属于 StepViewer，故意不收；.json 也不收，太宽）
        /// </summary>
        private static readonly string[] NativeExtensions = new string[]
        {
            // Siemens NX / PTC Creo 原生（两者都用 .prt，靠文件头区分）
            ".prt", ".asm", ".creo",
            // PTC Creo View 视图包（cadmpeg 按 L3 解码）
            ".pvz",
            // SolidWorks eDrawings 包（cadmpeg 按 L2 从 HOOPS HSF 网格重建）
            ".easm", ".eprt",
            // 其它 cadmpeg 能读的原生 CAD
            ".catpart",                                   // CATIA 零件
            ".par", ".psm",                               // SolidEdge 零件 / 钣金
            ".ics",                                       // IronCAD
            ".3dm",                                       // Rhino
            ".sat", ".sab", ".smt", ".smb",               // ACIS 实体
            ".x_b", ".x_t",                               // Parasolid
            ".ipt", ".iam",                               // Inventor 零件 / 装配
            ".f3d", ".f3z",                               // Fusion 360
            ".fcstd",                                     // FreeCAD
            ".sc", ".solidcraft",                         // Solidcraft
            ".ad_prt", ".ad_asm",                         // Alibre Design 零件 / 装配
            ".usd", ".usda", ".usdc", ".usdz",            // USD / USDZ 场景
            ".cadir"                                      // cadmpeg 自己的 CADIR JSON（只认 .cadir，不认 .json）
        };

        /// <summary>返回不含点的末段扩展名，全部小写。</summary>
        public static string GetLastExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            try
            {
                string ext = Path.GetExtension(path);
                return string.IsNullOrEmpty(ext) ? string.Empty : ext.TrimStart('.').ToLowerInvariant();
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>倒二段扩展名，用于识别 part.prt.3 这种 Creo 版本号写法。</summary>
        public static string GetSecondLastExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            try
            {
                string name = Path.GetFileName(path);
                int last = name.LastIndexOf('.');
                if (last <= 0) return string.Empty;
                string head = name.Substring(0, last);
                int prev = head.LastIndexOf('.');
                if (prev < 0) return string.Empty;
                return head.Substring(prev + 1).ToLowerInvariant();
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool IsAllDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.Length > 4) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            return true;
        }

        private static bool Contains(string[] list, string value)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>这个路径是否属于本插件负责的 NX / Creo 原生文件。</summary>
        public static bool IsSupported(string path)
        {
            string ext = GetLastExtension(path);
            if (ext.Length == 0) return false;

            // 双保险：StepViewer 能看的格式永远不接管
            if (Contains(StepViewerExtensions, "." + ext)) return false;

            if (Contains(NativeExtensions, "." + ext)) return true;

            // Creo 版本号：xxx.prt.1 / xxx.asm.12
            if (IsAllDigits(ext))
            {
                string second = GetSecondLastExtension(path);
                if (string.Equals(second, "prt", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(second, "asm", StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>用于日志/统计的扩展名。</summary>
        public static string Describe(string path)
        {
            string ext = GetLastExtension(path);
            if (IsAllDigits(ext))
            {
                string second = GetSecondLastExtension(path);
                if (second.Length > 0) return "." + second + "." + ext;
            }
            return ext.Length == 0 ? "(无扩展名)" : "." + ext;
        }

        /// <summary>接管的后缀数量（含 Creo 版本号写法的两类）。</summary>
        public static int SupportedCount
        {
            get { return NativeExtensions.Length; }
        }

        /// <summary>接管的后缀清单，启动时打一次日志用。</summary>
        public static string SupportedList()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < NativeExtensions.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(NativeExtensions[i]);
            }
            return sb.ToString();
        }
    }
}
