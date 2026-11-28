// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.UI.Xaml;
using Windows.UI;
using VibedVM.Core;

namespace VibedVM.App
{
    internal sealed class Palette
    {
        public Color Bg, Card, CardAlt, Text, TextDim, Accent, OnAccent, AccentContainer, OnAccentContainer, Outline;
        public double CardRadius = 24, ButtonRadius = 22;
        public bool Mica, Dark;
        public string Font = "Segoe UI Variable";

        static Color C(Rgb r) { return Color.FromArgb(255, r.R, r.G, r.B); }
        static Color C(uint v) { return Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v); }

        public static bool SystemDark()
        {
            return Application.Current.RequestedTheme == ApplicationTheme.Dark;
        }

        public static Palette Md3(Rgb seed, bool dark)
        {
            var s = Scheme.Create(seed, dark);
            return new Palette
            {
                Bg = C(s.Surface), Card = C(s.SurfaceContainer), CardAlt = C(s.SurfaceVariant),
                Text = C(s.OnSurface), TextDim = C(s.OnSurfaceVariant), Outline = C(s.Outline),
                Accent = C(s.Primary), OnAccent = C(s.OnPrimary),
                AccentContainer = C(s.PrimaryContainer), OnAccentContainer = C(s.OnPrimaryContainer),
                CardRadius = 28, ButtonRadius = 24, Font = "Segoe UI Variable Display", Dark = dark
            };
        }

        public static Palette Win11(bool dark)
        {
            return dark
                ? new Palette { Bg = C(0x202020), Card = C(0x2B2B2B), CardAlt = C(0x373737), Text = C(0xFFFFFF), TextDim = C(0xC5C5C5), Outline = C(0x5A5A5A),
                    Accent = C(0x60CDFF), OnAccent = C(0x00263A), AccentContainer = C(0x0A3A55), OnAccentContainer = C(0xFFFFFF), CardRadius = 8, ButtonRadius = 4, Mica = true, Dark = true }
                : new Palette { Bg = C(0xF3F3F3), Card = C(0xFFFFFF), CardAlt = C(0xEDEDED), Text = C(0x1A1A1A), TextDim = C(0x5C5C5C), Outline = C(0xB0B0B0),
                    Accent = C(0x0067C0), OnAccent = C(0xFFFFFF), AccentContainer = C(0xCCE4F7), OnAccentContainer = C(0x001F3A), CardRadius = 8, ButtonRadius = 4, Mica = true };
        }
    }
}
