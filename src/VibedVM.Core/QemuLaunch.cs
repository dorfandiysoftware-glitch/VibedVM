// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;

namespace VibedVM.Core
{
    public sealed class LaunchPlan
    {
        public string Exe;
        public List<string> Args = new List<string>();
        public List<string> Warnings = new List<string>();
        public List<KeyValuePair<string, string>> CopyFiles = new List<KeyValuePair<string, string>>();
        public string Error;
    }

    public static class QemuLaunch
    {
        public static string ImageFormat(string path)
        {
            switch ((Path.GetExtension(path) ?? "").ToLowerInvariant())
            {
                case ".qcow2": return "qcow2";
                case ".vmdk": return "vmdk";
                case ".vhd": return "vpc";
                case ".vhdx": return "vhdx";
                case ".iso": return "iso";
                default: return "raw";
            }
        }

        static bool OldMachine(string preset)
        {
            return preset == "winxp" || preset == "dos" || preset == "reactos" || preset == "win7" || preset == "templeos";
        }

        /// <summary>Будує командний рядок QEMU для ВМ. forceTcg — запуск без WHPX.</summary>
        public static LaunchPlan Build(VmConfig vm, string qemuExe, bool forceTcg, Func<string, bool> fileExists, bool smart = false, BootModes modes = default(BootModes), bool dropScreen = false)
        {
            var plan = new LaunchPlan { Exe = qemuExe };
            if (string.IsNullOrEmpty(qemuExe) || !fileExists(qemuExe)) { plan.Error = "QEMU не знайдено. Перевір шлях у налаштуваннях."; return plan; }
            string qdir = Path.GetDirectoryName(qemuExe);
            var a = plan.Args;
            bool old = OldMachine(vm.Preset);
            bool uefi = vm.Uefi;
            if (smart && modes.Known)
            {
                if (uefi && !modes.Efi && modes.Bios) { uefi = false; plan.Warnings.Add("Образ не має UEFI-завантаження — запущено в режимі BIOS."); }
                else if (!uefi && modes.Efi && !modes.Bios) { uefi = true; plan.Warnings.Add("Образ завантажується лише через UEFI — увімкнено UEFI."); }
            }

            a.Add("-name"); a.Add(vm.Name ?? "VM");
            a.Add("-m"); a.Add(vm.RamMb.ToString());
            a.Add("-smp"); a.Add(Math.Max(1, vm.Cpus).ToString());
            a.Add("-machine"); a.Add(old ? "pc" : "q35");

            string accel = forceTcg ? "tcg" : (vm.Accel ?? "auto");
            if (accel == "tcg") { a.Add("-accel"); a.Add("tcg,thread=multi"); a.Add("-cpu"); a.Add("max"); }
            else { a.Add("-accel"); a.Add("whpx,kernel-irqchip=off"); a.Add("-cpu"); a.Add("qemu64"); }

            // диски
            bool isoMain = vm.IsoPath != null && ImageFormat(vm.IsoPath) == "iso";
            bool haveImage = !string.IsNullOrEmpty(vm.IsoPath);
            if (haveImage && !fileExists(vm.IsoPath)) { plan.Error = "Файл образу не знайдено: " + vm.IsoPath; return plan; }
            int idx = 0;
            if (haveImage && !isoMain)
            {
                a.Add("-drive"); a.Add("file=" + vm.IsoPath + ",format=" + ImageFormat(vm.IsoPath) + ",if=ide,index=" + idx++);
            }
            if (!string.IsNullOrEmpty(vm.DiskFile))
            {
                if (!fileExists(vm.DiskFile)) plan.Warnings.Add("Диск ВМ ще не створено: " + vm.DiskFile);
                else { a.Add("-drive"); a.Add("file=" + vm.DiskFile + ",format=qcow2,if=ide,index=" + idx++); }
            }
            bool bootIso = isoMain && vm.IsoAttached;
            if (bootIso) { a.Add("-cdrom"); a.Add(vm.IsoPath); }
            a.Add("-boot"); a.Add(bootIso ? "order=dc,menu=on" : "order=c,menu=on");

            // прошивка
            if (uefi)
            {
                string code = Path.Combine(qdir, "share", "edk2-x86_64-code.fd");
                string vars = Path.Combine(qdir, "share", "edk2-i386-vars.fd");
                if (!fileExists(code) || !fileExists(vars)) { plan.Error = "Не знайдено прошивку UEFI (edk2) у папці QEMU\\share. Вимкни UEFI або онови QEMU."; return plan; }
                string myVars = Path.Combine(vm.Dir ?? qdir, "OVMF_VARS.fd");
                if (!fileExists(myVars)) plan.CopyFiles.Add(new KeyValuePair<string, string>(vars, myVars));
                a.Add("-drive"); a.Add("if=pflash,format=raw,unit=0,readonly=on,file=" + code);
                a.Add("-drive"); a.Add("if=pflash,format=raw,unit=1,file=" + myVars);
            }
            if (vm.Tpm) plan.Warnings.Add("TPM 2.0 потребує swtpm, який поки не підключено — ВМ запущено без TPM. Для Windows 11 у інсталяторі використай обхід перевірки.");

            // відео, мережа, ввід
            if (vm.Width > 0 && vm.Height > 0 && !dropScreen)
            {
                a.Add("-vga"); a.Add("none");
                a.Add("-device"); a.Add("VGA,edid=on,xres=" + vm.Width + ",yres=" + vm.Height);
            }
            else { a.Add("-vga"); a.Add("std"); }
            a.Add("-nic"); a.Add("user,model=" + (old ? "rtl8139" : "e1000"));
            if (!old) { a.Add("-device"); a.Add("qemu-xhci"); } else { a.Add("-usb"); }
            a.Add("-device"); a.Add("usb-tablet");
            return plan;
        }

        public static bool LooksLikeScreenFailure(string stderr)
        {
            if (string.IsNullOrEmpty(stderr)) return false;
            var s = stderr.ToLowerInvariant();
            return s.Contains("xres") || s.Contains("edid") || s.Contains("property");
        }

        /// <summary>Чи схожий текст помилки QEMU на проблему з WHPX/прискоренням.</summary>
        public static bool LooksLikeAccelFailure(string stderr)
        {
            if (string.IsNullOrEmpty(stderr)) return false;
            var s = stderr.ToLowerInvariant();
            return s.Contains("whpx") || s.Contains("accel") || s.Contains("hypervisor");
        }
    }
}
