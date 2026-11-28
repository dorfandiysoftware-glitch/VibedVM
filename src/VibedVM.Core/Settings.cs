// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;

namespace VibedVM.Core
{
    public sealed class AppSettings
    {
        public bool SetupDone { get; set; }
        public string Theme { get; set; } = "md3";
        public string Layout { get; set; } = "virtualbox";
        public uint? SeedColor { get; set; }
        public bool CrashLogs { get; set; } = true;
        public string QemuPath { get; set; }
        public string SmartMode { get; set; } = "on";   // on | off | perVm
        public bool DevMode { get; set; }
        public bool AutoUpdateQemu { get; set; } = true;
        public bool BlurOn { get; set; }
        public string BlurType { get; set; } = "mica";   // mica | micaalt | acrylic

        static readonly JsonSerializerOptions Opts = new JsonSerializerOptions { WriteIndented = true };

        public static AppSettings Load(string path)
        {
            try
            {
                if (File.Exists(path)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
            }
            catch { }
            return new AppSettings();
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonSerializer.Serialize(this, Opts));
        }
    }
}
