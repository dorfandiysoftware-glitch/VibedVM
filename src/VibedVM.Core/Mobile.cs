// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;

namespace VibedVM.Core
{
    public enum ImageKind { Unknown, Iso, AndroidBoot, AndroidSparse, Ipsw }

    public static class MobileImages
    {
        public static ImageKind Classify(string path)
        {
            try
            {
                var ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
                if (ext == ".iso") return ImageKind.Iso;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var b = new byte[8]; int n = f.Read(b, 0, 8);
                    if (n >= 8 && Encoding.ASCII.GetString(b) == "ANDROID!") return ImageKind.AndroidBoot;
                    if (n >= 4 && b[0] == 0x3A && b[1] == 0xFF && b[2] == 0x26 && b[3] == 0xED) return ImageKind.AndroidSparse;
                    if (ext == ".ipsw" && n >= 4 && b[0] == (byte)'P' && b[1] == (byte)'K') return ImageKind.Ipsw;
                }
            }
            catch { }
            return ImageKind.Unknown;
        }
    }

    /// <summary>Заголовок Android boot.img (версії 0–4): ядро, ramdisk, командний рядок.</summary>
    public sealed class AndroidBootImage
    {
        public int HeaderVersion;
        public uint PageSize, KernelSize, RamdiskSize;
        public long KernelOffset, RamdiskOffset;
        public string Cmdline;

        static uint U32(byte[] b, int o) { return BitConverter.ToUInt32(b, o); }
        static long Align(long v, long a) { return (v + a - 1) / a * a; }

        static string CStr(byte[] b, int o, int max)
        {
            int n = 0; while (n < max && o + n < b.Length && b[o + n] != 0) n++;
            return Encoding.ASCII.GetString(b, o, n);
        }

        public static AndroidBootImage Parse(Stream s)
        {
            var h = new byte[2048];
            s.Position = 0;
            int got = 0; while (got < h.Length) { int n = s.Read(h, got, h.Length - got); if (n <= 0) break; got += n; }
            if (got < 1648 || Encoding.ASCII.GetString(h, 0, 8) != "ANDROID!") return null;
            var r = new AndroidBootImage();
            r.HeaderVersion = (int)U32(h, 40);
            if (r.HeaderVersion > 4) return null;
            r.KernelSize = U32(h, 8);
            if (r.HeaderVersion >= 3)
            {
                r.RamdiskSize = U32(h, 12); r.PageSize = 4096;
                r.Cmdline = CStr(h, 44, 1536);
            }
            else
            {
                r.RamdiskSize = U32(h, 16); r.PageSize = U32(h, 36);
                r.Cmdline = (CStr(h, 64, 512) + " " + CStr(h, 608, 1024)).Trim();
            }
            if (r.PageSize < 2048 || r.PageSize > 65536 || (r.PageSize & (r.PageSize - 1)) != 0) return null;
            r.KernelOffset = r.PageSize;
            r.RamdiskOffset = r.PageSize + Align(r.KernelSize, r.PageSize);
            if (r.KernelOffset + r.KernelSize > s.Length || r.RamdiskOffset + r.RamdiskSize > s.Length) return null;
            return r;
        }

        /// <summary>Тип ядра за першими 64+ байтами: arm64 | gzip | zimage | mtk-zimage | mtk-arm64 | mtk-other | other.</summary>
        public static string KernelKind(byte[] b)
        {
            Func<byte[], int, string> inner = (x, o) =>
            {
                if (x.Length >= o + 60 && x[o + 56] == 'A' && x[o + 57] == 'R' && x[o + 58] == 'M' && x[o + 59] == 0x64) return "arm64";
                if (x.Length >= o + 2 && x[o] == 0x1F && x[o + 1] == 0x8B) return "gzip";
                if (x.Length >= o + 40 && x[o + 36] == 0x18 && x[o + 37] == 0x28 && x[o + 38] == 0x6F && x[o + 39] == 0x01) return "zimage";
                return "other";
            };
            if (b.Length >= 4 && b[0] == 0x88 && b[1] == 0x16 && b[2] == 0x88 && b[3] == 0x58) return "mtk-" + (b.Length >= 512 + 64 ? inner(b, 512) : "other");
            return inner(b, 0);
        }

        static void Copy(Stream s, long off, long len, string dest)
        {
            s.Position = off;
            using (var o = File.Create(dest))
            {
                var buf = new byte[81920]; long left = len;
                while (left > 0) { int n = s.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n <= 0) break; o.Write(buf, 0, n); left -= n; }
            }
        }

        /// <summary>Витягує kernel та (якщо є) ramdisk у каталог. Повертає тип ядра: arm64 | gzip | other.</summary>
        public string Extract(Stream s, string outDir, out string kernelPath, out string ramdiskPath)
        {
            Directory.CreateDirectory(outDir);
            kernelPath = Path.Combine(outDir, "kernel");
            Copy(s, KernelOffset, KernelSize, kernelPath);
            ramdiskPath = null;
            if (RamdiskSize > 0) { ramdiskPath = Path.Combine(outDir, "ramdisk"); Copy(s, RamdiskOffset, RamdiskSize, ramdiskPath); }
            var b = new byte[640];
            using (var f = File.OpenRead(kernelPath)) f.Read(b, 0, b.Length);
            return KernelKind(b);
        }
    }
}
