// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace VibedVM.Core
{
    public readonly struct Rgb
    {
        public readonly byte R, G, B;
        public Rgb(byte r, byte g, byte b) { R = r; G = g; B = b; }
        public uint ToUInt() { return 0xFF000000u | ((uint)R << 16) | ((uint)G << 8) | B; }
        public static Rgb FromUInt(uint v) { return new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); }
        public override string ToString() { return "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2"); }
    }

    /// <summary>Спрощена тональна палітра у дусі Material 3 (не точний HCT, а HSL-наближення).</summary>
    public sealed class Scheme
    {
        public Rgb Primary, OnPrimary, PrimaryContainer, OnPrimaryContainer;
        public Rgb Secondary, SecondaryContainer, OnSecondaryContainer;
        public Rgb Surface, SurfaceContainer, SurfaceVariant, OnSurface, OnSurfaceVariant, Outline;
        public bool Dark;

        public static Scheme Create(Rgb seed, bool dark)
        {
            double h, s, l;
            ColorMath.ToHsl(seed, out h, out s, out l);
            // надто сірі шпалери -> трохи насичення, щоб схема не була мертвою
            double sat = Math.Max(0.35, Math.Min(0.75, s));
            double neutral = 0.10;
            Func<double, double, Rgb> tone = (hue, t) => ColorMath.AtTone(hue, sat, t);
            Func<double, Rgb> neu = t => ColorMath.AtTone(h, neutral, t);
            double h2 = (h + 40) % 360;
            Func<double, Rgb> sec = t => ColorMath.AtTone(h2, Math.Max(0.2, sat * 0.5), t);
            var sc = new Scheme { Dark = dark };
            if (dark)
            {
                sc.Primary = tone(h, 78); sc.OnPrimary = tone(h, 18);
                sc.PrimaryContainer = tone(h, 30); sc.OnPrimaryContainer = tone(h, 90);
                sc.Secondary = sec(78); sc.SecondaryContainer = sec(30); sc.OnSecondaryContainer = sec(90);
                sc.Surface = neu(8); sc.SurfaceContainer = neu(14); sc.SurfaceVariant = neu(22);
                sc.OnSurface = neu(92); sc.OnSurfaceVariant = neu(78); sc.Outline = neu(58);
            }
            else
            {
                sc.Primary = tone(h, 38); sc.OnPrimary = tone(h, 100);
                sc.PrimaryContainer = tone(h, 90); sc.OnPrimaryContainer = tone(h, 12);
                sc.Secondary = sec(40); sc.SecondaryContainer = sec(90); sc.OnSecondaryContainer = sec(12);
                sc.Surface = neu(98); sc.SurfaceContainer = neu(94); sc.SurfaceVariant = neu(90);
                sc.OnSurface = neu(10); sc.OnSurfaceVariant = neu(30); sc.Outline = neu(50);
            }
            return sc;
        }
    }

    public static class ColorMath
    {
        public static void ToHsl(Rgb c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2; double d = max - min;
            if (d < 1e-9) { h = 0; s = 0; return; }
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = ((g - b) / d + (g < b ? 6 : 0));
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h *= 60;
        }

        public static Rgb FromHsl(double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 360.0;
            double r, g, b;
            if (s < 1e-9) { r = g = b = l; }
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
                r = Hue(p, q, h + 1.0 / 3); g = Hue(p, q, h); b = Hue(p, q, h - 1.0 / 3);
            }
            return new Rgb(To8(r), To8(g), To8(b));
        }

        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }

        static byte To8(double v) { return (byte)Math.Max(0, Math.Min(255, Math.Round(v * 255))); }

        /// <summary>Колір заданого відтінку/насиченості з «тоном» як у M3 (тон = світлота L*, тобто задає відносну яскравість).</summary>
        public static Rgb AtTone(double hue, double sat, double tone)
        {
            double t = Math.Max(0, Math.Min(100, tone));
            double y = t > 8 ? Math.Pow((t + 16) / 116.0, 3) : t / 903.3;
            double lo = 0, hi = 1;
            for (int i = 0; i < 24; i++)
            {
                double mid = (lo + hi) / 2;
                if (Luminance(FromHsl(hue, sat, mid)) < y) lo = mid; else hi = mid;
            }
            return FromHsl(hue, sat, (lo + hi) / 2);
        }

        public static double Luminance(Rgb c)
        {
            Func<byte, double> f = v => { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }

        public static double Contrast(Rgb a, Rgb b)
        {
            double la = Luminance(a), lb = Luminance(b);
            double hi = Math.Max(la, lb), lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }

        /// <summary>Вибирає «головний» колір із пікселів BGRA: перевага насиченим, не надто темним/світлим.</summary>
        public static Rgb SeedFromBgra(byte[] bgra, int width, int height)
        {
            double wr = 0, wg = 0, wb = 0, wsum = 0;
            double ar = 0, ag = 0, ab = 0; int n = 0;
            for (int i = 0; i + 3 < bgra.Length && n < width * height; i += 4, n++)
            {
                byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                ar += r; ag += g; ab += b;
                double h, s, l; ToHsl(new Rgb(r, g, b), out h, out s, out l);
                double w = s * s * (1 - Math.Abs(l - 0.5) * 1.6);
                if (w <= 0) continue;
                wr += r * w; wg += g * w; wb += b * w; wsum += w;
            }
            if (n == 0) return new Rgb(0x67, 0x50, 0xA4);
            if (wsum < 1e-6) return new Rgb((byte)(ar / n), (byte)(ag / n), (byte)(ab / n));
            return new Rgb((byte)(wr / wsum), (byte)(wg / wsum), (byte)(wb / wsum));
        }
    }
}
