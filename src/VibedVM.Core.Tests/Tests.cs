using System;
using System.IO;
using System.Linq;
using VibedVM.Core;
using Xunit;

public class CoreTests
{
    [Fact]
    public void SchemeTextIsReadable()
    {
        foreach (var seed in new[] { new Rgb(0x67, 0x50, 0xA4), new Rgb(200, 30, 30), new Rgb(30, 200, 90), new Rgb(128, 128, 128) })
            foreach (var dark in new[] { true, false })
            {
                var s = Scheme.Create(seed, dark);
                Assert.True(ColorMath.Contrast(s.OnSurface, s.Surface) >= 7, "surface " + seed + dark);
                Assert.True(ColorMath.Contrast(s.OnPrimary, s.Primary) >= 4.5, "primary " + seed + dark);
                Assert.True(ColorMath.Contrast(s.OnPrimaryContainer, s.PrimaryContainer) >= 4.5, "container " + seed + dark);
            }
    }

    [Fact]
    public void SeedPrefersSaturatedPixels()
    {
        // 90% сірий, 10% яскраво-синій (BGRA)
        var px = new byte[100 * 4];
        for (int i = 0; i < 100; i++)
        {
            bool blue = i < 10;
            px[i * 4] = (byte)(blue ? 230 : 120); px[i * 4 + 1] = (byte)(blue ? 60 : 120); px[i * 4 + 2] = (byte)(blue ? 20 : 120); px[i * 4 + 3] = 255;
        }
        var seed = ColorMath.SeedFromBgra(px, 10, 10);
        Assert.True(seed.B > seed.R + 50);
    }

    [Fact]
    public void HslRoundTrip()
    {
        var c = new Rgb(200, 100, 50);
        double h, s, l; ColorMath.ToHsl(c, out h, out s, out l);
        var d = ColorMath.FromHsl(h, s, l);
        Assert.True(Math.Abs(c.R - d.R) <= 1 && Math.Abs(c.G - d.G) <= 1 && Math.Abs(c.B - d.B) <= 1);
    }

    [Fact]
    public void QemuLocatorFindsFirst()
    {
        var dirs = new[] { @"C:\a", @"C:\b", @"C:\c" };
        var found = QemuLocator.Find(dirs, p => p.StartsWith(@"C:\b"));
        Assert.Equal(Path.Combine(@"C:\b", QemuLocator.Exe), found);
        Assert.Null(QemuLocator.Find(dirs, p => false));
    }

    [Fact]
    public void CandidateDirsIncludesPathAndProgramFiles()
    {
        var d = QemuLocator.CandidateDirs(@"C:\x;C:\y", @"C:\Program Files", null, null, null).ToList();
        Assert.Contains(@"C:\x", d);
        Assert.Contains(Path.Combine(@"C:\Program Files", "qemu"), d);
    }

    [Fact]
    public void InstallerParseLatest()
    {
        var html = "<a href=\"qemu-w64-setup-20240423.exe\">x</a><a href=\"qemu-w64-setup-20251224.exe\">y</a><a href=\"qemu-w64-setup-20230822.exe\">z</a>";
        Assert.Equal("qemu-w64-setup-20251224.exe", QemuInstaller.ParseLatest(html));
        Assert.Null(QemuInstaller.ParseLatest("nothing"));
    }

    [Fact]
    public void SettingsRoundTrip()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        new AppSettings { Theme = "win11", Layout = "vmware", SeedColor = 0xFF112233, SetupDone = true }.Save(p);
        var s = AppSettings.Load(p);
        Assert.Equal("win11", s.Theme); Assert.Equal("vmware", s.Layout); Assert.True(s.SetupDone); Assert.Equal(0xFF112233u, s.SeedColor);
        File.Delete(p);
        Assert.False(AppSettings.Load(p).SetupDone);
    }
}

