// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VibedVM.Core;
using Windows.UI;

namespace VibedVM.App
{
    public sealed partial class SetupWindow
    {
        readonly string _vmsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VibedVM", "vms.json");
        List<VmConfig> _vms;

        // ---- стан майстра ----
        int _wz = 1;
        VmConfig _vm;
        long _hostRam, _hostCpus;
        OsPreset _preset;
        bool _presetMatched, _userPickedPreset;
        string _isoLabel, _wzError, _wzBusy;

        // ---------- список ВМ ----------
        UIElement VmListPage()
        {
            if (_vms == null) _vms = VmStore.Load(_vmsPath);
            bool big = _s.Layout != "vmware";
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var sp = new StackPanel { Spacing = 14 };
            sp.Children.Add(T("VibedVM", 34, true));
            if (!string.IsNullOrEmpty(_updMsg)) sp.Children.Add(T(_updMsg, 13, false, true));

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            bar.Children.Add(ToolButton("\uE710", "Створити ВМ", big, () => Go(Step.NewVm), true));
            bar.Children.Add(ToolButton("\uE8B5", "Імпорт VirtualBox / VMware", big, () => _ = ImportForeignAsync(), false));
            bar.Children.Add(ToolButton("\uE713", "Налаштування", big, () => Go(Step.Settings), false));
            sp.Children.Add(bar);

            if (_vms.Count == 0)
            {
                sp.Children.Add(T("Тут поки порожньо. Натисни «Створити ВМ», щоб почати.", 16, false, true));
            }
            else
            {
                var wrap = new StackPanel { Spacing = 0 };
                foreach (var vm in _vms)
                {
                    var v = vm;
                    var c = new StackPanel { Spacing = 10 };
                    var info = new StackPanel { Spacing = 2 };
                    info.Children.Add(T(v.Name, 17, true));
                    info.Children.Add(T(PresetName(v.Preset) + " · " + v.RamMb + " МБ · диск " + v.DiskGb + " ГБ · " + v.Cpus + " ядер", 13, false, true));
                    if (!string.IsNullOrEmpty(v.IsoPath)) info.Children.Add(T(v.IsoPath, 12, false, true));
                    if (_running.ContainsKey(v.Id)) info.Children.Add(T("Працює", 13, true));
                    string note;
                    if (_vmNotes.TryGetValue(v.Id, out note)) info.Children.Add(T(note, 12));
                    c.Children.Add(info);
                    var acts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                    bool running = _running.ContainsKey(v.Id);
                    if (running) acts.Children.Add(Btn("Зупинити", () => StopVm(v), true));
                    else acts.Children.Add(Btn("Запустити", () => _ = LaunchVmAsync(v, false), true));
                    acts.Children.Add(Btn("Налаштування ВМ", () => { StartEdit(v); Go(Step.EditVm); }, false, !running));
                    acts.Children.Add(Btn("Прибрати", () => { _vms.Remove(v); VmStore.Save(_vmsPath, _vms); Render(); }, false, !running));
                    c.Children.Add(acts);
                    wrap.Children.Add(Tile(c, false, true, () => { }, 620));
                }
                sp.Children.Add(wrap);
                sp.Children.Add(new TextBlock { Text = "Після встановлення ОС відкрий «Налаштування ВМ» і вимкни підключення образу, щоб ВМ завантажувалась з диска.", FontSize = 13 * K, Foreground = B(_p.TextDim), TextWrapping = TextWrapping.Wrap, MaxWidth = 620 * K });
            }
            Grid.SetColumn(sp, 0); grid.Children.Add(sp);
            var panel = LogPanel(); ((FrameworkElement)panel).Margin = new Thickness(24 * K, 0, 0, 0);
            Grid.SetColumn((FrameworkElement)panel, 1); grid.Children.Add(panel);
            return grid;
        }

        // ---------- логи ----------
        readonly List<string> _detLog = new List<string>();
        readonly List<string> _vmLog = new List<string>();
        bool _showVmLog;
        string _updMsg = "";
        TextBlock _logBlock;
        ScrollViewer _logScroll;

        string LogText()
        {
            var l = (_showVmLog && _s.DevMode) ? _vmLog : _detLog;
            if (l.Count == 0) return (_showVmLog && _s.DevMode) ? "Поки порожньо. Тут з'являтиметься вивід QEMU." : "Поки порожньо. Тут з'являтимуться події розумного режиму.";
            return string.Join("\n", l);
        }

        void AddLog(List<string> l, string msg)
        {
            l.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + msg);
            if (l.Count > 500) l.RemoveRange(0, l.Count - 500);
            if (_step == Step.Main && _logBlock != null)
            {
                _logBlock.Text = LogText();
                try { _logScroll.UpdateLayout(); _logScroll.ChangeView(null, _logScroll.ScrollableHeight, null); } catch { }
            }
        }

        void DetLog(string msg) { AddLog(_detLog, msg); }

        UIElement LogPanel()
        {
            var b = new Border { Background = B(_p.Card), CornerRadius = new CornerRadius(_p.CardRadius * 0.6), Padding = new Thickness(16 * K), MinWidth = 320 * K, VerticalAlignment = VerticalAlignment.Top };
            var st = new StackPanel { Spacing = 8 };
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bool vmMode = _showVmLog && _s.DevMode;
            head.Children.Add(T(vmMode ? "Логи ВМ" : "Логи детектора", 16, true));
            if (_s.DevMode)
            {
                var tg = new ToggleSwitch { IsOn = _showVmLog, OnContent = "Логи ВМ", OffContent = "Логи ВМ", MinWidth = 0 };
                tg.Toggled += (s2, e2) => { if (_showVmLog != tg.IsOn) { _showVmLog = tg.IsOn; Render(); } };
                Grid.SetColumn(tg, 1); head.Children.Add(tg);
            }
            st.Children.Add(head);
            _logBlock = new TextBlock { Text = LogText(), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12 * K, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Foreground = B(_p.TextDim) };
            _logScroll = new ScrollViewer { Content = _logBlock, MaxHeight = 520 * K, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            st.Children.Add(_logScroll);
            st.Children.Add(Btn("Очистити", () => { (vmMode ? _vmLog : _detLog).Clear(); Render(); }, false));
            b.Child = st;
            return b;
        }

        // ---------- оновлення QEMU ----------
        async Task QemuUpdateAsync(bool manual)
        {
            try
            {
                if (_running.Count > 0) { if (manual) { _updMsg = "Зупини ВМ перед оновленням QEMU."; RefreshMain(); } return; }
                var exe = _s.QemuPath ?? _qPath;
                if (exe == null || !File.Exists(exe)) exe = QemuService.Detect(null);
                if (exe == null) { if (manual) { _updMsg = "QEMU не знайдено."; RefreshMain(); } return; }
                if (manual) { _updMsg = "QEMU: перевіряю оновлення…"; RefreshMain(); }
                string html;
                using (var http = new System.Net.Http.HttpClient())
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("VibedVM");
                    html = await http.GetStringAsync(QemuInstaller.IndexUrl);
                }
                var name = QemuInstaller.ParseLatest(html);
                if (name == null) { if (manual) { _updMsg = "Не вдалося визначити найновішу збірку QEMU."; RefreshMain(); } return; }
                var exeDate = File.GetLastWriteTime(exe);
                if (!QemuInstaller.IsNewer(name, exeDate))
                {
                    _updMsg = manual ? "QEMU вже актуальний." : "";
                    DetLog("QEMU: оновлень немає (" + name + ").");
                    RefreshMain(); return;
                }
                DetLog("QEMU: знайдено новішу збірку " + name + ", оновлюю.");
                _updMsg = "QEMU: знайдено новішу збірку, оновлюю…"; RefreshMain();
                var path = await QemuService.InstallAsync(x => { }, m => { _updMsg = "QEMU: " + m; RefreshMain(); });
                _updMsg = path != null ? "QEMU оновлено." : "Не вдалося оновити QEMU.";
                DetLog(_updMsg);
                if (path != null) { _qPath = path; _s.QemuPath = path; _s.Save(_settingsPath); }
            }
            catch (Exception ex) { _updMsg = "Оновлення QEMU: " + ex.Message; DetLog(_updMsg); }
            RefreshMain();
        }

