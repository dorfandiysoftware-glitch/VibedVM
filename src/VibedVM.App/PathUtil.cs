// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VibedVM.App
{
    /// <summary>QEMU для Windows не вміє відкривати шляхи з кирилицею: підміняємо їх ASCII-шляхами (коротке ім'я 8.3 або junction).</summary>
    internal static class PathUtil
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetShortPathNameW(string longPath, StringBuilder buf, uint cch);

        [DllImport("WinHvPlatform.dll")]
        static extern int WHvGetCapability(int code, byte[] buffer, uint size, out uint written);

        public static bool IsAscii(string s)
        {
            if (s == null) return true;
            foreach (char c in s) if (c > 127) return false;
            return true;
        }

        /// <summary>Чи доступна Windows Hypervisor Platform (потрібна для прискорення WHPX).</summary>
        public static bool WhpAvailable(out string info)
        {
            try
            {
                var b = new byte[8]; uint w;
                int hr = WHvGetCapability(0, b, 8, out w); // HypervisorPresent
                int present = BitConverter.ToInt32(b, 0);
                info = "WHvGetCapability: hr=0x" + hr.ToString("X8") + ", HypervisorPresent=" + present;
                return hr >= 0 && present != 0;
            }
            catch (Exception ex) { info = "WinHvPlatform недоступна: " + ex.GetType().Name; return false; }
        }

        static string Short(string path)
        {
            var sb = new StringBuilder(520);
            uint n = GetShortPathNameW(path, sb, 520);
            if (n > 0 && n < 520) { var r = sb.ToString(); if (IsAscii(r)) return r; }
            return null;
        }

        static string LinksRoot()
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VibedVM", "links");
            if (!IsAscii(root)) root = Path.Combine(Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public", "VibedVM", "links");
            return root;
        }

        static string Fnv(string s)
        {
            uint h = 2166136261;
            foreach (char c in s.ToLowerInvariant()) { h ^= c; h *= 16777619; }
            return h.ToString("x8");
        }

        /// <summary>ASCII-шлях до каталогу (або null).</summary>
        public static string AsciiDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || IsAscii(dir)) return dir;
            if (Directory.Exists(dir)) { var s = Short(dir); if (s != null) return s; }
            try
            {
                if (!Directory.Exists(dir)) return null;
                var root = LinksRoot(); Directory.CreateDirectory(root);
                var link = Path.Combine(root, "j" + Fnv(dir));
                if (!Directory.Exists(link))
                {
                    var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
                    psi.ArgumentList.Add("/c"); psi.ArgumentList.Add("mklink"); psi.ArgumentList.Add("/J"); psi.ArgumentList.Add(link); psi.ArgumentList.Add(dir);
                    using (var p = Process.Start(psi)) p.WaitForExit(8000);
                }
                return Directory.Exists(link) ? link : null;
            }
            catch { return null; }
        }

        /// <summary>ASCII-шлях до файлу (або null, якщо не вдалося).</summary>
        public static string AsciiFile(string path)
        {
            if (string.IsNullOrEmpty(path) || IsAscii(path)) return path;
            try
            {
                var file = Path.GetFileName(path);
                if (IsAscii(file))
                {
                    var d = AsciiDir(Path.GetDirectoryName(path));
                    if (d != null) return Path.Combine(d, file);
                }
                if (File.Exists(path)) return Short(path);
            }
            catch { }
            return null;
        }
    }
}