public class VmTests
{
    [Theory]
    [InlineData("Win11_24H2_English_x64.iso", null, "win11")]
    [InlineData("windows_10_consumer.iso", null, "win10")]
    [InlineData("x.iso", "CCCOMA_X64FRE_EN-US_DV9", "win11")]
    [InlineData("ubuntu-24.04-desktop-amd64.iso", null, "linux")]
    [InlineData("FreeBSD-14.1-RELEASE-amd64-disc1.iso", null, "bsd")]
    [InlineData("Android-x86-9.0.iso", null, "android")]
    [InlineData("haiku-r1beta4.iso", null, "haiku")]
    public void PresetDetected(string file, string label, string id)
    {
        bool m; var p = Presets.Detect(file, label, out m);
        Assert.True(m); Assert.Equal(id, p.Id);
    }

    [Fact]
    public void UnknownIsGeneric()
    {
        bool m; var p = Presets.Detect("something.img", null, out m);
        Assert.False(m); Assert.Equal("generic", p.Id);
    }

    [Fact]
    public void VolumeLabelRead()
    {
        var data = new byte[0x8000 + 2048];
        data[0x8000] = 1; System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(data, 0x8000 + 1);
        System.Text.Encoding.ASCII.GetBytes("MY_LABEL".PadRight(32)).CopyTo(data, 0x8000 + 40);
        Assert.Equal("MY_LABEL", IsoProbe.ReadVolumeLabel(new MemoryStream(data)));
        Assert.Null(IsoProbe.ReadVolumeLabel(new MemoryStream(new byte[100])));
    }

    [Fact]
    public void StoreRoundTripAndSafeName()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        VmStore.Save(p, new System.Collections.Generic.List<VmConfig> { new VmConfig { Name = "A", RamMb = 4096 } });
        var l = VmStore.Load(p);
        Assert.Single(l); Assert.Equal(4096, l[0].RamMb);
        File.Delete(p);
        Assert.Equal("a_b", VmStore.SafeFolderName("a:b"));
        Assert.Equal("VM", VmStore.SafeFolderName("  "));
    }
}

public class LaunchTests
{
    static bool Exists(string p) { return true; }

    [Fact]
    public void BuildsBasicPlan()
    {
        var vm = new VmConfig { Name = "T", RamMb = 4096, Cpus = 2, Preset = "linux", IsoPath = @"C:\x\a.iso", DiskFile = @"C:\v\d.qcow2", Dir = @"C:\v" };
        var p = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", false, Exists);
        Assert.Null(p.Error);
        Assert.Contains("-cdrom", p.Args); Assert.Contains("order=dc,menu=on", p.Args);
        Assert.Contains("q35", p.Args); Assert.Contains("whpx,kernel-irqchip=off", p.Args);
        Assert.Contains("4096", p.Args);
    }

    [Fact]
    public void TcgWhenForced_AndOldMachineForXp()
    {
        var vm = new VmConfig { Name = "T", Preset = "winxp", IsoPath = @"C:\x\a.iso", Dir = @"C:\v" };
        var p = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", true, Exists);
        Assert.Contains("tcg,thread=multi", p.Args); Assert.Contains("pc", p.Args); Assert.Contains("user,model=rtl8139", p.Args);
    }

    [Fact]
    public void DetachedIsoBootsFromDisk()
    {
        var vm = new VmConfig { Name = "T", IsoPath = @"C:\x\a.iso", DiskFile = @"C:\v\d.qcow2", IsoAttached = false };
        var p = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", false, Exists);
        Assert.DoesNotContain("-cdrom", p.Args); Assert.Contains("order=c,menu=on", p.Args);
    }

    [Fact]
    public void DiskImageUsedAsMainDrive()
    {
        var vm = new VmConfig { Name = "T", IsoPath = @"C:\x\os.vmdk" };
        var p = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", false, Exists);
        Assert.Contains(p.Args, x => x.StartsWith("file=C:\\x\\os.vmdk,format=vmdk"));
    }

    [Fact]
    public void UefiNeedsFirmware_AndTpmWarns()
    {
        var vm = new VmConfig { Name = "T", Uefi = true, Tpm = true, Dir = @"C:\v" };
        var p = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", false, s => !s.Contains("edk2"));
        Assert.NotNull(p.Error);
        var ok = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", false, s => !s.EndsWith("OVMF_VARS.fd"));
        Assert.Null(ok.Error); Assert.Single(ok.CopyFiles); Assert.NotEmpty(ok.Warnings);
    }