        void RefreshMain() { if (_step == Step.Main) Render(); }

        // ---------- безпечні межі ----------
        long SafeRamMax(long total)
        {
            long m = _s.DevMode ? total - 1024 : total / 2;
            return Math.Max(512, m / 128 * 128);
        }

        int CoresMax() { int n = (int)Math.Max(1, _hostCpus); return _s.DevMode ? n : Math.Max(1, n / 2); }

        UIElement ToolButton(string glyph, string text, bool big, Action click, bool filled)
        {
            if (!big) return Btn(text, click, filled);
            var b = Btn("", click, filled);
            var fg = new SolidColorBrush(filled ? _p.OnAccent : _p.Text);
            var st = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
            st.Children.Add(new FontIcon { Glyph = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 26 * K, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center });
            var tx = T(text, 13, true); tx.Foreground = fg; tx.HorizontalAlignment = HorizontalAlignment.Center;
            st.Children.Add(tx);
            b.Content = st; b.Padding = new Thickness(22 * K, 12 * K, 22 * K, 12 * K); b.MinWidth = 120 * K;
            return b;
        }

        static string PresetName(string id)
        {
            foreach (var p in Presets.All) if (p.Id == id) return p.Name;
            return id;
        }

        // ---------- майстер створення ----------
        void StartWizard()
        {
            _wz = 1;
            _vm = new VmConfig();
            _preset = null; _presetMatched = false; _userPickedPreset = false; _isoLabel = null; _wzError = null; _wzBusy = null;
            _hostRam = HostInfo.TotalRamMb();
            _hostCpus = Environment.ProcessorCount;
            _vm.Cpus = (int)Math.Min(2, _hostCpus);
        }

