// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using VibedVM.Core;

namespace VibedVM.App
{
    internal static class QemuService
    {
        public static string Detect(string hint)
        {
            string extra = null;
            try { if (!string.IsNullOrEmpty(hint)) extra = Path.GetDirectoryName(hint); } catch { }
            var dirs = QemuLocator.CandidateDirs(
                Environment.GetEnvironmentVariable("PATH"),
                Environment.GetEnvironmentVariable("ProgramFiles"),
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetEnvironmentVariable("LOCALAPPDATA"),
                extra);
            return QemuLocator.Find(dirs, File.Exists);
        }

        /// <summary>Пошук із прогресом (i, усього, поточний каталог); кожна перевірка має таймаут, щоб мережеві диски не гальмували.</summary>
        public static async Task<string> DetectAsync(string hint, Action<int, int, string> progress)
        {
            string extra = null;
            try { if (!string.IsNullOrEmpty(hint)) extra = Path.GetDirectoryName(hint); } catch { }
            var dirs = QemuLocator.CandidateDirs(
                Environment.GetEnvironmentVariable("PATH"),
                Environment.GetEnvironmentVariable("ProgramFiles"),
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetEnvironmentVariable("LOCALAPPDATA"),
                extra).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            for (int i = 0; i < dirs.Count; i++)
            {
                progress(i, dirs.Count, dirs[i]);
                string p;
                try { p = Path.Combine(dirs[i].Trim().Trim('"'), QemuLocator.Exe); } catch { continue; }
                var t = Task.Run(() => { try { return File.Exists(p); } catch { return false; } });
                if (await Task.WhenAny(t, Task.Delay(1500)) == t && t.Result) { progress(dirs.Count, dirs.Count, p); return p; }
            }
            progress(dirs.Count, dirs.Count, null);
            return null;
        }

        public static async Task<string> VersionAsync(string exe)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, "--version") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    var read = p.StandardOutput.ReadLineAsync();
                    var done = await Task.WhenAny(read, Task.Delay(4000));
                    if (done != read) { try { p.Kill(); } catch { } return null; }
                    return await read;
                }
            }
            catch { return null; }
        }

        /// <summary>Завантажує найновіший офіційний інсталятор QEMU для Windows і ставить його (потрібен дозвіл адміністратора).</summary>
        public static async Task<string> InstallAsync(Action<double> progress, Action<string> status)
        {
            using (var http = new HttpClient())
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("VibedVM");
                status("Шукаю найновіший інсталятор…");
                var html = await http.GetStringAsync(QemuInstaller.IndexUrl);
                var name = QemuInstaller.ParseLatest(html);
                if (name == null) throw new InvalidOperationException("На сторінці qemu.weilnetz.de не знайдено інсталятор.");
                var tmp = Path.Combine(Path.GetTempPath(), name);
                status("Завантажую " + name + "…");
                using (var resp = await http.GetAsync(QemuInstaller.IndexUrl + name, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? -1;
                    using (var src = await resp.Content.ReadAsStreamAsync())
                    using (var dst = File.Create(tmp))
                    {
                        var buf = new byte[81920]; long done = 0; int n;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n); done += n;
                            if (total > 0) progress(done * 100.0 / total);
                        }
                    }
                }
                status("Встановлюю QEMU (підтвердь запит Windows)…");
                try
                {
                    var psi = new ProcessStartInfo(tmp, "/S") { UseShellExecute = true, Verb = "runas" };
                    using (var p = Process.Start(psi)) await p.WaitForExitAsync();
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    throw new InvalidOperationException("Встановлення скасовано (запит адміністратора відхилено).");
                }
                finally { try { File.Delete(tmp); } catch { } }
            }
            return Detect(null);
        }
    }
}