    [Fact]
    public void MissingQemuIsError()
    {
        Assert.NotNull(QemuLaunch.Build(new VmConfig(), null, false, Exists).Error);
        Assert.True(QemuLaunch.LooksLikeAccelFailure("failed to initialize whpx"));
        Assert.False(QemuLaunch.LooksLikeAccelFailure("file not found"));
    }
}


public class SmartTests
{
    static byte[] Iso(bool bios, bool efi)
    {
        var d = new byte[2048 * 30];
        int vd = 0x8800; d[vd] = 0;
        System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(d, vd + 1);
        System.Text.Encoding.ASCII.GetBytes("EL TORITO SPECIFICATION").CopyTo(d, vd + 7);
        BitConverter.GetBytes((uint)20).CopyTo(d, vd + 0x47);
        int cat = 20 * 2048;
        d[cat] = 1; d[cat + 1] = (byte)(bios ? 0 : 0xEF);
        if (bios && efi) { d[cat + 64] = 0x91; d[cat + 65] = 0xEF; }
        return d;
    }

    [Fact]
    public void ElToritoModes()
    {
        var a = IsoProbe.ReadBootModes(new MemoryStream(Iso(true, false)));
        Assert.True(a.Known && a.Bios && !a.Efi);
        var b = IsoProbe.ReadBootModes(new MemoryStream(Iso(false, true)));
        Assert.True(b.Known && !b.Bios && b.Efi);
        var c = IsoProbe.ReadBootModes(new MemoryStream(Iso(true, true)));
        Assert.True(c.Bios && c.Efi);
        Assert.False(IsoProbe.ReadBootModes(new MemoryStream(new byte[100])).Known);
    }

    [Fact]
    public void SmartSwitchesToBios_WhenIsoHasNoEfi()
    {
        var vm = new VmConfig { Name = "T", Uefi = true, IsoPath = @"C:\a.iso", Dir = @"C:\v" };
        var modes = new BootModes { Known = true, Bios = true, Efi = false };
        var p = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", false, s => true, true, modes);
        Assert.Null(p.Error);
        Assert.DoesNotContain(p.Args, x => x.Contains("pflash"));
        Assert.NotEmpty(p.Warnings);
        var off = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", false, s => true, false, modes);
        Assert.Contains(off.Args, x => x.Contains("pflash"));
    }

    [Fact]
    public void ScreenSizeAndDrop()
    {
        var vm = new VmConfig { Name = "T", Width = 1280, Height = 720 };
        var p = QemuLaunch.Build(vm, @"C:\q\q.exe", false, s => true);
        Assert.Contains("VGA,edid=on,xres=1280,yres=720", p.Args);
        var d = QemuLaunch.Build(vm, @"C:\q\q.exe", false, s => true, true, default(BootModes), true);
        Assert.Contains("std", d.Args);
        Assert.True(QemuLaunch.LooksLikeScreenFailure("Property 'VGA.xres' not found"));
    }
}


public class UpdateTests
{
    [Fact]
    public void InstallerDateAndNewer()
    {
        Assert.Equal(new DateTime(2025, 12, 24), QemuInstaller.ParseDate("qemu-w64-setup-20251224.exe"));
        Assert.Null(QemuInstaller.ParseDate("nothing"));
        Assert.True(QemuInstaller.IsNewer("qemu-w64-setup-20251224.exe", new DateTime(2025, 6, 1)));
        Assert.False(QemuInstaller.IsNewer("qemu-w64-setup-20251224.exe", new DateTime(2025, 12, 23)));
        Assert.False(QemuInstaller.IsNewer(null, DateTime.Now));
    }
}


