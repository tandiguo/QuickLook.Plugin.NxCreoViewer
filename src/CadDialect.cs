using System;
using System.IO;
using System.Text;

namespace QuickLook.Plugin.NxCreoViewer
{
    internal enum CadFamily
    {
        Unknown = 0,
        Nx = 1,
        Creo = 2,
        CreoView = 3,
        EDrawings = 4
    }

    /// <summary>
    /// NX 与 Creo 都用 .prt，只能靠文件头区分，这里做一次极轻量的嗅探（只读文件头几 KB，毫秒级）：
    ///
    ///   NX   ：容器是 CFB（魔数 D0 CF 11 E0）或 SPLMSSTR 结构，内含 Parasolid 分区；
    ///   Creo ：Granite/PSB 容器，文本段以 #UGC:1 / #UGC:2 开头。
    ///
    /// 判定不出时返回 Unknown，界面显示“NX / Creo”，不影响 cadmpeg 自己再识别一次。
    /// </summary>
    internal static class CadDialect
    {
        private const int HeadBytes = 256 * 1024;

        public static CadFamily Detect(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    return CadFamily.Unknown;

                byte[] head = ReadHead(path, HeadBytes);
                if (head == null || head.Length < 16)
                    return CadFamily.Unknown;

                // Creo View 包（.pvz）：ZIP 容器，里面是 PVS/PVZ 视图数据，cadmpeg 按 L3 处理
                string ext = FormatCatalog.GetLastExtension(path);
                if (string.Equals(ext, "pvz", StringComparison.OrdinalIgnoreCase))
                    return CadFamily.CreoView;

                // SolidWorks eDrawings 包（.easm / .eprt）：ZIP 容器，eModel 里是 HOOPS HSF 网格
                if (string.Equals(ext, "easm", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, "eprt", StringComparison.OrdinalIgnoreCase))
                    return CadFamily.EDrawings;

                // CFB 复合文档（NX 旧版容器）
                if (head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0)
                    return CadFamily.Nx;

                string ascii = ToAscii(head);

                // Creo 的文本头
                if (ascii.IndexOf("#UGC:", StringComparison.Ordinal) >= 0)
                    return CadFamily.Creo;

                // NX 的 SPLMSSTR 结构名
                if (ascii.IndexOf("SPLMSSTR", StringComparison.Ordinal) >= 0)
                    return CadFamily.Nx;

                return CadFamily.Unknown;
            }
            catch
            {
                return CadFamily.Unknown;
            }
        }

