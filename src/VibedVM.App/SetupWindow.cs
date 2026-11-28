// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VibedVM.Core;
using Windows.Graphics;
using Windows.UI;

namespace VibedVM.App
{
    public sealed partial class SetupWindow : Window
    {
        enum Step { Welcome, Qemu, Style, Crash, Smart, Done, Main, NewVm, EditVm, Settings }
        enum QState { Checking, Found, Missing, Downloading, Failed }

        sealed class ThemeInfo { public string Id, Name; public bool Ready; }
        static readonly ThemeInfo[] Themes =
        {
            new ThemeInfo{Id="md3",Name="MD3 Expressive",Ready=true},
            new ThemeInfo{Id="win11",Name="Windows 11",Ready=true},
            new ThemeInfo{Id="win10",Name="Windows 10"},
            new ThemeInfo{Id="win8",Name="Windows 8"},
            new ThemeInfo{Id="aero",Name="Aero"},
            new ThemeInfo{Id="winxp",Name="Windows XP"},
            new ThemeInfo{Id="win95",Name="Windows 95"},
            new ThemeInfo{Id="liquid",Name="Liquid Glass"},
            new ThemeInfo{Id="fusion",Name="Fusion"},
        };

        internal const double K = 1.3; // загальний масштаб інтерфейсу

        readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VibedVM", "settings.json");
        readonly AppSettings _s;
        Palette _p;
        string _bd = "none", _appliedBd = null;
        Step _step;
        QState _q = QState.Checking;
        string _qMsg = "", _qPath, _qVersion;
        ProgressBar _bar;
        TextBlock _qLabel;
        double _qFrac;
        string _qCur = "";
        int _qToken;

        public SetupWindow()
        {
            Title = "VibedVM";
            _s = AppSettings.Load(_settingsPath);
            _step = _s.SetupDone ? Step.Main : Step.Welcome;
            try
            {
                AppWindow.Resize(new SizeInt32(1360, 920));
                var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "icon.ico");
                if (File.Exists(ico)) AppWindow.SetIcon(ico);
            }
            catch { }
            Render();
            if (_s.SetupDone && _s.AutoUpdateQemu) _ = DelayedUpdateAsync();
        }

        async Task DelayedUpdateAsync()
        {
            await Task.Delay(5000);
            await QemuUpdateAsync(false);
        }