public class TranslitTests
{
    [Fact]
    public void CyrillicToAscii()
    {
        Assert.Equal("eee", Translit.ToAscii("еее"));
        Assert.Equal("Dokumenty", Translit.ToAscii("Документи").Replace("y", "y"));
        Assert.Equal("Vm_1", Translit.ToAscii("Вм_1").Replace("Vm", "Vm"));
        Assert.Equal("a_b", Translit.ToAscii("a\u4e2db"));
        Assert.Equal("Khlib", Translit.ToAscii("Хліб"));
        Assert.Equal("eee", VmStore.SafeFolderName("еее"));
        Assert.True(Presets.Detect("boot.img", null, out bool m).Id == "android" && m);
    }
}


public class MobileTests
{
    static byte[] BootImg()
    {
        var d = new byte[4096 + 8192 + 4096];
        System.Text.Encoding.ASCII.GetBytes("ANDROID!").CopyTo(d, 0);
        BitConverter.GetBytes((uint)5000).CopyTo(d, 8);   // kernel_size
        BitConverter.GetBytes((uint)100).CopyTo(d, 16);   // ramdisk_size
        BitConverter.GetBytes((uint)4096).CopyTo(d, 36);  // page_size
        BitConverter.GetBytes((uint)0).CopyTo(d, 40);     // header_version
        System.Text.Encoding.ASCII.GetBytes("console=ttyS0 androidboot.hardware=x").CopyTo(d, 64);
        for (int i = 0; i < 5000; i++) d[4096 + i] = (byte)(i % 251);
        d[4096 + 56] = (byte)'A'; d[4096 + 57] = (byte)'R'; d[4096 + 58] = (byte)'M'; d[4096 + 59] = 0x64;
        for (int i = 0; i < 100; i++) d[4096 + 8192 + i] = 7;
        return d;
    }

    [Fact]
    public void ParsesAndExtractsBootImg()
    {
        var data = BootImg();
        var img = AndroidBootImage.Parse(new MemoryStream(data));
        Assert.NotNull(img);
        Assert.Equal(5000u, img.KernelSize); Assert.Equal(100u, img.RamdiskSize);
        Assert.Equal(4096 + 8192, img.RamdiskOffset);
        Assert.Contains("androidboot.hardware=x", img.Cmdline);
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string k, r;
        var kind = img.Extract(new MemoryStream(data), dir, out k, out r);
        Assert.Equal("arm64", kind);
        Assert.Equal(5000, new FileInfo(k).Length); Assert.Equal(100, new FileInfo(r).Length);
        Assert.Equal(7, File.ReadAllBytes(r)[0]);
        Directory.Delete(dir, true);
        Assert.Null(AndroidBootImage.Parse(new MemoryStream(new byte[3000])));
    }

    [Fact]
    public void ClassifiesImages()
    {
        var d = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d);
        var boot = Path.Combine(d, "boot.img"); File.WriteAllBytes(boot, BootImg());
        var ipsw = Path.Combine(d, "x.ipsw"); File.WriteAllBytes(ipsw, new byte[] { (byte)'P', (byte)'K', 3, 4, 0, 0, 0, 0 });
        var sparse = Path.Combine(d, "system.img"); File.WriteAllBytes(sparse, new byte[] { 0x3A, 0xFF, 0x26, 0xED, 0, 0, 0, 0 });
        Assert.Equal(ImageKind.AndroidBoot, MobileImages.Classify(boot));
        Assert.Equal(ImageKind.Ipsw, MobileImages.Classify(ipsw));
        Assert.Equal(ImageKind.AndroidSparse, MobileImages.Classify(sparse));
        Assert.Equal(ImageKind.Iso, MobileImages.Classify("a.iso"));
        Directory.Delete(d, true);
        bool m; Assert.Equal("ios", Presets.Detect("iPhone1,1_1.0_1A543a_Restore.ipsw", null, out m).Id);
    }

    [Fact]
    public void CommasAreEscapedAndArmPlan()
    {
        var vm = new VmConfig { Name = "T", IsoPath = @"C:\x\a,b.vmdk" };
        var p = QemuLaunch.Build(vm, @"C:\q\qemu-system-x86_64.exe", false, s => true);
        Assert.Contains(p.Args, x => x.StartsWith(@"file=C:\x\a,,b.vmdk,format=vmdk"));
        var a = QemuLaunch.BuildAarch64(vm, @"C:\q\qemu-system-x86_64.exe", @"C:\k\kernel", @"C:\k\ramdisk", "x=1", s => true);
        Assert.Null(a.Error); Assert.True(a.CaptureStdout);
        Assert.EndsWith("qemu-system-aarch64.exe", a.Exe);
        Assert.Contains("virt", a.Args); Assert.Contains("stdio", a.Args);
        Assert.NotNull(QemuLaunch.BuildAarch64(vm, @"C:\q\q.exe", "k", null, "", s => false).Error);
    }
}


