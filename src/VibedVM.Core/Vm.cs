// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace VibedVM.Core
{
    public sealed class OsPreset
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public int RamMb { get; set; }
        public int DiskGb { get; set; }
        public int Cpus { get; set; }
        public bool Uefi { get; set; }
        public bool Tpm { get; set; }
        public string Note { get; set; }
    }

    public static class Presets
    {
        public static readonly OsPreset Win11 = new OsPreset { Id = "win11", Name = "Windows 11", RamMb = 4096, DiskGb = 64, Cpus = 2, Uefi = true, Tpm = true, Note = "Потрібні UEFI і TPM 2.0." };
        public static readonly OsPreset Win10 = new OsPreset { Id = "win10", Name = "Windows 10", RamMb = 4096, DiskGb = 50, Cpus = 2 };
        public static readonly OsPreset Win8 = new OsPreset { Id = "win8", Name = "Windows 8/8.1", RamMb = 2048, DiskGb = 40, Cpus = 2 };
        public static readonly OsPreset Win7 = new OsPreset { Id = "win7", Name = "Windows 7", RamMb = 2048, DiskGb = 30, Cpus = 2 };
        public static readonly OsPreset WinXp = new OsPreset { Id = "winxp", Name = "Windows XP", RamMb = 512, DiskGb = 10, Cpus = 1 };
        public static readonly OsPreset Linux = new OsPreset { Id = "linux", Name = "Linux", RamMb = 2048, DiskGb = 25, Cpus = 2 };
        public static readonly OsPreset Bsd = new OsPreset { Id = "bsd", Name = "BSD", RamMb = 2048, DiskGb = 20, Cpus = 2 };
        public static readonly OsPreset Illumos = new OsPreset { Id = "illumos", Name = "illumos / Solaris", RamMb = 4096, DiskGb = 30, Cpus = 2 };
        public static readonly OsPreset Haiku = new OsPreset { Id = "haiku", Name = "Haiku / BeOS", RamMb = 2048, DiskGb = 16, Cpus = 2 };
        public static readonly OsPreset ReactOs = new OsPreset { Id = "reactos", Name = "ReactOS", RamMb = 1024, DiskGb = 10, Cpus = 1 };
        public static readonly OsPreset Dos = new OsPreset { Id = "dos", Name = "DOS / KolibriOS", RamMb = 128, DiskGb = 1, Cpus = 1 };
        public static readonly OsPreset TempleOs = new OsPreset { Id = "templeos", Name = "TempleOS", RamMb = 512, DiskGb = 2, Cpus = 1 };
        public static readonly OsPreset Ios = new OsPreset { Id = "ios", Name = "iOS / iPadOS (ARM)", RamMb = 1024, DiskGb = 8, Cpus = 1, Note = "iOS 1–7 не запускається в стандартному QEMU. VibedVM відкриває окремий емулятор LightTouch/Un1box (форк QEMU) — вкажи його у налаштуваннях ВМ." };
        public static readonly OsPreset Android = new OsPreset { Id = "android", Name = "Android-x86 / Bliss", RamMb = 4096, DiskGb = 16, Cpus = 2 };
        public static readonly OsPreset MacOs = new OsPreset { Id = "macos", Name = "macOS (експериментально)", RamMb = 4096, DiskGb = 80, Cpus = 2, Uefi = true };
        public static readonly OsPreset Generic = new OsPreset { Id = "generic", Name = "Загальний", RamMb = 2048, DiskGb = 20, Cpus = 2 };

        public static readonly OsPreset[] All =
        {
            Win11, Win10, Win8, Win7, WinXp, Linux, Bsd, Illumos, Haiku, ReactOs, Dos, TempleOs, Android, Ios, MacOs, Generic
        };

        static readonly string[] LinuxWords =
        {
            "ubuntu", "mint", "debian", "fedora", "arch", "manjaro", "opensuse", "suse", "kali", "pop_os", "pop-os", "rocky", "almalinux", "centos",
            "rhel", "endeavour", "garuda", "gentoo", "nixos", "void", "alpine", "slackware", "zorin", "elementary", "deepin", "tails", "puppy",
            "nobara", "cachyos", "artix", "mx-", "knoppix", "linux", "parrot", "proxmox", "qubes", "mageia", "tinycore", "batocera", "kaos", "solus"
        };

        /// <summary>Підбирає пресет за назвою файлу та міткою тома ISO. matched=false — не впізнано (повертається Generic).</summary>
        public static OsPreset Detect(string fileName, string volumeLabel, out bool matched)
        {
            matched = true;
            string t = ((fileName ?? "") + " " + (volumeLabel ?? "")).ToLowerInvariant();
            Func<string[], bool> has = ws => { foreach (var w in ws) if (t.Contains(w)) return true; return false; };
            if (has(new[] { "windows 11", "windows_11", "windows11", "win11", "win_11", "win 11" })) return Win11;
            if (has(new[] { "windows 10", "windows_10", "windows10", "win10", "win_10", "win 10" })) return Win10;
            if (has(new[] { "windows 8", "windows_8", "win8", "win_8" })) return Win8;
            if (has(new[] { "windows 7", "windows_7", "win7", "win_7" })) return Win7;
            if (has(new[] { "windows xp", "windows_xp", "winxp", "win_xp" })) return WinXp;
            var lab = (volumeLabel ?? "").ToLowerInvariant();
            if (lab.StartsWith("cccoma") || lab.StartsWith("ccsa") || lab.StartsWith("cpba") || lab.StartsWith("ccsn") || lab.StartsWith("cena") || lab.StartsWith("ccba"))
                return Win11;
            if (has(new[] { "freebsd", "openbsd", "netbsd", "dragonfly", "nomadbsd" })) return Bsd;
            if (has(new[] { "openindiana", "omnios", "illumos", "solaris" })) return Illumos;
            if (has(new[] { "haiku", "beos" })) return Haiku;
            if (has(new[] { "reactos" })) return ReactOs;
            if (has(new[] { "templeos" })) return TempleOs;
            if (has(new[] { "freedos", "msdos", "kolibri" })) return Dos;
            if (has(new[] { ".ipsw", "iphone", "ipados", "ipod" })) return Ios;
            if (has(new[] { "android", "bliss", "aluminium", "boot.img", "vendor_boot", "recovery.img", "super.img" })) return Android;
            if (has(new[] { "macos", "osx", "hackintosh" })) return MacOs;
            if (has(LinuxWords)) return Linux;
            matched = false;
            return Generic;
        }
    }

    public struct BootModes
    {
        public bool Known, Bios, Efi;
    }

    public static class IsoProbe
    {
        /// <summary>Читає El Torito: чи є в образі завантаження BIOS і/або UEFI.</summary>
        public static BootModes ReadBootModes(Stream s)
        {
            var r = new BootModes();
            try
            {
                if (s.Length < 0x8800 + 2048) return r;
                var d = new byte[2048];
                s.Position = 0x8800; if (Fill(s, d) < 2048) return r;
                if (d[0] != 0 || d[1] != (byte)'C' || d[2] != (byte)'D' || d[3] != (byte)'0' || d[4] != (byte)'0' || d[5] != (byte)'1') return r;
                var sig = System.Text.Encoding.ASCII.GetString(d, 7, 23);
                if (!sig.StartsWith("EL TORITO SPECIFICATION")) return r;
                long lba = BitConverter.ToUInt32(d, 0x47);
                long pos = lba * 2048;
                if (pos + 2048 > s.Length) return r;
                var cat = new byte[2048];
                s.Position = pos; if (Fill(s, cat) < 2048) return r;
                if (cat[0] != 1) return r;
                r.Known = true;
                Action<byte> mark = pl => { if (pl == 0) r.Bios = true; else if (pl == 0xEF) r.Efi = true; };
                mark(cat[1]);
                for (int i = 64; i + 32 <= cat.Length; i += 32)
                    if (cat[i] == 0x90 || cat[i] == 0x91) mark(cat[i + 1]);
            }
            catch { }
            return r;
        }

        public static BootModes ReadBootModes(string path)
        {
            try { using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) return ReadBootModes(f); }
            catch { return new BootModes(); }
        }

        static int Fill(Stream s, byte[] b)
        {
            int got = 0;
            while (got < b.Length) { int n = s.Read(b, got, b.Length - got); if (n <= 0) break; got += n; }
            return got;
        }

        /// <summary>Мітка тома з ISO 9660 (Primary Volume Descriptor), або null.</summary>
        public static string ReadVolumeLabel(Stream s)
        {
            try
            {
                if (s.Length < 0x8000 + 2048) return null;
                s.Position = 0x8000;
                var b = new byte[2048]; int got = 0;
                while (got < b.Length) { int n = s.Read(b, got, b.Length - got); if (n <= 0) break; got += n; }
                if (got < 72 || b[0] != 1 || b[1] != (byte)'C' || b[2] != (byte)'D' || b[3] != (byte)'0' || b[4] != (byte)'0' || b[5] != (byte)'1') return null;
                var label = Encoding.ASCII.GetString(b, 40, 32).Trim();
                return label.Length == 0 ? null : label;
            }
            catch { return null; }
        }

        /// <summary>Чи це образ Android boot.img (магічний рядок «ANDROID!»).</summary>
        public static bool IsAndroidBoot(string path)
        {
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var b = new byte[8]; if (f.Read(b, 0, 8) < 8) return false;
                    return Encoding.ASCII.GetString(b) == "ANDROID!";
                }
            }
            catch { return false; }
        }

        public static string ReadVolumeLabel(string path)
        {
            try { using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) return ReadVolumeLabel(f); }
            catch { return null; }
        }
    }

    public sealed class VmConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; }
        public string IsoPath { get; set; }
        public string Preset { get; set; } = "generic";
        public int RamMb { get; set; } = 2048;
        public int DiskGb { get; set; } = 20;
        public int Cpus { get; set; } = 2;
        public string Dir { get; set; }
        public string DiskFile { get; set; }
        public string Accel { get; set; } = "auto";   // auto | whpx | tcg
        public int Width { get; set; }                 // 0 = авто
        public int Height { get; set; }
        public bool Uefi { get; set; }
        public bool Tpm { get; set; }
        public bool Smart { get; set; }                // розумний режим для цієї ВМ (коли глобально «для вибраних»)
        public string SystemImage { get; set; }        // Android ARM64: system.img (sparse або raw)
        public string VendorImage { get; set; }        // необов'язково
        public string ExternalApp { get; set; }        // iOS: шлях до LightTouch/Un1box (exe або cmd)
        public string KernelImage { get; set; }        // власне ядро (32-бітний ARM: zImage із підтримкою virt/virtio)
        public bool Arm32 { get; set; }                // qemu-system-arm замість aarch64
        public string KernelArgs { get; set; }         // додаткові параметри ядра (Android ARM64)
        public bool IsoAttached { get; set; } = true;  // завантажуватись з образу (вимкни після встановлення)
    }

    public static class Translit
    {
        static readonly string[] Map =
        {
            "а","a","б","b","в","v","г","h","ґ","g","д","d","е","e","є","ie","ж","zh","з","z","и","y","і","i","ї","i","й","i","к","k","л","l","м","m","н","n","о","o","п","p","р","r","с","s","т","t","у","u","ф","f","х","kh","ц","ts","ч","ch","ш","sh","щ","shch","ь","","ю","iu","я","ia","ы","y","э","e","ъ","","ё","e"
        };

        /// <summary>Кирилиця -> латиниця (для імен файлів/папок, які мусить прочитати QEMU). Інші не-ASCII символи -> «_».</summary>
        public static string ToAscii(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                if (ch < 128) { sb.Append(ch); continue; }
                var lower = char.ToLowerInvariant(ch).ToString();
                int i = Array.IndexOf(Map, lower);
                if (i >= 0 && i % 2 == 0)
                {
                    var t = Map[i + 1];
                    if (char.IsUpper(ch) && t.Length > 0) t = char.ToUpperInvariant(t[0]) + t.Substring(1);
                    sb.Append(t);
                }
                else sb.Append('_');
            }
            return sb.ToString();
        }
    }

    public static class VmStore
    {
        static readonly JsonSerializerOptions Opts = new JsonSerializerOptions { WriteIndented = true };

        public static List<VmConfig> Load(string path)
        {
            try { if (File.Exists(path)) return JsonSerializer.Deserialize<List<VmConfig>>(File.ReadAllText(path)) ?? new List<VmConfig>(); }
            catch { }
            return new List<VmConfig>();
        }

        public static void Save(string path, List<VmConfig> vms)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonSerializer.Serialize(vms, Opts));
        }

        public static string SafeFolderName(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var c in Translit.ToAscii((name ?? "").Trim())) sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
            var r = sb.ToString().Trim('.', ' ');
            return r.Length == 0 ? "VM" : r;
        }
    }
}