        private static byte[] ReadHead(string path, int count)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int length = (int)Math.Min(count, stream.Length);
                if (length <= 0) return null;
                byte[] buffer = new byte[length];
                int read = 0;
                while (read < length)
                {
                    int n = stream.Read(buffer, read, length - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read < length)
                {
                    byte[] trimmed = new byte[read];
                    Array.Copy(buffer, trimmed, read);
                    return trimmed;
                }
                return buffer;
            }
        }

        private static string ToAscii(byte[] data)
        {
            var sb = new StringBuilder(data.Length);
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                sb.Append(b >= 32 && b < 127 ? (char)b : '\0');
            }
            return sb.ToString();
        }

        /// <summary>
        /// 其它原生 CAD 后缀 → 顶栏中文产品名。cadmpeg 对它们走自动嗅探，不需要我们再猜方言。
        /// </summary>
        private static string OtherProductLabel(string ext, bool assembly)
        {
            switch (ext)
            {
                case "catpart": return "CATIA · 零件";
                case "par": return "SolidEdge · 零件";
                case "psm": return "SolidEdge · 钣金件";
                case "ics": return "IronCAD · 零件";
                case "3dm": return "Rhino · 模型";
                case "sat":
                case "sab":
                case "smt":
                case "smb": return "ACIS 实体";
                case "x_b":
                case "x_t": return "Parasolid 实体";
                case "ipt": return "Inventor · 零件";
                case "iam": return "Inventor · 装配";
                case "f3d":
                case "f3z": return "Fusion 360 · 设计";
                case "fcstd": return "FreeCAD · 文档";
                case "sc":
                case "solidcraft": return "Solidcraft · 零件";
                case "ad_prt": return "Alibre · 零件";
                case "ad_asm": return "Alibre · 装配";
                case "usd":
                case "usda": return "USD · 场景";
                case "usdc": return "USD · 二进制场景";
                case "usdz": return "USDZ · 压缩场景";
                case "cadir": return "CADIR · 中性模型";
                default: return null;
            }
        }

        /// <summary>顶栏显示的产品名。</summary>
        public static string ProductLabel(CadFamily family, string path)
        {
            bool assembly = IsAssembly(path);

            string other = OtherProductLabel(FormatCatalog.GetLastExtension(path), assembly);
            if (other != null) return other;

            switch (family)
            {
                case CadFamily.Nx:
                    return assembly ? "Siemens NX · 装配" : "Siemens NX · 零件";
                case CadFamily.Creo:
                    return assembly ? "PTC Creo · 装配" : "PTC Creo · 零件";
                case CadFamily.CreoView:
                    return "PTC Creo View · 视图包";
                case CadFamily.EDrawings:
                    return assembly ? "eDrawings · 装配" : "eDrawings · 零件";
                default:
                    return assembly ? "NX / Creo · 装配" : "NX / Creo · 零件";
            }
        }

        public static bool IsAssembly(string path)
        {
            string ext = FormatCatalog.GetLastExtension(path);
            if (string.Equals(ext, "asm", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(ext, "easm", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(ext, "iam", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(ext, "ad_asm", StringComparison.OrdinalIgnoreCase)) return true;
            string second = FormatCatalog.GetSecondLastExtension(path);
            return string.Equals(second, "asm", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>转换失败时给出的针对性说明（跟着方言走，不写套话）。</summary>
        public static string FailureHint(CadFamily family, bool assembly)
        {
            if (family == CadFamily.Creo && assembly)
            {
                return "cadmpeg 目前对 Creo 装配只会读出结构（子件引用），不会展开子零件的实体，所以这里没有可显示的几何。"
                     + "可以改为预览同目录下的零件 .prt，或在 Creo 里另存为 STP 后再看（STP 由原版 StepViewer 插件负责）。";
            }
            if (family == CadFamily.Creo)
            {
                return "cadmpeg 对 Creo 零件的几何支持还在完善中：能读出版本、结构和部分扫描/旋转实体，但曲面类特征可能缺失。"
                     + "如果这里显示空白，说明该零件用到了 cadmpeg 还没覆盖的特征族；可在 Creo 里另存为 STP 后用原版 StepViewer 插件查看。";
            }
            if (family == CadFamily.Nx)
            {
                return "NX 文件通常能直接解码成实体。出现空白一般是：文件由其它系统伪造成 .prt 后缀、文件被加密/压缩，或该零件只有曲面片没有实体。";
            }
            if (family == CadFamily.CreoView)
            {
                return "Creo View 包（.pvz）由 cadmpeg 按 L3 解码，正常情况下能出完整体积模型。若这里空白，通常是 .pvz 由较新的 Creo View 版本写出、"
                     + "或只保存了图纸/标注而没有三维几何；可在 Creo View 里另存为 PVZ/STP 后再试。";
            }
            if (family == CadFamily.EDrawings)
            {
                return "eDrawings 包（.easm / .eprt）里只有显示用的三角网格（HOOPS HSF），cadmpeg 按 L2 把网格重建成平面片体，"
                     + "所以看到的是棱面化模型，曲面不会被还原成精确圆柱/球面，测量值只能当参考。空白一般是包内只有图纸页、或 HSF 版本不在已支持范围（18.00 / 19.00 / 19.10）。";
            }
            return "cadmpeg 能识别这个后缀，但没能从里面取出可显示的几何。常见原因：文件被其它系统改过后缀、内容被加密/压缩，"
                 + "或这份文件只存了图纸/装配结构而没有实体。可在原软件里另存为 STP 后用 StepViewer 插件再看。";
        }

        public static string EmptyGeometryHint(CadFamily family, bool assembly)
        {
            return FailureHint(family, assembly);
        }
    }
}