public class KernelKindTests
{
    [Fact]
    public void DetectsKernelKinds()
    {
        var z = new byte[640]; z[36] = 0x18; z[37] = 0x28; z[38] = 0x6F; z[39] = 0x01;
        Assert.Equal("zimage", AndroidBootImage.KernelKind(z));
        var m = new byte[640]; m[0] = 0x88; m[1] = 0x16; m[2] = 0x88; m[3] = 0x58;
        m[512 + 36] = 0x18; m[512 + 37] = 0x28; m[512 + 38] = 0x6F; m[512 + 39] = 0x01;
        Assert.Equal("mtk-zimage", AndroidBootImage.KernelKind(m));
        var g = new byte[640]; g[0] = 0x1F; g[1] = 0x8B;
        Assert.Equal("gzip", AndroidBootImage.KernelKind(g));
        Assert.Equal("other", AndroidBootImage.KernelKind(new byte[640]));
    }
}


public class SparseTests
{
    [Fact]
    public void SparseToRaw()
    {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write(0xED26FF3Au); w.Write((ushort)1); w.Write((ushort)0); w.Write((ushort)28); w.Write((ushort)12);
        w.Write(4096u); w.Write(4u); w.Write(3u); w.Write(0u);
        // chunk 1: raw, 1 блок
        w.Write((ushort)0xCAC1); w.Write((ushort)0); w.Write(1u); w.Write(12u + 4096u);
        var data = new byte[4096]; for (int i = 0; i < data.Length; i++) data[i] = (byte)(i % 200 + 1); w.Write(data);
        // chunk 2: fill 0xAB, 1 блок
        w.Write((ushort)0xCAC2); w.Write((ushort)0); w.Write(1u); w.Write(16u); w.Write(new byte[] { 0xAB, 0xAB, 0xAB, 0xAB });
        // chunk 3: don't care, 2 блоки
        w.Write((ushort)0xCAC3); w.Write((ushort)0); w.Write(2u); w.Write(12u);
        w.Flush(); ms.Position = 0;
        var dst = new MemoryStream();
        Assert.True(SparseImage.ToRaw(ms, dst));
        var raw = dst.ToArray();
        Assert.Equal(4u * 4096, (uint)raw.Length == 0 ? 0u : 4u * 4096);
        Assert.Equal(4 * 4096, raw.Length);
        Assert.Equal(data[10], raw[10]);
        Assert.Equal(0xAB, raw[4096 + 5]);
        Assert.Equal(0, raw[8192 + 7]);
        Assert.False(SparseImage.ToRaw(new MemoryStream(new byte[100]), new MemoryStream()));
    }

    [Fact]
    public void Arm32Plan()
    {
        var vm = new VmConfig { Name = "A", RamMb = 512 };
        var p = QemuLaunch.BuildAarch64(vm, @"C:\q\qemu-system-x86_64.exe", "zImage", null, "c", f => true, null, null, null, true);
        Assert.EndsWith("qemu-system-arm.exe", p.Exe);
        Assert.Contains("cortex-a15", p.Args);
        Assert.Contains("virt,highmem=off", p.Args);
    }

