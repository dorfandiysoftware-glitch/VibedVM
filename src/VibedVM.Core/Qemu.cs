// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace VibedVM.Core
{
    public static class QemuLocator
    {
        public const string Exe = "qemu-system-x86_64.exe";

        /// <summary>Перший каталог, де є qemu-system-x86_64.exe.</summary>
        public static string Find(IEnumerable<string> dirs, Func<string, bool> fileExists)
        {
            foreach (var d in dirs)
            {
                if (string.IsNullOrWhiteSpace(d)) continue;
                var p = Path.Combine(d.Trim().Trim('"'), Exe);
                if (fileExists(p)) return p;
            }
            return null;
        }

        public static IEnumerable<string> CandidateDirs(string pathEnv, string programFiles, string programFilesX86, string localAppData, string extra)
        {
            if (!string.IsNullOrEmpty(extra)) yield return extra;
            if (!string.IsNullOrEmpty(pathEnv))
                foreach (var d in pathEnv.Split(';')) yield return d;
            if (!string.IsNullOrEmpty(programFiles)) yield return Path.Combine(programFiles, "qemu");
            if (!string.IsNullOrEmpty(programFilesX86)) yield return Path.Combine(programFilesX86, "qemu");
            if (!string.IsNullOrEmpty(localAppData)) yield return Path.Combine(localAppData, "Programs", "qemu");
        }
    }

    public static class QemuInstaller
    {
        /// <summary>Дата збірки з назви інсталятора (qemu-w64-setup-YYYYMMDD.exe), або null.</summary>
        public static DateTime? ParseDate(string name)
        {
            if (name == null) return null;
            var m = Regex.Match(name, @"(\d{4})(\d{2})(\d{2})");
            if (!m.Success) return null;
            try { return new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)); }
            catch { return null; }
        }

        /// <summary>Евристика: інсталятор новіший за встановлений qemu-system (за датою файлу) більш ніж на slackDays днів.</summary>
        public static bool IsNewer(string installerName, DateTime installedExeDate, int slackDays = 3)
        {
            var d = ParseDate(installerName);
            return d.HasValue && d.Value.Date > installedExeDate.Date.AddDays(slackDays);
        }

        public const string IndexUrl = "https://qemu.weilnetz.de/w64/";

        /// <summary>Назва найновішого qemu-w64-setup-YYYYMMDD.exe зі сторінки-списку, або null.</summary>
        public static string ParseLatest(string html)
        {
            if (html == null) return null;
            string best = null; long bestDate = -1;
            foreach (Match m in Regex.Matches(html, @"qemu-w64-setup-(\d{8})\.exe"))
            {
                long d = long.Parse(m.Groups[1].Value);
                if (d > bestDate) { bestDate = d; best = m.Value; }
            }
            return best;
        }
    }
}