        UIElement WizardPage()
        {
            var sp = new StackPanel { Spacing = 14, MaxWidth = 900 * K, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(T("Нова віртуальна машина · крок " + _wz + " з " + WzTotal, 13, false, true));
            switch (_wz)
            {
                case 1: WzName(sp); break;
                case 2: WzIso(sp); break;
                case 3: WzSpecs(sp, false); break;
                default: WzExtra(sp); break;
            }
            if (!string.IsNullOrEmpty(_wzError)) sp.Children.Add(T(_wzError, 14));
            if (!string.IsNullOrEmpty(_wzBusy)) { sp.Children.Add(T(_wzBusy, 14, false, true)); sp.Children.Add(new ProgressBar { IsIndeterminate = true }); }
            return sp;
        }

        int WzTotal { get { return _s.SmartMode == "perVm" ? 4 : 3; } }

        void WzExtra(StackPanel sp)
        {
            sp.Children.Add(T("Додатково", 30, true));
            sp.Children.Add(T("Розумне розпізнавання і виправлення помилок для цієї ВМ.", 15, false, true));
            var t = new ToggleSwitch { Header = "Розумний режим", IsOn = _vm.Smart, OnContent = "Увімкнено", OffContent = "Вимкнено" };
            t.Toggled += (s, e) => _vm.Smart = t.IsOn;
            sp.Children.Add(t);
        }

        bool SmartFor(VmConfig vm) { return _s.SmartMode == "on" || (_s.SmartMode == "perVm" && vm.Smart); }

        void WizardFooter(StackPanel left, StackPanel right)
        {
            if (_wz > 1) left.Children.Add(Btn("Назад", () => { _wzError = null; _wz--; Render(); }, false));
            if (_wz == WzTotal) right.Children.Add(Btn("Створити ВМ", () => _ = CreateVmAsync(), true, _wzBusy == null));
            else right.Children.Add(Btn("Далі", WizardNext));
        }

        void WizardNext()
        {
            _wzError = null;
            if (_wz == 1 && string.IsNullOrWhiteSpace(_vm.Name)) { _wzError = "Вкажи назву ВМ."; Render(); return; }
            if (_wz == 2 && (string.IsNullOrEmpty(_vm.IsoPath) || !File.Exists(_vm.IsoPath))) { _wzError = "Обери файл образу ОС (ISO, IMG тощо)."; Render(); return; }
            if (_wz == 2) PrepareSpecs();
            _wz++; Render();
        }

        TextBox Box(string value, Action<string> changed, string placeholder = null)
        {
            var tb = new TextBox { Text = value ?? "", PlaceholderText = placeholder ?? "", FontSize = 16 * K, Padding = new Thickness(14 * K, 10 * K, 14 * K, 10 * K), CornerRadius = new CornerRadius(_p.ButtonRadius * 0.6) };
            tb.TextChanged += (s, e) => changed(tb.Text);
            return tb;
        }

        void WzName(StackPanel sp)
        {
            sp.Children.Add(T("Вкажи назву ВМ", 30, true));
            sp.Children.Add(T("Наприклад: «Windows 11 для тестів» або «Ubuntu».", 15, false, true));
            sp.Children.Add(Box(_vm.Name, v => _vm.Name = v, "Назва"));
        }

        void WzIso(StackPanel sp)
        {
            sp.Children.Add(T("Обери ISO чи інший формат для твоєї ВМ", 30, true));
            sp.Children.Add(T("Підійде .iso, .img, .vhd/.vhdx, .qcow2, .vmdk. VibedVM сам спробує впізнати систему.", 15, false, true));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row.Children.Add(Btn("Обрати файл…", () => _ = PickIsoAsync()));
            row.Children.Add(Btn("Завантажити образ ОС", OpenOsDownloader, false));
            sp.Children.Add(row);
            sp.Children.Add(T(string.IsNullOrEmpty(_vm.IsoPath) ? "Файл не обрано." : _vm.IsoPath, 14, false, true));
            if (_preset != null)
                sp.Children.Add(T(_presetMatched ? "Виявлено: " + _preset.Name + (_isoLabel != null ? "  (мітка тома: " + _isoLabel + ")" : "") : "Систему не впізнано — буде загальний набір налаштувань, його можна змінити на наступному кроці.", 15, true));
        }

        void WzSpecs(StackPanel sp, bool edit)
        {
            if (!edit) sp.Children.Add(T("Обери характеристики твоєї ВМ", 30, true));
            if (_presetMatched)
                sp.Children.Add(T("Виявлено " + _preset.Name + " — підібрано найкращі налаштування. " + (_preset.Note ?? ""), 15, true));
            else
                sp.Children.Add(T("Систему не впізнано, обрано загальний пресет. Налаштуй вручну.", 15, false, true));

            // пресет
            var pc = new ComboBox { Width = 380 * K, Header = "Пресет" };
            int sel = 0, i = 0;
            foreach (var pr in Presets.All) { pc.Items.Add(pr.Name); if (_preset != null && pr.Id == _preset.Id) sel = i; i++; }
            pc.SelectedIndex = sel;
            pc.SelectionChanged += (s, e) =>
            {
                if (pc.SelectedIndex < 0 || Presets.All[pc.SelectedIndex].Id == _preset.Id) return;
                _preset = Presets.All[pc.SelectedIndex]; _presetMatched = true; _userPickedPreset = true; ApplyPreset(); Render();
            };
            sp.Children.Add(pc);

            // RAM
            long total = _hostRam > 0 ? _hostRam : 8192;
            long max = SafeRamMax(total);
            var ramLabel = new TextBlock { FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            Action upd = () =>
            {
                double r = _vm.RamMb / (double)total;
                ramLabel.Foreground = new SolidColorBrush(r <= 0.5 ? Color.FromArgb(255, 60, 179, 113) : r <= 0.75 ? Color.FromArgb(255, 240, 160, 40) : Color.FromArgb(255, 230, 70, 70));
                ramLabel.Text = _vm.RamMb + " МБ (" + (_vm.RamMb / 1024.0).ToString("0.0") + " ГБ)" + (r > 0.75 ? " — забагато для цього ПК" : r > 0.5 ? " — вище половини ПК" : "");
            };
            sp.Children.Add(T("Оперативна пам'ять. Усього на комп'ютері: " + (total / 1024.0).ToString("0.0") + " ГБ" + (_s.DevMode ? "" : " · безпечний максимум " + (max / 1024.0).ToString("0.0") + " ГБ"), 15, true));
            if (!_s.DevMode) sp.Children.Add(T("Обмеження знімає режим розробника в налаштуваннях VibedVM.", 12, false, true));
            var sl = new Slider { Minimum = 128, Maximum = max, StepFrequency = 128, Value = Math.Min(Math.Max(_vm.RamMb, 128), max) };
            sl.ValueChanged += (s, e) => { _vm.RamMb = (int)sl.Value; upd(); };
            _vm.RamMb = (int)sl.Value; upd();
            sp.Children.Add(sl); sp.Children.Add(ramLabel);

            if (!edit)
            {
                // диск
                sp.Children.Add(T("Розмір диска ВМ, ГБ", 15, true));
                sp.Children.Add(NumField(_vm.DiskGb, 1, 4096, 5, n => _vm.DiskGb = n));

                // розташування
                sp.Children.Add(T("Де зберігати ВМ", 15, true));
                if (string.IsNullOrEmpty(_vm.Dir)) _vm.Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "VibedVM", VmStore.SafeFolderName(_vm.Name));
                var dirRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                var dirBox = Box(_vm.Dir, v => _vm.Dir = v); dirBox.Width = 520 * K;
                dirRow.Children.Add(dirBox);
                dirRow.Children.Add(Btn("Обрати…", () => _ = PickFolderAsync(), false));
                sp.Children.Add(dirRow);
                sp.Children.Add(T(FreeSpaceText(_vm.Dir), 13, false, true));
            }
            else
            {
                sp.Children.Add(T("Диск: " + _vm.DiskGb + " ГБ, папка: " + _vm.Dir + " (змінити після створення поки не можна)", 14, false, true));
            }

            // ядра, BIOS/UEFI, TPM, гіпервізор, екран — в основних налаштуваннях
            sp.Children.Add(T("Ядра процесора (на ПК: " + _hostCpus + (_s.DevMode ? "" : ", безпечний максимум " + CoresMax()) + ")", 15, true));
            var cs = new Slider { Minimum = 1, Maximum = Math.Max(1, CoresMax()), StepFrequency = 1, Value = Math.Min(Math.Max(1, _vm.Cpus), Math.Max(1, CoresMax())) };
            _vm.Cpus = (int)cs.Value;
            var cl = T(_vm.Cpus + " яд.", 14, false, true);
            cs.ValueChanged += (s, e) => { _vm.Cpus = (int)cs.Value; cl.Text = _vm.Cpus + " яд."; };
            sp.Children.Add(cs); sp.Children.Add(cl);

            var fw = new ComboBox { Width = 380 * K, Header = "Прошивка" };
            fw.Items.Add("BIOS (класична)"); fw.Items.Add("UEFI");
            fw.SelectedIndex = _vm.Uefi ? 1 : 0;
            fw.SelectionChanged += (s, e) => _vm.Uefi = fw.SelectedIndex == 1;
            sp.Children.Add(fw);
            var tpm = new ToggleSwitch { Header = "Віртуальний TPM 2.0", IsOn = _vm.Tpm };
            tpm.Toggled += (s, e) => _vm.Tpm = tpm.IsOn;
            sp.Children.Add(tpm);

            var acc = new ComboBox { Width = 380 * K, Header = "Гіпервізор (прискорення ВМ)" };
            acc.Items.Add("Авто (WHPX, якщо доступний)"); acc.Items.Add("WHPX (Windows Hypervisor Platform)"); acc.Items.Add("Без прискорення (TCG, повільно)");
            acc.SelectedIndex = _vm.Accel == "whpx" ? 1 : _vm.Accel == "tcg" ? 2 : 0;
            acc.SelectionChanged += (s, e) => _vm.Accel = acc.SelectedIndex == 1 ? "whpx" : acc.SelectedIndex == 2 ? "tcg" : "auto";
            sp.Children.Add(acc);

            var res = new ComboBox { Width = 380 * K, Header = "Розмір екрана ВМ" };
            var sizes = new[] { new[] { 0, 0 }, new[] { 1280, 720 }, new[] { 1366, 768 }, new[] { 1600, 900 }, new[] { 1920, 1080 }, new[] { 2560, 1440 } };
            int si = 0;
            for (int i2 = 0; i2 < sizes.Length; i2++)
            {
                res.Items.Add(sizes[i2][0] == 0 ? "Авто" : sizes[i2][0] + " × " + sizes[i2][1]);
                if (sizes[i2][0] == _vm.Width && sizes[i2][1] == _vm.Height) si = i2;
            }
            res.SelectedIndex = si;
            res.SelectionChanged += (s, e) => { if (res.SelectedIndex >= 0) { _vm.Width = sizes[res.SelectedIndex][0]; _vm.Height = sizes[res.SelectedIndex][1]; } };
            sp.Children.Add(res);
        }

        // ---------- налаштування існуючої ВМ ----------
        VmConfig _editing;

        void StartEdit(VmConfig vm)
        {
            _editing = vm;
            _vm = System.Text.Json.JsonSerializer.Deserialize<VmConfig>(System.Text.Json.JsonSerializer.Serialize(vm));
            _hostRam = HostInfo.TotalRamMb(); _hostCpus = Environment.ProcessorCount;
            bool m; _preset = Presets.All[0]; foreach (var pr in Presets.All) if (pr.Id == _vm.Preset) _preset = pr;
            _presetMatched = true; _userPickedPreset = true; _wzError = null; _wzBusy = null;
        }

        UIElement EditVmPage()
        {
            var sp = new StackPanel { Spacing = 14, MaxWidth = 900 * K, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(T("Налаштування ВМ", 30, true));
            sp.Children.Add(T("Назва", 15, true));
            sp.Children.Add(Box(_vm.Name, v => _vm.Name = v, "Назва"));
            sp.Children.Add(T("Образ ОС", 15, true));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row.Children.Add(Btn("Змінити образ…", () => _ = PickIsoAsync(), false));
            sp.Children.Add(row);
            sp.Children.Add(T(string.IsNullOrEmpty(_vm.IsoPath) ? "Файл не обрано." : _vm.IsoPath, 13, false, true));
            var att = new ToggleSwitch { Header = "Підключити образ ОС (завантажуватись з нього)", IsOn = _vm.IsoAttached };
            att.Toggled += (s, e) => _vm.IsoAttached = att.IsOn;
            sp.Children.Add(att);
            if (_vm.Preset == Presets.Ios.Id)
            {
                sp.Children.Add(T("Емулятор iOS", 15, true));
                sp.Children.Add(T("Стандартний QEMU не вміє iPhone/iPod. Використовується окрема програма LightTouch або Un1box для Windows (форк QEMU, GPL-2.0): вкажи її LightTouch.cmd чи LightTouchWin.exe. Вона сама готує пристрій з прошивки. iPhone OS 1 у ній поки не стартує (білий екран); найкраще працюють iPod touch 2G (iOS 3.1.3/4.2.1).", 13, false, true));
                sp.Children.Add(Btn("Обрати програму…", () => _ = PickExternalAsync(), false));
                sp.Children.Add(T("програма: " + (string.IsNullOrEmpty(_vm.ExternalApp) ? "не обрано" : _vm.ExternalApp), 13, false, true));
            }
            if (_vm.Preset == Presets.Android.Id)
            {
                sp.Children.Add(T("Android ARM64 (експериментально)", 15, true));
                sp.Children.Add(T("GSI: «образ ОС» вище — файл ядра ARM64 (Image) або boot.img; тут — system.img (sparse чи raw) і за потреби vendor.img. Ядро можна вказати і кнопкою нижче.", 13, false, true));
                var r2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
                r2.Children.Add(Btn("system.img…", () => _ = PickImgAsync(true), false));
                r2.Children.Add(Btn("vendor.img…", () => _ = PickImgAsync(false), false));
                sp.Children.Add(r2);
                sp.Children.Add(T("system: " + (string.IsNullOrEmpty(_vm.SystemImage) ? "не обрано" : _vm.SystemImage), 13, false, true));
                sp.Children.Add(T("vendor: " + (string.IsNullOrEmpty(_vm.VendorImage) ? "не обрано" : _vm.VendorImage), 13, false, true));
                var a32 = new ToggleSwitch { Header = "32-бітний ARM (qemu-system-arm, для старих Android 4.x–8)", IsOn = _vm.Arm32 };
                a32.Toggled += (s, e) => _vm.Arm32 = a32.IsOn;
                sp.Children.Add(a32);
                var r3 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
                r3.Children.Add(Btn("Своє ядро (zImage)…", () => _ = PickKernelAsync(), false));
                sp.Children.Add(r3);
                sp.Children.Add(T("ядро: " + (string.IsNullOrEmpty(_vm.KernelImage) ? "із boot.img" : _vm.KernelImage), 13, false, true));
                sp.Children.Add(Box(_vm.KernelArgs ?? "", v => _vm.KernelArgs = v, "Додаткові параметри ядра (необов'язково)"));
            }
            if (_s.SmartMode == "perVm")
            {
                var sm = new ToggleSwitch { Header = "Розумний режим для цієї ВМ", IsOn = _vm.Smart, OnContent = "Увімкнено", OffContent = "Вимкнено" };
                sm.Toggled += (s, e) => _vm.Smart = sm.IsOn;
                sp.Children.Add(sm);
            }
            WzSpecs(sp, true);
            if (!string.IsNullOrEmpty(_wzError)) sp.Children.Add(T(_wzError, 14));
            return sp;
        }

        void SaveEdit()
        {
            if (string.IsNullOrWhiteSpace(_vm.Name)) { _wzError = "Вкажи назву ВМ."; Render(); return; }
            int i = _vms.IndexOf(_editing);
            if (i >= 0) _vms[i] = _vm;
            VmStore.Save(_vmsPath, _vms);
            Go(Step.Main);
        }

        UIElement NumField(int value, int min, int max, int step, Action<int> changed)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Left };
            var tb = new TextBox { Text = value.ToString(), Width = 130 * K, FontSize = 16 * K, Padding = new Thickness(14 * K, 10 * K, 14 * K, 10 * K), VerticalAlignment = VerticalAlignment.Center };
            bool busy = false;
            Action<int> set = n =>
            {
                n = Math.Max(min, Math.Min(max, n));
                busy = true; tb.Text = n.ToString(); busy = false; changed(n);
            };
            tb.TextChanged += (s, e) =>
            {
                if (busy) return;
                int n; if (int.TryParse(tb.Text, out n)) changed(Math.Max(min, Math.Min(max, n)));
            };
            tb.LostFocus += (s, e) => { int n; if (!int.TryParse(tb.Text, out n)) n = value; set(n); };
            row.Children.Add(tb);
            row.Children.Add(Btn("−", () => { int n; int.TryParse(tb.Text, out n); set(n - step); }, false));
            row.Children.Add(Btn("+", () => { int n; int.TryParse(tb.Text, out n); set(n + step); }, false));
            return row;
        }