        // ---------- тема ----------
        void BuildPalette()
        {
            bool dark = Palette.SystemDark();
            if (_s.Theme == "win11") _p = Palette.Win11(dark);
            else _p = Palette.Md3(_s.SeedColor.HasValue ? Rgb.FromUInt(_s.SeedColor.Value) : new Rgb(0x67, 0x50, 0xA4), dark);
            _bd = _s.BlurOn ? (_s.BlurType ?? "mica") : (_p.Mica ? "mica" : "none");
            if (_bd != _appliedBd)
            try
            {
                _appliedBd = _bd;
                SystemBackdrop = _bd == "mica" ? new MicaBackdrop()
                    : _bd == "micaalt" ? new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt }
                    : _bd == "acrylic" ? (SystemBackdrop)new DesktopAcrylicBackdrop() : null;
            }
            catch { }
        }

        static SolidColorBrush B(Color c) { return new SolidColorBrush(c); }

        TextBlock T(string text, double size, bool bold = false, bool dim = false)
        {
            return new TextBlock
            {
                Text = text, FontSize = size * K, TextWrapping = TextWrapping.Wrap,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = B(dim ? _p.TextDim : _p.Text), FontFamily = new FontFamily(_p.Font)
            };
        }

        Button Btn(string text, Action click, bool filled = true, bool enabled = true)
        {
            var bg = filled ? _p.Accent : _p.CardAlt;
            var fg = filled ? _p.OnAccent : _p.Text;
            var b = new Button
            {
                Content = text, Background = B(bg), Foreground = B(fg), BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(_p.ButtonRadius), Padding = new Thickness(24 * K, 12 * K, 24 * K, 12 * K),
                FontSize = 15 * K, FontWeight = FontWeights.SemiBold, IsEnabled = enabled, FontFamily = new FontFamily(_p.Font)
            };
            var hover = Blend(bg, fg, 0.10); var press = Blend(bg, fg, 0.18);
            foreach (var n in new[] { "ButtonBackground", "ButtonBackgroundDisabled" }) b.Resources[n] = B(bg);
            b.Resources["ButtonBackgroundPointerOver"] = B(hover); b.Resources["ButtonBackgroundPressed"] = B(press);
            foreach (var n in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed" }) b.Resources[n] = B(fg);
            foreach (var n in new[] { "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" }) b.Resources[n] = B(Colors.Transparent);
            b.Click += (s, e) => click();
            return b;
        }

        static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        Button Tile(UIElement content, bool selected, bool enabled, Action click, double w)
        {
            var bg = selected ? _p.AccentContainer : _p.Card;
            var b = new Button
            {
                Content = content, Width = w * K, Padding = new Thickness(14 * K), Margin = new Thickness(0, 0, 12 * K, 12 * K),
                HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
                Background = B(bg), BorderBrush = B(selected ? _p.Accent : _p.Outline),
                BorderThickness = new Thickness(selected ? 2 : 1), CornerRadius = new CornerRadius(_p.CardRadius * 0.6),
                IsEnabled = enabled, Opacity = enabled ? 1 : 0.55
            };
            var hov = Blend(bg, _p.Text, 0.07);
            foreach (var n in new[] { "ButtonBackground", "ButtonBackgroundDisabled", "ButtonBackgroundPressed" }) b.Resources[n] = B(bg);
            b.Resources["ButtonBackgroundPointerOver"] = B(hov);
            foreach (var n in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed", "ButtonForegroundDisabled" }) b.Resources[n] = B(_p.Text);
            foreach (var n in new[] { "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed", "ButtonBorderBrushDisabled" }) b.Resources[n] = B(selected ? _p.Accent : _p.Outline);
            b.Click += (s, e) => click();
            return b;
        }

        // ---------- каркас ----------
        void ApplyControlResources(ResourceDictionary r)
        {
            Action<string[], Color> set = (keys, c) => { foreach (var k in keys) r[k] = B(c); };
            var hover = Blend(_p.CardAlt, _p.Text, 0.08);
            set(new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBackgroundDisabled",
                        "ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed", "ComboBoxBackgroundFocused", "ComboBoxBackgroundDisabled" }, _p.CardAlt);
            set(new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused", "TextControlHeaderForeground",
                        "ComboBoxForeground", "ComboBoxForegroundPointerOver", "ComboBoxForegroundPressed", "ComboBoxForegroundFocused", "ComboBoxHeaderForeground",
                        "ComboBoxItemForeground", "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver",
                        "ToggleSwitchHeaderForeground", "ToggleSwitchContentForeground", "MenuFlyoutItemForeground", "MenuFlyoutItemForegroundPointerOver",
                        "SliderHeaderForeground", "NumberBoxHeaderForeground" }, _p.Text);
            set(new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused", "ComboBoxPlaceHolderForeground", "ComboBoxChevronForeground", "ComboBoxChevronForegroundPointerOver", "ComboBoxChevronForegroundPressed" }, _p.TextDim);
            set(new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed", "ToggleSwitchStrokeOff", "ToggleSwitchStrokeOffPointerOver", "ToggleSwitchStrokeOffPressed" }, _p.Outline);
            set(new[] { "TextControlBorderBrushFocused", "ComboBoxBorderBrushFocused", "ToggleSwitchStrokeOn", "ToggleSwitchStrokeOnPointerOver", "ToggleSwitchStrokeOnPressed" }, _p.Accent);
            set(new[] { "ComboBoxDropDownBackground", "FlyoutPresenterBackground", "MenuFlyoutPresenterBackground" }, _p.Card);
            set(new[] { "ComboBoxDropDownBorderBrush", "FlyoutBorderThemeBrush", "MenuFlyoutPresenterBorderBrush" }, _p.Outline);
            set(new[] { "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundPressed", "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed" }, hover);
            set(new[] { "ComboBoxItemBackgroundSelected", "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundSelectedPressed" }, _p.AccentContainer);
            set(new[] { "SliderTrackFill", "SliderTrackFillPointerOver", "SliderTrackFillPressed" }, _p.CardAlt);
            set(new[] { "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed",
                        "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchFillOnPressed", "ProgressBarForeground" }, _p.Accent);
            set(new[] { "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed" }, _p.OnAccent);
            set(new[] { "ToggleSwitchFillOff", "ToggleSwitchFillOffPointerOver", "ToggleSwitchFillOffPressed", "ProgressBarBackground" }, _p.CardAlt);
            set(new[] { "ToggleSwitchKnobFillOff", "ToggleSwitchKnobFillOffPointerOver", "ToggleSwitchKnobFillOffPressed" }, _p.TextDim);
            set(new[] { "ToggleSwitchContainerBackground", "ToggleSwitchContainerBackgroundPointerOver", "ToggleSwitchContainerBackgroundPressed" }, Colors.Transparent);
            r["ControlContentThemeFontSize"] = 15 * K;
            double cr = _p.Mica ? 4 : 14;
            r["ControlCornerRadius"] = new CornerRadius(cr);
            r["OverlayCornerRadius"] = new CornerRadius(_p.Mica ? 8 : 20);
        }

        void Render()
        {
            BuildPalette();
            var root = new Grid { Background = B(_bd == "none" ? _p.Bg : (_p.Mica ? Colors.Transparent : Color.FromArgb(150, _p.Bg.R, _p.Bg.G, _p.Bg.B))), RequestedTheme = _p.Dark ? ElementTheme.Dark : ElementTheme.Light };
            ApplyControlResources(root.Resources);
            for (int i = 0; i < 4; i++)
                root.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

            // власний заголовок вікна (щоб не було білої смуги)
            var title = new Grid { Height = 44, Padding = new Thickness(16, 0, 0, 0) };
            var tl = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            var png = Path.Combine(AppContext.BaseDirectory, "Assets", "icon.png");
            if (File.Exists(png)) tl.Children.Add(new Image { Width = 20, Height = 20, Source = new BitmapImage(new Uri(png)) });
            tl.Children.Add(new TextBlock { Text = "VibedVM", FontSize = 13, Foreground = B(_p.TextDim), VerticalAlignment = VerticalAlignment.Center });
            title.Children.Add(tl);
            root.Children.Add(title);
            try
            {
                ExtendsContentIntoTitleBar = true;
                SetTitleBar(title);
                var tb = AppWindow.TitleBar;
                tb.ButtonBackgroundColor = Colors.Transparent; tb.ButtonInactiveBackgroundColor = Colors.Transparent;
                tb.ButtonForegroundColor = _p.Text; tb.ButtonInactiveForegroundColor = _p.TextDim;
                tb.ButtonHoverBackgroundColor = Blend(_p.Bg, _p.Text, 0.12); tb.ButtonHoverForegroundColor = _p.Text;
                tb.ButtonPressedBackgroundColor = Blend(_p.Bg, _p.Text, 0.2); tb.ButtonPressedForegroundColor = _p.Text;
            }
            catch { }

            // шапка: «назад» або номер кроку
            UIElement header = null;
            if (_step == Step.NewVm || _step == Step.EditVm || _step == Step.Settings)
            {
                var back = Btn("‹  До списку ВМ", () => { if (_step == Step.Settings) _s.Save(_settingsPath); Go(Step.Main); }, false);
                back.HorizontalAlignment = HorizontalAlignment.Left;
                header = back;
            }
            else if (_step != Step.Welcome && _step != Step.Main)
                header = T("Крок " + (int)_step + " з 5", 13, false, true);
            if (header != null)
            {
                ((FrameworkElement)header).Margin = new Thickness(40, 8, 40, 0);
                Grid.SetRow((FrameworkElement)header, 1); root.Children.Add(header);
            }

            UIElement body;
            switch (_step)
            {
                case Step.Welcome: body = WelcomePage(); break;
                case Step.Qemu: body = QemuPage(); break;
                case Step.Style: body = StylePage(); break;
                case Step.Crash: body = CrashPage(); break;
                case Step.Smart: body = SmartPage(); break;
                case Step.Done: body = DonePage(); break;
                case Step.NewVm: body = WizardPage(); break;
                case Step.EditVm: body = EditVmPage(); break;
                case Step.Settings: body = SettingsPage(); break;
                default: body = VmListPage(); break;
            }
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(40, 12, 40, 12) };
            Grid.SetRow(sv, 2); root.Children.Add(sv);

            var footer = new Grid { Margin = new Thickness(40, 8, 40, 24) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            FooterButtons(left, right);
            bool inSetup = _step == Step.Welcome || _step == Step.Qemu || _step == Step.Style || _step == Step.Crash || _step == Step.Smart || _step == Step.Done;
            if (inSetup) right.Children.Add(DesignButton());
            Grid.SetColumn(right, 1);
            footer.Children.Add(left); footer.Children.Add(right);
            Grid.SetRow(footer, 3); root.Children.Add(footer);
            Content = root;
        }

        void FooterButtons(StackPanel left, StackPanel right)
        {
            switch (_step)
            {
                case Step.Qemu:
                    left.Children.Add(Btn("Назад", () => Go(Step.Welcome), false));
                    if (_q == QState.Found) right.Children.Add(Btn("Далі", () => Go(Step.Style)));
                    else if (_q == QState.Missing || _q == QState.Failed) right.Children.Add(Btn("Пропустити", () => Go(Step.Style), false));
                    break;
                case Step.Style:
                    left.Children.Add(Btn("Назад", () => Go(Step.Qemu), false));
                    right.Children.Add(Btn("Далі", () => Go(Step.Crash)));
                    break;
                case Step.Crash:
                    left.Children.Add(Btn("Назад", () => Go(Step.Style), false));
                    right.Children.Add(Btn("Далі", () => Go(Step.Smart)));
                    break;
                case Step.Smart:
                    left.Children.Add(Btn("Назад", () => Go(Step.Crash), false));
                    right.Children.Add(Btn("Далі", () => Go(Step.Done)));
                    break;
                case Step.NewVm:
                    WizardFooter(left, right);
                    break;
                case Step.EditVm:
                    left.Children.Add(Btn("Скасувати", () => Go(Step.Main), false));
                    right.Children.Add(Btn("Зберегти", SaveEdit));
                    break;
                case Step.Done:
                    left.Children.Add(Btn("Назад", () => Go(Step.Smart), false));
                    right.Children.Add(Btn("Завершити", () => { _s.SetupDone = true; _s.QemuPath = _qPath ?? _s.QemuPath; _s.Save(_settingsPath); Go(Step.Main); }));
                    break;
            }
        }

        UIElement DesignButton()
        {
            var b = Btn("Дизайн", () => { }, false);
            var fly = new MenuFlyout();
            foreach (var t in Themes)
            {
                var id = t.Id;
                var item = new MenuFlyoutItem { Text = t.Ready ? t.Name : t.Name + " — скоро", IsEnabled = t.Ready };
                item.Click += (s, e) => { _s.Theme = id; Render(); };
                fly.Items.Add(item);
            }
            b.Flyout = fly;
            return b;
        }

        void Go(Step s)
        {
            _step = s;
            if (s == Step.Qemu) _ = StartQemuCheck();
            if (s == Step.NewVm) StartWizard();
            Render();
        }

        // ---------- сторінки ----------
        UIElement WelcomePage()
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 14, MaxWidth = 560 * K };
            var png = Path.Combine(AppContext.BaseDirectory, "Assets", "icon.png");
            if (File.Exists(png)) sp.Children.Add(new Image { Width = 150 * K, Height = 150 * K, Source = new BitmapImage(new Uri(png)), HorizontalAlignment = HorizontalAlignment.Center });
            var t = T("VibedVM", 44, true); t.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(t);
            var d = T("Віртуальні машини без зайвого клопоту. Налаштуємо все за кілька кроків.", 17, false, true);
            d.TextAlignment = TextAlignment.Center; sp.Children.Add(d);
            var go = Btn("Почнімо", () => Go(Step.Qemu)); go.HorizontalAlignment = HorizontalAlignment.Center; go.Margin = new Thickness(0, 14, 0, 0);
            go.Padding = new Thickness(40, 14, 40, 14); sp.Children.Add(go);
            return sp;
        }

        UIElement QemuPage()
        {
            var sp = new StackPanel { Spacing = 14, MaxWidth = 720 * K, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(T("QEMU", 32, true));
            switch (_q)
            {
                case QState.Checking:
                    sp.Children.Add(T("Шукаю QEMU на цьому комп'ютері…", 16));
                    _bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = _qFrac };
                    sp.Children.Add(_bar);
                    _qLabel = T(_qCur, 12, false, true);
                    sp.Children.Add(_qLabel);
                    break;
                case QState.Found:
                    sp.Children.Add(T("Знайдено", 18, true));
                    sp.Children.Add(T((_qVersion ?? "QEMU") + "\n" + _qPath, 14, false, true));
                    sp.Children.Add(T("Переходимо далі…", 14, false, true));
                    break;
                case QState.Missing:
                    sp.Children.Add(T("QEMU не знайдено. VibedVM може завантажити офіційний інсталятор для Windows і встановити його (знадобиться дозвіл адміністратора).", 16));
                    sp.Children.Add(Btn("Встановити QEMU", () => _ = InstallAsync()));
                    break;
                case QState.Downloading:
                    sp.Children.Add(T(_qMsg, 16));
                    _bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, IsIndeterminate = true };
                    sp.Children.Add(_bar);
                    break;
                case QState.Failed:
                    sp.Children.Add(T("Не вдалося: " + _qMsg, 15));
                    sp.Children.Add(Btn("Спробувати ще раз", () => _ = InstallAsync()));
                    break;
            }
            return sp;
        }

        UIElement StylePage()
        {
            var sp = new StackPanel { Spacing = 10 };
            sp.Children.Add(T("Вигляд", 32, true));
            sp.Children.Add(T("Тема", 18, true));
            var wrap = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 4, ItemWidth = 200 * K };
            foreach (var t in Themes)
            {
                var id = t.Id;
                var c = new StackPanel { Spacing = 2 };
                c.Children.Add(T(t.Name, 15, true));
                c.Children.Add(T(t.Ready ? (id == _s.Theme ? "Обрано" : "Доступно") : "Скоро", 12, false, true));
                wrap.Children.Add(Tile(c, id == _s.Theme, t.Ready, () => { _s.Theme = id; Render(); }, 188));
            }
            sp.Children.Add(wrap);
            var bt = new ToggleSwitch { Header = "Прозорість / розмиття вікна", IsOn = _s.BlurOn, OnContent = "Увімкнено", OffContent = "Вимкнено" };
            bt.Toggled += (s2, e2) => { if (_s.BlurOn != bt.IsOn) { _s.BlurOn = bt.IsOn; Render(); } };
            sp.Children.Add(bt);
            if (_s.BlurOn)
            {
                var bc = new ComboBox { Width = 380 * K, Header = "Тип" };
                bc.Items.Add("Mica (тонке, під колір шпалер)"); bc.Items.Add("Mica Alt (темніше, для вікон із заголовком)"); bc.Items.Add("Acrylic (справжнє розмиття)");
                bc.SelectedIndex = _s.BlurType == "acrylic" ? 2 : _s.BlurType == "micaalt" ? 1 : 0;
                bc.SelectionChanged += (s2, e2) =>
                {
                    var t = bc.SelectedIndex == 2 ? "acrylic" : bc.SelectedIndex == 1 ? "micaalt" : "mica";
                    if (_s.BlurType != t) { _s.BlurType = t; Render(); }
                };
                sp.Children.Add(bc);
            }
            if (_s.Theme == "md3")
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
                row.Children.Add(Btn("Кольори зі шпалер", () => _ = PickWallpaperAsync(), false));
                row.Children.Add(new TextBlock { Text = _qMsgWall, VerticalAlignment = VerticalAlignment.Center, Foreground = B(_p.TextDim), FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 * K });
                sp.Children.Add(row);
            }
            var lt = T("Розташування кнопок", 18, true); lt.Margin = new Thickness(0, 14, 0, 0); sp.Children.Add(lt);
            var lay = new StackPanel { Orientation = Orientation.Horizontal };
            lay.Children.Add(LayoutTile("virtualbox", "Як у VirtualBox", "Великі вкладки ВМ, усі дії великими кнопками зверху"));
            lay.Children.Add(LayoutTile("vmware", "Як у VMware", "Малі вкладки ВМ і компактна панель"));
            lay.Children.Add(LayoutTile("custom", "Своє", "Розставлю сам (редактор — пізніше)"));
            sp.Children.Add(lay);
            return sp;
        }

        string _qMsgWall = "Підбирає колір із того, що зараз на екрані (працює і з живими шпалерами).";

        UIElement LayoutTile(string id, string name, string desc)
        {
            var c = new StackPanel { Spacing = 6 };
            c.Children.Add(LayoutPreview(id));
            c.Children.Add(T(name, 15, true));
            c.Children.Add(T(desc, 12, false, true));
            return Tile(c, _s.Layout == id, true, () => { _s.Layout = id; Render(); }, 230);
        }

        UIElement LayoutPreview(string id)
        {
            var g = new Grid { Width = 190, Height = 96, CornerRadius = new CornerRadius(8), Background = B(_p.Bg), BorderBrush = B(_p.Outline), BorderThickness = new Thickness(1) };
            Func<double, double, double, double, Border> box = (x, y, w, h) => new Border
            {
                Width = w, Height = h, Margin = new Thickness(x, y, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Background = B(_p.Accent), CornerRadius = new CornerRadius(3), Opacity = 0.75
            };
            Func<double, double, double, double, Border> soft = (x, y, w, h) => new Border
            {
                Width = w, Height = h, Margin = new Thickness(x, y, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Background = B(_p.CardAlt), CornerRadius = new CornerRadius(3)
            };
            if (id == "virtualbox")
            {
                for (int i = 0; i < 5; i++) g.Children.Add(box(8 + i * 26, 8, 22, 22));
                g.Children.Add(soft(8, 38, 52, 50)); g.Children.Add(soft(66, 38, 116, 50));
            }
            else if (id == "vmware")
            {
                for (int i = 0; i < 4; i++) g.Children.Add(box(8 + i * 38, 6, 34, 9));
                for (int i = 0; i < 8; i++) g.Children.Add(soft(8 + i * 14, 20, 11, 8));
                g.Children.Add(soft(8, 34, 40, 54)); g.Children.Add(soft(54, 34, 128, 54));
            }
            else
            {
                g.Children.Add(new TextBlock { Text = "+", FontSize = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = B(_p.TextDim) });
            }
            return new Viewbox { Width = 190 * K, Height = 96 * K, Stretch = Stretch.Uniform, Child = g, HorizontalAlignment = HorizontalAlignment.Left };
        }

        UIElement CrashPage()
        {
            var sp = new StackPanel { Spacing = 14, MaxWidth = 720 * K, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(T("Звіти та оновлення", 32, true));
            sp.Children.Add(T("Якщо VibedVM впаде, журнал можна зберегти на цьому комп'ютері — він допоможе знайти причину. Нічого не надсилається в мережу, ти сам вирішуєш, чи ділитися файлом.", 16, false, true));
            var ts = new ToggleSwitch { Header = "Зберігати журнали збоїв локально", IsOn = _s.CrashLogs, OnContent = "Увімкнено", OffContent = "Вимкнено" };
            ts.Toggled += (s, e) => _s.CrashLogs = ts.IsOn;
            sp.Children.Add(ts);
            var au = new ToggleSwitch { Header = "Автоматично оновлювати QEMU", IsOn = _s.AutoUpdateQemu, OnContent = "Увімкнено", OffContent = "Вимкнено" };
            au.Toggled += (s2, e2) => _s.AutoUpdateQemu = au.IsOn;
            sp.Children.Add(au);
            sp.Children.Add(T("Під час оновлення Windows попросить дозвіл адміністратора. Оновлення не запускається, поки працює ВМ.", 13, false, true));
            return sp;
        }

        UIElement SmartTiles()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            Action<string, string, string> add = (id, name, desc) =>
            {
                var c = new StackPanel { Spacing = 4 };
                c.Children.Add(T(name, 16, true)); c.Children.Add(T(desc, 12, false, true));
                row.Children.Add(Tile(c, _s.SmartMode == id, true, () => { _s.SmartMode = id; Render(); }, 240));
            };
            add("on", "Так", "Для всіх ВМ");
            add("off", "Ні", "Нічого не виправляти автоматично");
            add("perVm", "Так, але для вибраних ВМ", "Вмикається окремо для кожної ВМ у налаштуваннях");
            return row;
        }

        UIElement SmartPage()
        {
            var sp = new StackPanel { Spacing = 14, MaxWidth = 900 * K, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(T("Розумне розпізнавання і виправлення помилок", 30, true));
            sp.Children.Add(T("Увімкнути? VibedVM перевіряє образ (чи завантажується він через BIOS чи UEFI), підбирає режим і сам виправляє типові збої запуску: недоступний WHPX, непідтримуваний розмір екрана та подібні.", 16, false, true));
            sp.Children.Add(SmartTiles());
            return sp;
        }

        UIElement DonePage()
        {
            var sp = new StackPanel { Spacing = 12, MaxWidth = 720 * K, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(T("Готово", 40, true));
            sp.Children.Add(T("QEMU: " + (_qPath ?? _s.QemuPath ?? "не встановлено (можна пізніше)"), 15, false, true));
            sp.Children.Add(T("Тема: " + ThemeName(_s.Theme), 15, false, true));
            sp.Children.Add(T("Розкладка: " + _s.Layout, 15, false, true));
            sp.Children.Add(T("Розумний режим: " + (_s.SmartMode == "on" ? "так" : _s.SmartMode == "off" ? "ні" : "для вибраних ВМ"), 15, false, true));
            sp.Children.Add(T("Журнали збоїв: " + (_s.CrashLogs ? "зберігати локально" : "вимкнено"), 15, false, true));
            return sp;
        }

        UIElement SettingsPage()
        {
            _s.Save(_settingsPath);
            var sp = new StackPanel { Spacing = 16 };
            sp.Children.Add(T("Налаштування", 34, true));
            sp.Children.Add(StylePage());
            sp.Children.Add(T("Журнали збоїв", 18, true));
            var ts = new ToggleSwitch { Header = "Зберігати журнали збоїв локально", IsOn = _s.CrashLogs, OnContent = "Увімкнено", OffContent = "Вимкнено" };
            ts.Toggled += (s, e) => { _s.CrashLogs = ts.IsOn; _s.Save(_settingsPath); };
            sp.Children.Add(ts);
            var dmRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            var dmT = T("Режим розробника", 18, true); dmT.VerticalAlignment = VerticalAlignment.Center;
            var dm = new ToggleSwitch { IsOn = _s.DevMode, OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            dm.Toggled += (s, e) => { _s.DevMode = dm.IsOn; _s.Save(_settingsPath); };
            dmRow.Children.Add(dmT); dmRow.Children.Add(dm);
            sp.Children.Add(dmRow);
            sp.Children.Add(T("Оновлення QEMU", 18, true));
            var au = new ToggleSwitch { Header = "Автоматично оновлювати QEMU", IsOn = _s.AutoUpdateQemu, OnContent = "Увімкнено", OffContent = "Вимкнено" };
            au.Toggled += (s, e) => { _s.AutoUpdateQemu = au.IsOn; _s.Save(_settingsPath); };
            sp.Children.Add(au);
            sp.Children.Add(Btn("Перевірити оновлення зараз", () => { _s.Save(_settingsPath); Go(Step.Main); _ = QemuUpdateAsync(true); }, false));
            sp.Children.Add(T("Розумне розпізнавання і виправлення помилок", 18, true));
            sp.Children.Add(SmartTiles());
            sp.Children.Add(T("QEMU", 18, true));
            sp.Children.Add(T(_s.QemuPath ?? _qPath ?? "Шлях ще не визначено", 14, false, true));
            sp.Children.Add(Btn("Перевірити QEMU знову", () => { Go(Step.Qemu); }, false));
            sp.Children.Add(Btn("Пройти початкове налаштування знову", () => { _s.SetupDone = false; _s.Save(_settingsPath); Go(Step.Welcome); }, false));
            return sp;
        }

        static string ThemeName(string id)
        {
            foreach (var t in Themes) if (t.Id == id) return t.Name;
            return id;
        }

        // ---------- асинхронні дії ----------
        async Task StartQemuCheck()
        {
            int token = ++_qToken;
            _q = QState.Checking; _qFrac = 0; _qCur = "";
            var path = await QemuService.DetectAsync(_s.QemuPath, (i, n, d) =>
            {
                if (token != _qToken) return;
                _qFrac = n == 0 ? 100 : i * 100.0 / n;
                _qCur = d == null ? "" : d + "  (" + Math.Min(i + 1, n) + " з " + n + ")";
                if (_bar != null) _bar.Value = _qFrac;
                if (_qLabel != null) _qLabel.Text = _qCur;
            });
            if (token != _qToken || _step != Step.Qemu) return;
            if (path == null) { _q = QState.Missing; Render(); return; }
            _qPath = path; _qVersion = null; _q = QState.Found; Render();
            _ = FetchVersionAsync(path, token);
            await Task.Delay(1000);
            if (token == _qToken && _step == Step.Qemu) Go(Step.Style);
        }

        async Task FetchVersionAsync(string path, int token)
        {
            var v = await QemuService.VersionAsync(path);
            if (token != _qToken || v == null) return;
            _qVersion = v;
            if (_step == Step.Qemu && _q == QState.Found) Render();
        }

        async Task InstallAsync()
        {
            int token = ++_qToken;
            _q = QState.Downloading; _qMsg = "Готуюсь…"; Render();
            try
            {
                var path = await QemuService.InstallAsync(
                    v => { if (_bar != null) { _bar.IsIndeterminate = false; _bar.Value = v; } },
                    m => { _qMsg = m; if (_step == Step.Qemu && _q == QState.Downloading) Render(); });
                if (token != _qToken) return;
                if (path == null) { _q = QState.Failed; _qMsg = "Інсталятор завершився, але qemu-system-x86_64.exe не знайдено."; Render(); return; }
                _qPath = path; _qVersion = await QemuService.VersionAsync(path); _q = QState.Found; Render();
                await Task.Delay(1400);
                if (token == _qToken && _step == Step.Qemu) Go(Step.Style);
            }
            catch (Exception ex)
            {
                if (token != _qToken) return;
                _q = QState.Failed; _qMsg = ex.Message; Render();
            }
        }

        async Task PickWallpaperAsync()
        {
            _qMsgWall = "Роблю знімок екрана…";
            try
            {
                AppWindow.Hide();
                await Task.Delay(500);
                var px = await Task.Run(() => ScreenSampler.Capture());
                AppWindow.Show();
                Activate();
                if (px == null) { _qMsgWall = "Не вдалося зробити знімок екрана."; Render(); return; }
                var seed = ColorMath.SeedFromBgra(px, ScreenSampler.W, ScreenSampler.H);
                _s.SeedColor = seed.ToUInt();
                _qMsgWall = "Основний колір: " + seed + ". Якщо шпалери анімовані — натисни ще раз у потрібний момент.";
            }
            catch (Exception ex) { try { AppWindow.Show(); } catch { } _qMsgWall = "Помилка: " + ex.Message; }
            Render();
        }
    }
}
