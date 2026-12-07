using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ReaderApp.Services;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace ReaderApp
{
    // 专门设置页（普通类，由 MainPage 承载，避开旧系统页面激活问题）
    // 设计参考：Koodo 分组面板 / Readest 即时生效 / 静读天下可视化预览
    public sealed class SettingsView
    {
        public Grid Root { get; private set; }
        public Action BackRequested { get; set; }
        public Func<Task> ExportLog { get; set; }

        private AppSettings _s;
        private TextBlock _savedHint;
        private TextBlock _previewText;
        private Border _previewBox;
        private TextBlock _fontValue;
        private StackPanel _body;

        private static readonly Color Accent = Color.FromArgb(255, 127, 180, 255);
        private static readonly string[][] TextThemes =
        {
            new[] { "#f5f1e8", "#222222" },
            new[] { "#101014", "#c8c8c8" },
            new[] { "#ffffff", "#111111" },
            new[] { "#e8f3ea", "#243428" }
        };
        private static readonly string[] TextThemeNames = { "纸色", "夜间", "白", "绿" };
        private static readonly byte[][] ImgThemes =
        {
            new byte[] { 16, 16, 20 },
            new byte[] { 0, 0, 0 },
            new byte[] { 245, 241, 232 }
        };
        private static readonly string[] ImgThemeNames = { "深", "黑", "纸" };

        private static Color Parse(string hex)
        {
            hex = hex.TrimStart('#');
            return Color.FromArgb(255,
                Convert.ToByte(hex.Substring(0, 2), 16),
                Convert.ToByte(hex.Substring(2, 2), 16),
                Convert.ToByte(hex.Substring(4, 2), 16));
        }

        public async Task OpenAsync()
        {
            _s = await SettingsService.LoadAsync();
            BuildUi();
        }

        private async Task SaveAsync()
        {
            await SettingsService.SaveAsync(_s);
            if (_savedHint != null) _savedHint.Text = "已保存 " + DateTime.Now.ToString("HH:mm:ss");
        }

        private TextBlock GroupHeader(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Accent),
                Margin = new Thickness(0, 20, 0, 8)
            };
        }

        private TextBlock Label(string text)
        {
            return new TextBlock { Text = text, FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(255, 185, 196, 214)), Margin = new Thickness(0, 8, 0, 4) };
        }

        private void BuildUi()
        {
            var root = new Grid();
            root.Background = new SolidColorBrush(Color.FromArgb(255, 18, 18, 24));
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var top = new Grid { Padding = new Thickness(12, 10, 12, 10) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var back = new Button { Content = "← 书架" };
            back.Click += (s, e) => { if (BackRequested != null) BackRequested(); };
            if (BackRequested == null) back.Visibility = Visibility.Collapsed;
            Grid.SetColumn(back, 0);
            top.Children.Add(back);
            var title = new TextBlock { Text = "设置", FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            if (BackRequested == null) title.Visibility = Visibility.Collapsed;
            Grid.SetColumn(title, 1);
            top.Children.Add(title);
            _savedHint = new TextBlock { Text = "改动即时保存", FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 138, 147, 166)), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_savedHint, 2);
            top.Children.Add(_savedHint);
            Grid.SetRow(top, 0);
            root.Children.Add(top);

            _body = new StackPanel { MaxWidth = 680, Margin = new Thickness(16, 0, 16, 24), HorizontalAlignment = HorizontalAlignment.Stretch };
            var scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            // ── 阅读 ──
            _body.Children.Add(GroupHeader("阅读"));
            _body.Children.Add(Label("翻页方向（日本漫画选右开；每本书可单独覆盖）"));
            var dirPanel = new StackPanel { Orientation = Orientation.Horizontal };
            var dirL = ChoiceButton("左开（左→右）", _s.Direction != "rtl");
            var dirR = ChoiceButton("右开（右→左）", _s.Direction == "rtl");
            dirL.Click += async (s, e) => { _s.Direction = "ltr"; dirL.BorderBrush = new SolidColorBrush(Accent); dirR.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 64, 64, 82)); await SaveAsync(); };
            dirR.Click += async (s, e) => { _s.Direction = "rtl"; dirR.BorderBrush = new SolidColorBrush(Accent); dirL.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 64, 64, 82)); await SaveAsync(); };
            dirPanel.Children.Add(dirL); dirPanel.Children.Add(dirR);
            _body.Children.Add(dirPanel);

            _body.Children.Add(Label("滑动翻页"));
            var swipe = new ToggleSwitch { IsOn = _s.SwipeEnabled, OnContent = "开", OffContent = "关" };
            swipe.Toggled += async (s, e) => { _s.SwipeEnabled = swipe.IsOn; await SaveAsync(); };
            _body.Children.Add(swipe);

            // ── 文本外观 ──
            _body.Children.Add(GroupHeader("文本外观"));
            _previewBox = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(14), Margin = new Thickness(0, 4, 0, 8) };
            _previewText = new TextBlock { Text = "预览：阅读是一座随身携带的避难所。\nThe quick brown fox jumps over the lazy dog. 1234567890", TextWrapping = TextWrapping.Wrap };
            _previewBox.Child = _previewText;
            _body.Children.Add(_previewBox);

            var fontRow = new Grid();
            fontRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fontRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var fontSlider = new Slider { Minimum = 14, Maximum = 40, StepFrequency = 2, Value = Math.Min(40, _s.FontSize), VerticalAlignment = VerticalAlignment.Center };
            _fontValue = new TextBlock { Text = _s.FontSize + " px", FontSize = 13, Foreground = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Width = 48 };
            fontSlider.ValueChanged += async (s, e) =>
            {
                int v = (int)e.NewValue;
                if (v % 2 == 1) v++;
                _s.FontSize = v;
                _fontValue.Text = v + " px";
                _previewText.FontSize = v;
                await SaveAsync();
            };
            Grid.SetColumn(fontSlider, 0); Grid.SetColumn(_fontValue, 1);
            fontRow.Children.Add(fontSlider); fontRow.Children.Add(_fontValue);
            _body.Children.Add(Label("默认字号"));
            _body.Children.Add(fontRow);

            _body.Children.Add(Label("默认主题（点击即生效并预览）"));
            var themePanel = new StackPanel { Orientation = Orientation.Horizontal };
            var themeBtns = new List<Button>();
            for (int i = 0; i < TextThemes.Length; i++)
            {
                int idx = i;
                var b = new Button
                {
                    Content = TextThemeNames[i],
                    Background = new SolidColorBrush(Parse(TextThemes[i][0])),
                    Foreground = new SolidColorBrush(Parse(TextThemes[i][1])),
                    BorderThickness = new Thickness(2),
                    BorderBrush = new SolidColorBrush(_s.TextTheme == i ? Accent : Color.FromArgb(255, 64, 64, 82)),
                    Margin = new Thickness(0, 0, 8, 0),
                    Padding = new Thickness(16, 8, 16, 8)
                };
                b.Click += async (s, e) =>
                {
                    _s.TextTheme = idx;
                    for (int k = 0; k < themeBtns.Count; k++)
                        themeBtns[k].BorderBrush = new SolidColorBrush(k == idx ? Accent : Color.FromArgb(255, 64, 64, 82));
                    UpdatePreview();
                    await SaveAsync();
                };
                themeBtns.Add(b);
                themePanel.Children.Add(b);
            }
            _body.Children.Add(themePanel);
            UpdatePreview();
            _previewText.FontSize = _s.FontSize;

            // ── 漫画外观 ──
            _body.Children.Add(GroupHeader("漫画 / PDF 外观"));
            _body.Children.Add(Label("阅读底色"));
            var imgPanel = new StackPanel { Orientation = Orientation.Horizontal };
            var imgBtns = new List<Button>();
            for (int i = 0; i < ImgThemes.Length; i++)
            {
                int idx = i;
                var c = Color.FromArgb(255, ImgThemes[i][0], ImgThemes[i][1], ImgThemes[i][2]);
                bool light = ImgThemes[i][0] > 128;
                var b = new Button
                {
                    Content = ImgThemeNames[i],
                    Background = new SolidColorBrush(c),
                    Foreground = new SolidColorBrush(light ? Colors.Black : Colors.White),
                    BorderThickness = new Thickness(2),
                    BorderBrush = new SolidColorBrush(_s.ImgTheme == i ? Accent : Color.FromArgb(255, 64, 64, 82)),
                    Margin = new Thickness(0, 0, 8, 0),
                    Padding = new Thickness(20, 8, 20, 8)
                };
                b.Click += async (s, e) =>
                {
                    _s.ImgTheme = idx;
                    for (int k = 0; k < imgBtns.Count; k++)
                        imgBtns[k].BorderBrush = new SolidColorBrush(k == idx ? Accent : Color.FromArgb(255, 64, 64, 82));
                    await SaveAsync();
                };
                imgBtns.Add(b);
                imgPanel.Children.Add(b);
            }
            _body.Children.Add(imgPanel);

            // ── 数据与关于 ──
            _body.Children.Add(GroupHeader("数据与关于"));
            var ver = Windows.ApplicationModel.Package.Current.Id.Version;
            _body.Children.Add(new TextBlock { Text = "阅己 Reader v" + ver.Major + "." + ver.Minor + "." + ver.Build + " · GPLv3 · 全程本地运行", FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(255, 138, 147, 166)), TextWrapping = TextWrapping.Wrap });
            var actPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var exportBtn = new Button { Content = "导出日志", Margin = new Thickness(0, 0, 8, 0) };
            exportBtn.Click += async (s, e) => { if (ExportLog != null) await ExportLog(); };
            var resetBtn = new Button { Content = "恢复默认设置" };
            resetBtn.Click += async (s, e) =>
            {
                var confirm = new Windows.UI.Popups.MessageDialog("将全局设置恢复为默认值？\n每本书的单独设置不受影响。", "恢复默认");
                confirm.Commands.Add(new Windows.UI.Popups.UICommand("恢复", async cmd =>
                {
                    _s = new AppSettings();
                    await SettingsService.SaveAsync(_s);
                    _body.Children.Clear();
                    BuildUiBodyOnly();
                }));
                confirm.Commands.Add(new Windows.UI.Popups.UICommand("取消"));
                await confirm.ShowAsync();
            };
            actPanel.Children.Add(exportBtn); actPanel.Children.Add(resetBtn);
            _body.Children.Add(actPanel);
            _body.Children.Add(new TextBlock { Text = "每本书的专属设置：书架长按/右键该书 → 编辑信息", FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 107, 114, 128)), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap });

            Root = root;
        }

        private void BuildUiBodyOnly()
        {
            // 恢复默认后重建整页
            var old = Root;
            BuildUi();
            if (old == null) return;
            var panel = old.Parent as Panel;
            if (panel != null)
            {
                int row = Grid.GetRow(old);
                int span = Grid.GetRowSpan(old);
                panel.Children.Remove(old);
                Grid.SetRow(Root, row);
                Grid.SetRowSpan(Root, span);
                panel.Children.Add(Root);
            }
            else if (old.Parent is ContentControl cc)
            {
                cc.Content = Root;
            }
        }

        private Button ChoiceButton(string text, bool selected)
        {
            return new Button
            {
                Content = text,
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(selected ? Accent : Color.FromArgb(255, 64, 64, 82)),
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(14, 8, 14, 8)
            };
        }

        private void UpdatePreview()
        {
            if (_previewBox == null || _previewText == null) return;
            var t = TextThemes[_s.TextTheme % TextThemes.Length];
            _previewBox.Background = new SolidColorBrush(Parse(t[0]));
            _previewText.Foreground = new SolidColorBrush(Parse(t[1]));
        }
    }
}