    [Fact]
    public void ArmPlanHasDisks()
    {
        var vm = new VmConfig { Name = "A", RamMb = 2048 };
        var p = QemuLaunch.BuildAarch64(vm, @"C:\q\qemu-system-x86_64.exe", "k", "r", "c", s => true, @"C:\v\system.raw", @"C:\v\vendor.raw", @"C:\v\d.qcow2");
        Assert.Contains("virtio-blk-pci,drive=system,serial=system", p.Args);
        Assert.Contains("virtio-blk-pci,drive=vendor,serial=vendor", p.Args);
        Assert.Contains("virtio-blk-pci,drive=userdata,serial=userdata", p.Args);
    }
}


public class KernelProbeTests
{
    [Fact]
    public void FindsDriversAndVersion()
    {
        var path = Path.Combine(Path.GetTempPath(), "kp_" + Guid.NewGuid().ToString("N") + ".bin");
        var data = new byte[5 << 20];
        var a = System.Text.Encoding.ASCII.GetBytes("xxLinux version 5.10.1-test (builder)\n");
        var b = System.Text.Encoding.ASCII.GetBytes("virtio_blk");
        Array.Copy(a, 0, data, 100, a.Length);
        Array.Copy(b, 0, data, (4 << 20) - 3, b.Length);   // на межі блоків
        File.WriteAllBytes(path, data);
        try
        {
            var r = KernelProbe.Scan(path);
            Assert.StartsWith("Linux version 5.10.1-test", r.Version);
            Assert.True(r.Features["virtio-blk"]);
            Assert.False(r.Features["UART PL011"]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ImportsVirtualBoxMachine()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vv_vbox_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var vbox = Path.Combine(dir, "t.vbox");
        File.WriteAllText(vbox, @"<?xml version=""1.0""?>
<VirtualBox xmlns=""http://www.virtualbox.org/"" version=""1.19-windows"">
 <Machine uuid=""{11111111-1111-1111-1111-111111111111}"" name=""Тест"" OSType=""Windows11_64"">
  <MediaRegistry><HardDisks>
   <HardDisk uuid=""{22222222-2222-2222-2222-222222222222}"" location=""disk.vdi"" format=""VDI"" type=""Normal""/>
  </HardDisks></MediaRegistry>
  <Hardware>
   <CPU count=""4""/><Memory RAMSize=""6144""/><Firmware type=""EFI""/>
   <StorageControllers><StorageController name=""SATA"" type=""AHCI"">
    <AttachedDevice type=""HardDisk"" port=""0"" device=""0""><Image uuid=""{22222222-2222-2222-2222-222222222222}""/></AttachedDevice>
   </StorageController></StorageControllers>
  </Hardware>
 </Machine>
</VirtualBox>");
        var r = Compat.Import(vbox);
        Assert.Null(r.Error);
        Assert.Equal("win11", r.Vm.Preset);
        Assert.Equal(6144, r.Vm.RamMb);
        Assert.Equal(4, r.Vm.Cpus);
        Assert.True(r.Vm.Uefi);
        Assert.Equal(Path.Combine(dir, "disk.vdi"), r.Vm.DiskFile);
        Assert.Equal("vdi", QemuLaunch.ImageFormat(r.Vm.DiskFile));
    }

    [Fact]
    public void ImportsVmwareMachine()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vv_vmx_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var vmx = Path.Combine(dir, "t.vmx");
        File.WriteAllText(vmx, ".encoding = \"UTF-8\"\ndisplayName = \"Ubuntu\"\nguestOS = \"ubuntu-64\"\nmemsize = \"2048\"\nnumvcpus = \"2\"\nfirmware = \"efi\"\nsata0:0.present = \"TRUE\"\nsata0:0.fileName = \"u.vmdk\"\nsata0:1.fileName = \"x.iso\"\n");
        var r = Compat.Import(vmx);
        Assert.Null(r.Error);
        Assert.Equal("linux", r.Vm.Preset);
        Assert.Equal(2048, r.Vm.RamMb);
        Assert.True(r.Vm.Uefi);
        Assert.Equal(Path.Combine(dir, "u.vmdk"), r.Vm.DiskFile);
    }

    [Fact]
    public void ImportRejectsUnknownFile()
    {
        Assert.NotNull(Compat.Import("x.txt").Error);
    }
}