        string FreeSpaceText(string dir)
        {
            try
            {
                var root = Path.GetPathRoot(dir);
                if (string.IsNullOrEmpty(root)) return "";
                var free = new DriveInfo(root).AvailableFreeSpace / (1024.0 * 1024 * 1024);
                return "Вільно на диску " + root + ": " + free.ToString("0.0") + " ГБ" + (free < _vm.DiskGb ? " — менше, ніж розмір диска ВМ" : "");
            }
            catch { return ""; }
        }

        // ---------- запуск ----------
        readonly Dictionary<string, Process> _running = new Dictionary<string, Process>();
        readonly Dictionary<string, string> _vmNotes = new Dictionary<string, string>();

        void StopVm(VmConfig vm)
        {
            Process p;
            if (_running.TryGetValue(vm.Id, out p)) { try { p.Kill(true); } catch { } }
        }

        async Task LaunchVmAsync(VmConfig vm, bool forceTcg, bool dropScreen = false)
        {
            bool smart = SmartFor(vm);
            _vmNotes.Remove(vm.Id);
            DetLog("Запуск «" + vm.Name + "». Розумний режим: " + (smart ? "увімкнено" : "вимкнено") + (forceTcg ? ", без WHPX" : "") + (dropScreen ? ", без розміру екрана" : "") + ".");
            if (vm.Preset == Presets.Ios.Id)
            {
                if (string.IsNullOrEmpty(vm.ExternalApp) || !File.Exists(vm.ExternalApp))
                {
                    _vmNotes[vm.Id] = "Не вказано емулятор iOS — деталі в логах.";
                    DetLog("iOS не запускається в стандартному QEMU. Відкрий налаштування ВМ і вкажи LightTouch (або Un1box) для Windows — окрему програму на основі форку QEMU. Її збірки: github.com/KlugKlugTG/Un1box (релізи) та github.com/blake-lucas/LightTouch (релізи). Прошивку (.ipsw) вона готує сама, або потрібен готовий .itbase.");
                    Render(); return;
                }
                try
                {
                    var psiI = new ProcessStartInfo(vm.ExternalApp) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(vm.ExternalApp) };
                    Process.Start(psiI);
                    _vmNotes[vm.Id] = "Відкрито LightTouch/Un1box — керуй пристроєм у його вікні.";
                    DetLog("Відкрито зовнішній емулятор iOS: " + vm.ExternalApp + ". Пристрій, версію iOS і прошивку обирай у його вікні.");
                }
                catch (Exception ex) { _vmNotes[vm.Id] = "Не вдалося відкрити емулятор — деталі в логах."; DetLog("Не вдалося відкрити емулятор iOS: " + ex.Message); }
                Render(); return;
            }
            var qemu = _s.QemuPath ?? _qPath;
            if (qemu == null || !File.Exists(qemu)) qemu = QemuService.Detect(null);
            if (qemu != null) { _qPath = qemu; _s.QemuPath = qemu; _s.Save(_settingsPath); }

