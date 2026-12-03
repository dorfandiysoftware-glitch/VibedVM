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
        public bool CaptureStdout;
    }

    public static class QemuLaunch
    {
        public static string ImageFormat(string path)
        {
            switch ((Path.GetExtension(path) ?? "").ToLowerInvariant())
            {
                case ".qcow2": return "qcow2";
                case ".vmdk": return "vmdk";
                case ".vdi": return "vdi";
                case ".vhd": return "vpc";
                case ".vhdx": return "vhdx";
                case ".iso": return "iso";
                default: return "raw";
            }
        }

        /// <summary>Кома в значенні опції QEMU подвоюється.</summary>
        public static string Esc(string v) { return v == null ? v : v.Replace(",", ",,"); }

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

            a.Add("-name"); a.Add(Translit.ToAscii(vm.Name ?? "VM"));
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
                a.Add("-drive"); a.Add("file=" + Esc(vm.IsoPath) + ",format=" + ImageFormat(vm.IsoPath) + ",if=ide,index=" + idx++);
            }
            if (!string.IsNullOrEmpty(vm.DiskFile))
            {
                if (!fileExists(vm.DiskFile)) plan.Warnings.Add("Диск ВМ ще не створено: " + vm.DiskFile);
                else { a.Add("-drive"); a.Add("file=" + Esc(vm.DiskFile) + ",format=" + ImageFormat(vm.DiskFile) + ",if=ide,index=" + idx++); }
            }
            bool bootIso = isoMain && vm.IsoAttached;
            if (bootIso) { a.Add("-cdrom"); a.Add(Esc(vm.IsoPath)); }
            a.Add("-boot"); a.Add(bootIso ? "order=dc,menu=on" : "order=c,menu=on");

            // прошивка
            if (uefi)
            {
                string code = Path.Combine(qdir, "share", "edk2-x86_64-code.fd");
                string vars = Path.Combine(qdir, "share", "edk2-i386-vars.fd");
                if (!fileExists(code) || !fileExists(vars)) { plan.Error = "Не знайдено прошивку UEFI (edk2) у папці QEMU\\share. Вимкни UEFI або онови QEMU."; return plan; }
                string myVars = Path.Combine(vm.Dir ?? qdir, "OVMF_VARS.fd");
                if (!fileExists(myVars)) plan.CopyFiles.Add(new KeyValuePair<string, string>(vars, myVars));
                a.Add("-drive"); a.Add("if=pflash,format=raw,unit=0,readonly=on,file=" + Esc(code));
                a.Add("-drive"); a.Add("if=pflash,format=raw,unit=1,file=" + Esc(myVars));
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

        /// <summary>Експериментальний профіль: ARM64-ядро (з Android boot.img) на qemu-system-aarch64, machine virt, лише TCG. Вивід послідовного порту іде в stdout.</summary>
        public static LaunchPlan BuildAarch64(VmConfig vm, string qemuExe, string kernel, string initrd, string cmdline, Func<string, bool> fileExists, string systemRaw = null, string vendorRaw = null, string userdata = null, bool arm32 = false)
        {
            var plan = new LaunchPlan { CaptureStdout = true };
            string exe = string.IsNullOrEmpty(qemuExe) ? null : Path.Combine(Path.GetDirectoryName(qemuExe), arm32 ? "qemu-system-arm.exe" : "qemu-system-aarch64.exe");
            plan.Exe = exe;
            if (exe == null || !fileExists(exe)) { plan.Error = "Не знайдено " + (arm32 ? "qemu-system-arm.exe" : "qemu-system-aarch64.exe") + " поруч із QEMU."; return plan; }
            var a = plan.Args;
            a.Add("-name"); a.Add(Translit.ToAscii(vm.Name ?? "VM"));
            a.Add("-m"); a.Add(vm.RamMb.ToString());
            a.Add("-smp"); a.Add(Math.Max(1, vm.Cpus).ToString());
            a.Add("-machine"); a.Add(arm32 ? "virt,highmem=off" : "virt");
            a.Add("-cpu"); a.Add(arm32 ? "cortex-a15" : "cortex-a72");
            a.Add("-accel"); a.Add("tcg,thread=multi");
            a.Add("-kernel"); a.Add(kernel);
            if (!string.IsNullOrEmpty(initrd)) { a.Add("-initrd"); a.Add(initrd); }
            a.Add("-append"); a.Add(((cmdline ?? "") + " console=ttyAMA0 earlycon=pl011,0x9000000").Trim());
            if (!string.IsNullOrEmpty(systemRaw))
            {
                a.Add("-drive"); a.Add("file=" + Esc(systemRaw) + ",format=raw,if=none,id=system,readonly=on");
                a.Add("-device"); a.Add("virtio-blk-pci,drive=system,serial=system");
            }
            if (!string.IsNullOrEmpty(vendorRaw))
            {
                a.Add("-drive"); a.Add("file=" + Esc(vendorRaw) + ",format=raw,if=none,id=vendor,readonly=on");
                a.Add("-device"); a.Add("virtio-blk-pci,drive=vendor,serial=vendor");
            }
            if (!string.IsNullOrEmpty(userdata))
            {
                a.Add("-drive"); a.Add("file=" + Esc(userdata) + ",format=qcow2,if=none,id=userdata");
                a.Add("-device"); a.Add("virtio-blk-pci,drive=userdata,serial=userdata");
            }
            a.Add("-device"); a.Add("virtio-gpu-pci");
            a.Add("-device"); a.Add("qemu-xhci");
            a.Add("-device"); a.Add("usb-kbd");
            a.Add("-device"); a.Add("usb-tablet");
            a.Add("-nic"); a.Add("user,model=virtio-net-pci");
            a.Add("-serial"); a.Add("stdio");
            a.Add("-monitor"); a.Add("none");
            a.Add("-d"); a.Add("guest_errors,unimp");
            plan.Warnings.Add("ARM-гість на x86-комп'ютері працює лише через TCG (повільно). Boot.img від конкретного телефона зазвичай не стартує на віртуальній платі — вивід ядра дивись у логах.");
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
            return s.Contains("whpx") || s.Contains("no accelerator");
        }
    }
}
