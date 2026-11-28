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
