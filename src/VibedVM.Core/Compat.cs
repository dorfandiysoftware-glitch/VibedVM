// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace VibedVM.Core
{
    /// <summary>Результат імпорту: готова ВМ VibedVM + попередження. Файли сторонньої ВМ не змінюються і не копіюються.</summary>
    public sealed class ImportResult
    {
        public VmConfig Vm;
        public string Error;
        public List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Шар сумісності: читає конфігурації VirtualBox (.vbox) та VMware (.vmx) і створює ВМ VibedVM,
    /// яка відкриває диск (VDI/VMDK/VHD) на місці. У зворотний бік нічого не пишемо: ВМ, створені
    /// у VibedVM, живуть лише у власному списку (vms.json) і не реєструються ні у VirtualBox, ні у VMware.
    /// </summary>
    public static class Compat
    {
        public static ImportResult Import(string path)
        {
            switch ((Path.GetExtension(path) ?? "").ToLowerInvariant())
            {
                case ".vbox": return ImportVbox(path);
                case ".vmx": return ImportVmx(path);
                default: return new ImportResult { Error = "Підтримуються файли .vbox (VirtualBox) і .vmx (VMware)." };
            }
        }

        public static OsPreset PresetFromGuest(string guest)
        {
            string g = (guest ?? "").ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            if (g.Contains("windows11") || g.Contains("win11")) return Presets.Win11;
            if (g.Contains("windows10") || g.Contains("win10")) return Presets.Win10;
            if (g.Contains("windows8") || g.Contains("win8") || g.Contains("windows2012")) return Presets.Win8;
            if (g.Contains("windows7") || g.Contains("win7") || g.Contains("windows2008")) return Presets.Win7;
            if (g.Contains("windowsxp") || g.Contains("winxp") || g.Contains("windows2003")) return Presets.WinXp;
            if (g.Contains("bsd")) return Presets.Bsd;
            if (g.Contains("solaris") || g.Contains("illumos") || g.Contains("oracle")) return Presets.Illumos;
            if (g.Contains("haiku") || g.Contains("beos")) return Presets.Haiku;
            if (g.Contains("reactos")) return Presets.ReactOs;
            if (g.Contains("dos")) return Presets.Dos;
            if (g.Contains("mac") || g.Contains("darwin")) return Presets.MacOs;
            if (g.Contains("linux") || g.Contains("ubuntu") || g.Contains("debian") || g.Contains("fedora") || g.Contains("arch") ||
                g.Contains("suse") || g.Contains("redhat") || g.Contains("centos") || g.Contains("mint") || g.Contains("other26")) return Presets.Linux;
            return Presets.Generic;
        }

        static string FullPath(string baseDir, string p)
        {
            if (string.IsNullOrEmpty(p)) return null;
            return Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(baseDir, p));
        }

        static VmConfig NewVm(string name, OsPreset preset, int ram, int cpus, bool uefi)
        {
            return new VmConfig
            {
                Name = string.IsNullOrWhiteSpace(name) ? "Імпортована ВМ" : name,
                Preset = preset.Id,
                RamMb = ram > 0 ? ram : preset.RamMb,
                Cpus = cpus > 0 ? cpus : preset.Cpus,
                Uefi = uefi || preset.Uefi,
                Tpm = false,
                DiskGb = preset.DiskGb,
                IsoAttached = false
            };
        }

        // ---------------- VirtualBox ----------------
        public static ImportResult ImportVbox(string path)
        {
            var res = new ImportResult();
            try
            {
                var doc = XDocument.Load(path);
                var all = doc.Descendants().ToList();
                var machine = all.FirstOrDefault(e => e.Name.LocalName == "Machine");
                if (machine == null) { res.Error = "Це не схоже на файл VirtualBox (.vbox)."; return res; }
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                string name = (string)machine.Attribute("name");
                string os = (string)machine.Attribute("OSType");
                var hw = all.FirstOrDefault(e => e.Name.LocalName == "Hardware");
                int ram = 0, cpus = 0; bool efi = false;
                if (hw != null)
                {
                    var mem = hw.Elements().FirstOrDefault(e => e.Name.LocalName == "Memory");
                    int.TryParse((string)mem?.Attribute("RAMSize"), out ram);
                    var cpu = hw.Elements().FirstOrDefault(e => e.Name.LocalName == "CPU");
                    int.TryParse((string)cpu?.Attribute("count"), out cpus);
                    var fw = hw.Descendants().FirstOrDefault(e => e.Name.LocalName == "Firmware");
                    efi = fw != null && ((string)fw.Attribute("type") ?? "").StartsWith("EFI", StringComparison.OrdinalIgnoreCase);
                }
                var preset = PresetFromGuest(os);
                var vm = NewVm(name, preset, ram, cpus, efi);

                // UUID -> елемент HardDisk
                var disks = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
                foreach (var h in all.Where(e => e.Name.LocalName == "HardDisk"))
                {
                    var u = (string)h.Attribute("uuid");
                    if (!string.IsNullOrEmpty(u)) disks[u.Trim('{', '}')] = h;
                }
                XElement chosen = null;
                foreach (var dev in all.Where(e => e.Name.LocalName == "AttachedDevice" && (string)e.Attribute("type") == "HardDisk"))
                {
                    var img = dev.Elements().FirstOrDefault(e => e.Name.LocalName == "Image");
                    var u = ((string)img?.Attribute("uuid"))?.Trim('{', '}');
                    if (u != null && disks.TryGetValue(u, out var h)) { chosen = h; break; }
                }
                if (chosen == null) res.Warnings.Add("У ВМ VirtualBox не знайдено жорсткого диска — його можна буде додати вручну.");
                else
                {
                    string loc = FullPath(dir, (string)chosen.Attribute("location"));
                    vm.DiskFile = loc;
                    if (chosen.Parent != null && chosen.Parent.Name.LocalName == "HardDisk")
                        res.Warnings.Add("Диск є знімком (differencing). QEMU не читає ланцюжок VDI — для повного стану використай «Експорт у клон» у VirtualBox, інакше ВМ побачить лише верхній шар.");
                    if (loc != null && !File.Exists(loc)) res.Warnings.Add("Файл диска не знайдено: " + loc);
                }
                res.Warnings.Add("Не запускай ту саму ВМ одночасно у VirtualBox і VibedVM — диск буде заблоковано/пошкоджено.");
                res.Vm = vm;
            }
            catch (Exception ex) { res.Error = "Не вдалося прочитати .vbox: " + ex.Message; }
            return res;
        }

        // ---------------- VMware ----------------
        public static Dictionary<string, string> ParseVmx(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == '.') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var k = line.Substring(0, eq).Trim();
                var v = line.Substring(eq + 1).Trim();
                if (v.Length >= 2 && v[0] == '"' && v[v.Length - 1] == '"') v = v.Substring(1, v.Length - 2);
                d[k] = v;
            }
            return d;
        }

        public static ImportResult ImportVmx(string path)
        {
            var res = new ImportResult();
            try
            {
                var d = ParseVmx(File.ReadAllText(path));
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                string name;
                if (!d.TryGetValue("displayName", out name) || string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
                int ram = 0, cpus = 0;
                if (d.TryGetValue("memsize", out var ms)) int.TryParse(ms, out ram);
                if (d.TryGetValue("numvcpus", out var nc)) int.TryParse(nc, out cpus);
                bool efi = d.TryGetValue("firmware", out var fw) && fw.Equals("efi", StringComparison.OrdinalIgnoreCase);
                d.TryGetValue("guestOS", out var guest);
                var vm = NewVm(name, PresetFromGuest(guest), ram, cpus, efi);

                string disk = null;
                foreach (var kv in d)
                {
                    if (!kv.Key.EndsWith(".fileName", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!kv.Value.EndsWith(".vmdk", StringComparison.OrdinalIgnoreCase)) continue;
                    string pfx = kv.Key.Substring(0, kv.Key.Length - ".fileName".Length);
                    if (d.TryGetValue(pfx + ".present", out var pr) && pr.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) continue;
                    if (d.TryGetValue(pfx + ".deviceType", out var dt) && dt.IndexOf("cdrom", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    disk = FullPath(dir, kv.Value); break;
                }
                if (disk == null) res.Warnings.Add("У ВМ VMware не знайдено диска .vmdk — його можна буде додати вручну.");
                else
                {
                    vm.DiskFile = disk;
                    if (!File.Exists(disk)) res.Warnings.Add("Файл диска не знайдено: " + disk);
                }
                if (d.TryGetValue("encryption.keySafe", out _)) res.Warnings.Add("ВМ зашифрована VMware — QEMU не зможе прочитати диск.");
                if (d.TryGetValue("managedVM.autoAddVTPM", out var tpm) && tpm.Equals("software", StringComparison.OrdinalIgnoreCase)) vm.Tpm = true;
                res.Warnings.Add("Не запускай ту саму ВМ одночасно у VMware і VibedVM — диск буде заблоковано/пошкоджено.");
                res.Vm = vm;
            }
            catch (Exception ex) { res.Error = "Не вдалося прочитати .vmx: " + ex.Message; }
            return res;
        }
    }
}