            // диск, якщо ще не створено
            try
            {
                if (qemu != null && !string.IsNullOrEmpty(vm.DiskFile) && vm.DiskFile.EndsWith(".qcow2", StringComparison.OrdinalIgnoreCase) && !File.Exists(vm.DiskFile))
                {
                    var img = Path.Combine(Path.GetDirectoryName(qemu), "qemu-img.exe");
                    if (File.Exists(img))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(vm.DiskFile));
                        var disk = PathUtil.AsciiFile(vm.DiskFile) ?? vm.DiskFile; int gb = vm.DiskGb;
                        await Task.Run(() =>
                        {
                            var psi = new ProcessStartInfo(img) { UseShellExecute = false, CreateNoWindow = true };
                            foreach (var x in new[] { "create", "-f", "qcow2", disk, gb + "G" }) psi.ArgumentList.Add(x);
                            using (var pr = Process.Start(psi)) pr.WaitForExit(30000);
                        });
                    }
                }
            }
            catch { }

            BootModes modes = default(BootModes);
            if (smart && !string.IsNullOrEmpty(vm.IsoPath) && vm.IsoAttached && QemuLaunch.ImageFormat(vm.IsoPath) == "iso")
            {
                var isoPath = vm.IsoPath;
                modes = await Task.Run(() => IsoProbe.ReadBootModes(isoPath));
                DetLog("Образ: " + (modes.Known ? "завантаження " + (modes.Bios ? "BIOS" : "") + (modes.Bios && modes.Efi ? " + " : "") + (modes.Efi ? "UEFI" : "") : "тип завантаження не визначено (немає El Torito)") + ".");
            }
            // мобільні образи
            ImageKind kind = ImageKind.Unknown;
            if (!string.IsNullOrEmpty(vm.IsoPath) && vm.IsoAttached && File.Exists(vm.IsoPath)) kind = await Task.Run(() => MobileImages.Classify(vm.IsoPath));
            if (kind == ImageKind.Ipsw && !string.IsNullOrEmpty(vm.ExternalApp) && File.Exists(vm.ExternalApp)) { vm.Preset = Presets.Ios.Id; await LaunchVmAsync(vm, forceTcg, dropScreen); return; }
            if (kind == ImageKind.Ipsw || kind == ImageKind.AndroidSparse)
            {
                _vmNotes[vm.Id] = "Цей образ запустити не можна — деталі в логах.";
                if (kind == ImageKind.Ipsw)
                    DetLog("«" + Path.GetFileName(vm.IsoPath) + "» — прошивка Apple (.ipsw) для ARM-пристрою. QEMU не має апаратної моделі iPhone/iPad, тож завантажити її не можна: це не диск і не ISO. Прошивку можна лише зберегти; запуск потребує спеціального емулятора (я не знаю готового, перевіреного).");
                else
                    DetLog("«" + Path.GetFileName(vm.IsoPath) + "» — sparse-образ розділу Android (system/vendor), а не завантажувальний диск. Окремо він не запуститься.");
                Render(); return;
            }
            // GSI: ядро (окремий файл) + system.img; boot.img не потрібен
            bool gsi = kind != ImageKind.AndroidBoot && vm.Preset == Presets.Android.Id && !string.IsNullOrEmpty(vm.SystemImage)
                       && (!string.IsNullOrEmpty(vm.KernelImage) || (!string.IsNullOrEmpty(vm.IsoPath) && vm.IsoAttached && File.Exists(vm.IsoPath) && kind == ImageKind.Unknown && QemuLaunch.ImageFormat(vm.IsoPath) != "iso"));
            bool arm = kind == ImageKind.AndroidBoot || gsi;

            // WHPX: лише інформація; рішення ухвалює сам QEMU (якщо WHPX не запуститься, розумний режим перезапустить без нього)
            if (!arm && !forceTcg && (vm.Accel ?? "auto") == "auto")
            {
                string whpInfo; bool whp = PathUtil.WhpAvailable(out whpInfo);
                DetLog("WHPX: спроба запуску з прискоренням (діагностика Windows: " + (whp ? "платформа є" : "платформа не повідомила про гіпервізор") + " [" + whpInfo + "]).");
            }

            // кирилиця в шляхах: QEMU її не відкриває
            var mapped = System.Text.Json.JsonSerializer.Deserialize<VmConfig>(System.Text.Json.JsonSerializer.Serialize(vm));
            var bad = new List<string>();
            Func<string, bool, string> map = (path, isDir) =>
            {
                if (string.IsNullOrEmpty(path) || PathUtil.IsAscii(path)) return path;
                var r = isDir ? PathUtil.AsciiDir(path) : PathUtil.AsciiFile(path);
                if (r == null) bad.Add(path); else DetLog("Шлях із кирилицею замінено на «" + r + "».");
                return r ?? path;
            };
            mapped.KernelImage = map(vm.KernelImage, false); mapped.SystemImage = map(vm.SystemImage, false); mapped.VendorImage = map(vm.VendorImage, false);
            mapped.Dir = map(vm.Dir, true); mapped.DiskFile = map(vm.DiskFile, false); mapped.IsoPath = map(vm.IsoPath, false);
            if (bad.Count > 0)
            {
                _vmNotes[vm.Id] = "Не вдалося запустити — деталі в логах.";
                DetLog("QEMU не відкриває шлях із кирилицею, а замінити його не вдалося: " + string.Join("; ", bad) + ". Перемісти файл у папку з латинською назвою.");
                Render(); return;
            }
            LaunchPlan plan;
            if (arm)
            {
                string kpath = null, rpath = null, kkind = null, cmd = null; bool arm32 = false;
                string err2 = null;
                if (gsi)
                {
                    kpath = !string.IsNullOrEmpty(mapped.KernelImage) ? mapped.KernelImage : mapped.IsoPath;
                    cmd = "root=/dev/vda ro rootwait init=/init androidboot.hardware=ranchu androidboot.selinux=permissive";
                    arm32 = mapped.Arm32;
                    DetLog("GSI: ядро «" + Path.GetFileName(kpath) + "», system.img як кореневий розділ (/dev/vda), без ramdisk.");
                }
                else
                try
                {
                    var src = mapped.IsoPath; var outDir = Path.Combine(mapped.Dir, "android_boot");
                    var res = await Task.Run(() =>
                    {
                        using (var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            var img = AndroidBootImage.Parse(fs);
                            if (img == null) return (string)null;
                            string kp, rp; var kk = img.Extract(fs, outDir, out kp, out rp);
                            return kp + "|" + (rp ?? "") + "|" + kk + "|" + img.Cmdline + "|v" + img.HeaderVersion;
                        }
                    });
                    if (res == null) err2 = "Не вдалося розібрати заголовок boot.img (непідтримувана версія або пошкоджений файл).";
                    else
                    {
                        var parts = res.Split('|');
                        kpath = parts[0]; rpath = parts[1].Length > 0 ? parts[1] : null; kkind = parts[2]; cmd = parts[3];
                        DetLog("boot.img (" + parts[4] + "): ядро " + kkind + (rpath != null ? ", є ramdisk" : ", ramdisk немає") + "; cmdline: " + (cmd.Length > 0 ? cmd : "(порожній)"));
                        if (!string.IsNullOrEmpty(mapped.SystemImage))
                        {
                            // GSI: ядро беремо з boot.img, але ramdisk і cmdline телефона (MTK тощо) не підходять — system.img стає коренем
                            rpath = null;
                            cmd = "root=/dev/vda ro rootwait init=/init androidboot.hardware=ranchu androidboot.selinux=permissive";
                            DetLog("GSI: ramdisk і cmdline із boot.img відкинуто; system.img — корінь (/dev/vda).");
                        }
                        if (kkind == "gzip" && kpath != null)
                        {
                            try
                            {
                                var rawK = Path.Combine(Path.GetDirectoryName(kpath), "kernel.Image");
                                await Task.Run(() =>
                                {
                                    using (var gi = new FileStream(kpath, FileMode.Open, FileAccess.Read))
                                    using (var gz = new System.IO.Compression.GZipStream(gi, System.IO.Compression.CompressionMode.Decompress))
                                    using (var go = File.Create(rawK)) gz.CopyTo(go);
                                });
                                var hd = new byte[64]; long sz;
                                using (var fr = File.OpenRead(rawK)) { sz = fr.Length; fr.Read(hd, 0, 64); }
                                bool magic = hd[56] == 0x41 && hd[57] == 0x52 && hd[58] == 0x4D && hd[59] == 0x64;
                                DetLog("Ядро розпаковано: " + (sz / 1024) + " КБ; заголовок ARM64 Image " + (magic ? "є." : "НЕ знайдено — це не ARM64 Image, QEMU його не запустить."));
                                if (magic) kpath = rawK;
                                try
                                {
                                    var kr = await Task.Run(() => KernelProbe.Scan(rawK));
                                    DetLog("Ядро: " + (kr.Version ?? "рядок версії не знайдено"));
                                    var sbk = new System.Text.StringBuilder();
                                    foreach (var kv in kr.Features) sbk.Append(kv.Key + (kv.Value ? " — є; " : " — немає; "));
                                    DetLog("Драйвери в ядрі (за рядками в образі): " + sbk.ToString().TrimEnd(' ', ';') + ". Для запуску на virt потрібні PL011, virtio-blk, virtio-gpu і EROFS.");
                                }
                                catch (Exception ex2) { DetLog("Аналіз ядра не вдався: " + ex2.Message); }
                            }
                            catch (Exception ex) { DetLog("Не вдалося розпакувати gzip-ядро: " + ex.Message); }
                        }
                        if (kkind == "other") DetLog("Ядро не схоже на ARM64 Image/gzip — QEMU, імовірно, його не прийме.");
                        if (kkind.StartsWith("zimage") || kkind.StartsWith("mtk") || mapped.Arm32) arm32 = true;
                        if (arm32 && !string.IsNullOrEmpty(mapped.KernelImage))
                        {
                            kpath = mapped.KernelImage;
                            DetLog("32-бітний ARM: використовую своє ядро «" + Path.GetFileName(mapped.KernelImage) + "»; ramdisk — із boot.img.");
                        }
                        else if (kkind.StartsWith("zimage") || kkind.StartsWith("mtk"))
                        {
                            err2 = "Це ядро " + (kkind.StartsWith("mtk") ? "MediaTek (з 512-байтною обгорткою MTK) " : "") + (kkind.EndsWith("arm64") ? "ARM64" : "32-бітне ARM (zImage)") + " для конкретного телефона/SoC. Воно очікує його залізо (контролери, дерево пристроїв), яких у QEMU немає, тож не стартує. Запускати його не буду. Для 32-бітного Android увімкни «32-бітний ARM» у налаштуваннях ВМ і вкажи своє ядро (zImage зі підтримкою machine virt + virtio).";
                        }
                    }
                }
                catch (Exception ex) { err2 = "Не вдалося розпакувати boot.img: " + ex.Message; }
                if (err2 != null) { _vmNotes[vm.Id] = "Не вдалося запустити — деталі в логах."; DetLog(err2); Render(); return; }
                string sysRaw = null, venRaw = null, userdata = null;
                try
                {
                    var dir = mapped.Dir; var qimg = Path.Combine(Path.GetDirectoryName(qemu) ?? "", "qemu-img.exe");
                    Func<string, string, string> prep = (src, name) =>
                    {
                        if (string.IsNullOrEmpty(src) || !File.Exists(src)) return null;
                        if (!SparseImage.IsSparse(src)) return src;
                        var dst = Path.Combine(dir, name + ".raw");
                        if (File.Exists(dst) && File.GetLastWriteTimeUtc(dst) >= File.GetLastWriteTimeUtc(src)) return dst;
                        DetLog("Розпаковую sparse " + name + ".img у raw (це може зайняти хвилину)…");
                        return SparseImage.ToRaw(src, dst) ? dst : null;
                    };
                    sysRaw = await Task.Run(() => prep(mapped.SystemImage, "system"));
                    venRaw = await Task.Run(() => prep(mapped.VendorImage, "vendor"));
                    if (!string.IsNullOrEmpty(mapped.SystemImage) && sysRaw == null) { _vmNotes[vm.Id] = "Не вдалося запустити — деталі в логах."; DetLog("system.img не вдалося прочитати або розпакувати."); Render(); return; }
                    if (sysRaw != null)
                    {
                        userdata = Path.Combine(dir, "userdata.qcow2");
                        if (!File.Exists(userdata) && File.Exists(qimg))
                        {
                            var ci = Process.Start(new ProcessStartInfo(qimg, "create -f qcow2 \"" + userdata + "\" " + Math.Max(4, vm.DiskGb) + "G") { UseShellExecute = false, CreateNoWindow = true });
                            await Task.Run(() => ci.WaitForExit());
                        }
                        if (!File.Exists(userdata)) userdata = null;
                    }
                }
                catch (Exception ex) { DetLog("Підготовка образів Android: " + ex.Message); }
                if (!string.IsNullOrEmpty(mapped.KernelArgs)) cmd = (cmd + " " + mapped.KernelArgs).Trim();
                plan = QemuLaunch.BuildAarch64(mapped, qemu, kpath, rpath, cmd, File.Exists, sysRaw, venRaw, userdata, arm32);
                if (plan.Error == null) DetLog(arm32 ? "Профіль «Android ARM32 (експериментальний)»: qemu-system-arm, machine virt (cortex-a15), TCG." : "Профіль «Android ARM64 (експериментальний)»: qemu-system-aarch64, machine virt, TCG.");
            }
            else plan = QemuLaunch.Build(mapped, qemu, forceTcg, File.Exists, smart, modes, dropScreen);
            foreach (var w in plan.Warnings) DetLog(w);
            if (plan.Error != null) { _vmNotes[vm.Id] = "Не вдалося запустити — деталі в логах."; DetLog("Помилка: " + plan.Error); Render(); return; }
            try
            {
                foreach (var c in plan.CopyFiles) { Directory.CreateDirectory(Path.GetDirectoryName(c.Value)); File.Copy(c.Key, c.Value, false); }
                var psi = new ProcessStartInfo(plan.Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = plan.CaptureStdout };
                foreach (var a in plan.Args) psi.ArgumentList.Add(a);
                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                var started = DateTime.UtcNow;
                var errSb = new System.Text.StringBuilder();
                p.ErrorDataReceived += (s0, e0) =>
                {
                    if (e0.Data == null) return;
                    lock (errSb) errSb.AppendLine(e0.Data);
                    DispatcherQueue.TryEnqueue(() => AddLog(_vmLog, "[" + vm.Name + "] " + e0.Data));
                };
                var outTail = new List<string>();
                if (plan.CaptureStdout)
                    p.OutputDataReceived += (s0, e0) =>
                    {
                        if (e0.Data == null) return;
                        lock (outTail) { outTail.Add(e0.Data); if (outTail.Count > 25) outTail.RemoveAt(0); }
                        DispatcherQueue.TryEnqueue(() => AddLog(_vmLog, "[" + vm.Name + "] " + e0.Data));
                    };
                AddLog(_vmLog, "[" + vm.Name + "] " + plan.Exe + " " + string.Join(" ", plan.Args));
                p.Start();
                p.BeginErrorReadLine();
                if (plan.CaptureStdout) p.BeginOutputReadLine();
                _running[vm.Id] = p;
                _ = ThemeVmWindowAsync(p);
                var notes = new List<string>();
                if (dropScreen) DetLog("QEMU не прийняв заданий розмір екрана — ВМ запущено з автоматичним розміром.");

                p.Exited += async (s, e) =>
                {
                    string err = "";
                    try { p.WaitForExit(); lock (errSb) err = errSb.ToString(); } catch { }
                    int code = 0; try { code = p.ExitCode; } catch { }
                    DispatcherQueue.TryEnqueue(async () =>
                    {
                        _running.Remove(vm.Id);
                        if (code != 0)
                        {
                            bool fast = (DateTime.UtcNow - started).TotalSeconds < 20;
                            if (fast && smart && !forceTcg && vm.Accel == "auto" && QemuLaunch.LooksLikeAccelFailure(err)) { { var e1 = (err ?? "").Trim(); if (e1.Length > 600) e1 = e1.Substring(0, 600); DetLog("WHPX не запустився — перезапуск без прискорення. Помилка QEMU: " + e1); } await LaunchVmAsync(vm, true, dropScreen); return; }
                            if (fast && smart && !dropScreen && vm.Width > 0 && QemuLaunch.LooksLikeScreenFailure(err)) { DetLog("Розмір екрана не прийнято — перезапуск без нього."); await LaunchVmAsync(vm, forceTcg, true); return; }
                            var keep = new List<string>();
                            foreach (var ln in (err ?? "").Split('\n')) { var l2 = ln.Trim(); if (l2.Length == 0 || l2.Contains("Gtk-WARNING") || l2.Contains("pixbuf") || l2.Contains("Gdk-WARNING")) continue; keep.Add(l2); }
                            var t = string.Join(" ", keep).Trim(); if (t.Length > 500) t = t.Substring(0, 500) + "…";
                            _vmNotes[vm.Id] = "QEMU завершився з помилкою (код " + code + ") — деталі в логах.";
                            DetLog("QEMU завершився з кодом " + code + (t.Length > 0 ? ": " + t : "") + (!smart && QemuLaunch.LooksLikeAccelFailure(err) ? " Увімкни розумний режим — він може обійти це сам." : ""));
                        }
                        else { _vmNotes.Remove(vm.Id); DetLog("«" + vm.Name + "» завершила роботу."); }
                        string tail; lock (outTail) tail = string.Join("\n", outTail);
                        if (plan.CaptureStdout && tail.Length > 0) DetLog("Останній вивід ядра:\n" + tail);
                        if (_step == Step.Main) Render();
                    });
                };
            }
            catch (Exception ex) { _running.Remove(vm.Id); _vmNotes[vm.Id] = "Не вдалося запустити — деталі в логах."; DetLog("Не вдалося запустити: " + ex.Message); }
            if (_step == Step.Main) Render();
        }

        async Task ThemeVmWindowAsync(Process p)
        {
            var bg = _p.Bg; var tx = _p.Text; var bd = _p.Outline; bool dark = _p.Dark;
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(250);
                try
                {
                    p.Refresh();
                    if (p.HasExited) return;
                    var h = p.MainWindowHandle;
                    if (h != IntPtr.Zero)
                    {
                        WindowTheming.Apply(h, bg, tx, bd, dark);
                        await Task.Delay(1500);
                        if (!p.HasExited) WindowTheming.Apply(h, bg, tx, bd, dark);
                        return;
                    }
                }
                catch { return; }
            }
        }

        // ---------- логіка ----------
        void PrepareSpecs()
        {
            if (!_userPickedPreset) ApplyPreset();
        }

        void ApplyPreset()
        {
            var p = _preset ?? Presets.Generic;
            long totalRam = _hostRam > 0 ? _hostRam : 8192;
            _vm.Preset = p.Id; _vm.RamMb = (int)Math.Min(p.RamMb, SafeRamMax(totalRam)); _vm.DiskGb = p.DiskGb;
            _vm.Cpus = (int)Math.Min(p.Cpus, Math.Max(1, CoresMax())); _vm.Uefi = p.Uefi; _vm.Tpm = p.Tpm;
        }

        async Task PickExternalAsync()
        {
            try
            {
                var pk = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(pk, WinRT.Interop.WindowNative.GetWindowHandle(this));
                foreach (var e in new[] { ".exe", ".cmd", ".bat" }) pk.FileTypeFilter.Add(e);
                var f = await pk.PickSingleFileAsync();
                if (f == null) return;
                _vm.ExternalApp = f.Path; Render();
            }
            catch (Exception ex) { _wzError = ex.Message; Render(); }
        }

        async Task PickKernelAsync()
        {
            try
            {
                var pk = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(pk, WinRT.Interop.WindowNative.GetWindowHandle(this));
                pk.FileTypeFilter.Add("*");
                var f = await pk.PickSingleFileAsync();
                if (f == null) return;
                _vm.KernelImage = f.Path; Render();
            }
            catch (Exception ex) { _wzError = ex.Message; Render(); }
        }

        async Task PickImgAsync(bool system)
        {
            try
            {
                var pk = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(pk, WinRT.Interop.WindowNative.GetWindowHandle(this));
                foreach (var e in new[] { ".img", ".raw", "*" }) pk.FileTypeFilter.Add(e);
                var f = await pk.PickSingleFileAsync();
                if (f == null) return;
                if (system) _vm.SystemImage = f.Path; else _vm.VendorImage = f.Path;
                Render();
            }
            catch (Exception ex) { _wzError = ex.Message; Render(); }
        }

        async Task ImportForeignAsync()
        {
            try
            {
                var pk = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(pk, WinRT.Interop.WindowNative.GetWindowHandle(this));
                pk.FileTypeFilter.Add(".vbox"); pk.FileTypeFilter.Add(".vmx");
                var f = await pk.PickSingleFileAsync();
                if (f == null) return;
                var r = await Task.Run(() => Compat.Import(f.Path));
                if (_vms == null) _vms = VmStore.Load(_vmsPath);
                if (r.Vm == null) { _updMsg = r.Error ?? "Не вдалося імпортувати."; Render(); return; }
                r.Vm.Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "VibedVM", VmStore.SafeFolderName(r.Vm.Name));
                _vms.Add(r.Vm);
                VmStore.Save(_vmsPath, _vms);
                _vmNotes[r.Vm.Id] = "Імпортовано (диск використовується на місці). " + string.Join(" ", r.Warnings);
                _updMsg = null;
            }
            catch (Exception ex) { _updMsg = "Імпорт не вдався: " + ex.Message; }
            Render();
        }

        async Task PickIsoAsync()
        {
            try
            {
                var pk = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(pk, WinRT.Interop.WindowNative.GetWindowHandle(this));
                foreach (var e in new[] { ".iso", ".img", ".vhd", ".vhdx", ".qcow2", ".vmdk", ".raw", ".bin", "*" }) pk.FileTypeFilter.Add(e);
                var f = await pk.PickSingleFileAsync();
                if (f == null) return;
                _vm.IsoPath = f.Path; _wzError = null;
                _isoLabel = await Task.Run(() => IsoProbe.ReadVolumeLabel(f.Path));
                if (_step == Step.NewVm)
                {
                    bool m; _preset = Presets.Detect(Path.GetFileName(f.Path), _isoLabel, out m); _presetMatched = m; _userPickedPreset = false;
                    if (!m && await Task.Run(() => IsoProbe.IsAndroidBoot(f.Path))) { _preset = Presets.Android; _presetMatched = true; _isoLabel = "Android boot.img"; }
                    var mk = await Task.Run(() => MobileImages.Classify(f.Path));
                    if (mk == ImageKind.AndroidBoot) { _preset = Presets.Android; _presetMatched = true; _isoLabel = "Android boot.img"; _wzError = "Це boot.img Android (ARM). VibedVM спробує експериментальний профіль ARM64, але boot.img від конкретного телефона зазвичай не стартує на віртуальній платі."; }
                    else if (mk == ImageKind.Ipsw) { _preset = Presets.Ios; _presetMatched = true; _wzError = "Це прошивка Apple (.ipsw). У QEMU її запустити не можна — ВМ можна створити, але вона не стартує."; }
                    else if (mk == ImageKind.AndroidSparse) _wzError = "Це sparse-образ розділу Android, окремо він не завантажується.";
                    ApplyPreset();
                }
            }
            catch (Exception ex) { _wzError = "Не вдалося обрати файл: " + ex.Message; }
            Render();
        }

        async Task PickFolderAsync()
        {
            try
            {
                var pk = new Windows.Storage.Pickers.FolderPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(pk, WinRT.Interop.WindowNative.GetWindowHandle(this));
                pk.FileTypeFilter.Add("*");
                var f = await pk.PickSingleFolderAsync();
                if (f != null) _vm.Dir = Path.Combine(f.Path, VmStore.SafeFolderName(_vm.Name));
            }
            catch (Exception ex) { _wzError = "Не вдалося обрати папку: " + ex.Message; }
            Render();
        }

        void OpenOsDownloader()
        {
            try
            {
                foreach (var c in new[] {
                    Path.Combine(AppContext.BaseDirectory, "OsIsoDownloader", "OsIsoDownloader.App.exe"),
                    Path.Combine(AppContext.BaseDirectory, "OsIsoDownloader.App.exe"),
                    Path.Combine(AppContext.BaseDirectory, "..", "OsIsoDownloader", "OsIsoDownloader.App.exe") })
                    if (File.Exists(c)) { Process.Start(new ProcessStartInfo(c) { UseShellExecute = true }); return; }
                _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/dorfandiysoftware-glitch/os-iso-downloader/releases"));
                _wzError = "Менеджер завантаження ОС поки що окремий застосунок — відкрив сторінку з його релізами. Завантаж образ і повернись, щоб обрати файл.";
                Render();
            }
            catch (Exception ex) { _wzError = ex.Message; Render(); }
        }

        async Task CreateVmAsync()
        {
            _wzError = null; _wzBusy = "Створюю ВМ…"; Render();
            try
            {
                if (string.IsNullOrWhiteSpace(_vm.Dir)) throw new InvalidOperationException("Вкажи папку для ВМ.");
                Directory.CreateDirectory(_vm.Dir);
                _vm.DiskFile = Path.Combine(_vm.Dir, VmStore.SafeFolderName(_vm.Name) + ".qcow2");
                string note = null;
                var qemu = _qPath ?? _s.QemuPath ?? QemuService.Detect(null);
                string img = qemu == null ? null : Path.Combine(Path.GetDirectoryName(qemu), "qemu-img.exe");
                if (img != null && File.Exists(img))
                {
                    var disk = PathUtil.AsciiFile(_vm.DiskFile) ?? _vm.DiskFile; int gb = _vm.DiskGb;
                    var res = await Task.Run(() =>
                    {
                        var psi = new ProcessStartInfo(img, "create -f qcow2 \"" + disk + "\" " + gb + "G") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                        using (var p = Process.Start(psi))
                        {
                            if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return "qemu-img завис"; }
                            return p.ExitCode == 0 ? null : p.StandardError.ReadToEnd();
                        }
                    });
                    if (res != null) note = res;
                }
                else note = "qemu-img не знайдено — диск буде створено пізніше.";
                if (_vms == null) _vms = VmStore.Load(_vmsPath);
                _vms.Add(_vm);
                VmStore.Save(_vmsPath, _vms);
                _wzBusy = null;
                if (note != null) _wzError = null;
                Go(Step.Main);
            }
            catch (Exception ex) { _wzBusy = null; _wzError = "Не вдалося створити ВМ: " + ex.Message; Render(); }
        }
    }
}
