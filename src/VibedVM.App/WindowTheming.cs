// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;
using Windows.UI;

namespace VibedVM.App
{
    /// <summary>Фарбує заголовок чужого вікна (вікно QEMU) у кольори теми — працює на Windows 11 (build 22000+).</summary>
    internal static class WindowTheming
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        static int Cref(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

        public static void Apply(IntPtr hwnd, Color caption, Color text, Color border, bool dark)
        {
            int d = dark ? 1 : 0;
            int cap = Cref(caption), tx = Cref(text), bd = Cref(border);
            DwmSetWindowAttribute(hwnd, 20, ref d, 4);    // USE_IMMERSIVE_DARK_MODE
            DwmSetWindowAttribute(hwnd, 35, ref cap, 4);  // CAPTION_COLOR
            DwmSetWindowAttribute(hwnd, 36, ref tx, 4);   // TEXT_COLOR
            DwmSetWindowAttribute(hwnd, 34, ref bd, 4);   // BORDER_COLOR
        }
    }
}
