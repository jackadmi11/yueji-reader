using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ReaderApp.Models;
using ReaderApp.Services;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace ReaderApp
{
    // 每本书的专属阅读设置面板：全屏覆盖层，大按钮竖屏友好。
    // 小说/漫画两种模式共用；只负责界面与回调，不碰阅读输入通道。
    public sealed class BookSettingsPanel
    {
        public Grid Root { get; private set; }
        public Action Closed { get; set; }

        private readonly Book _book;
        private readonly bool _isText;
        private AppSettings _settings;

        // 小说回调
        public Action<int> FontChanged;            // 字号滑条实时值（显示用）
        public Func<int, Task> FontApplied;        // 字号确定（拖动结束时）
        public Func<int, Task> ThemeApplied;       // 主题索引
        public Func<bool, Task> ScrollModeChanged; // true=滚动
        public Func<Task> TocRequested;
        public Func<Task> BookmarkRequested;
        public Func<Task> NoteRequested;

        // 漫画回调
        public Func<Task> ModeToggled;             // 翻页/条漫切换
        public Func<int, Task> ImgThemeApplied;
        public Func<Task> ZoomToggled;

        // 共用回调
        public Func<bool, Task> DirectionChanged;  // true=右开
        public Func<bool, Task> SwipeChanged;
        public Action BarsToggled;

        private bool _rtl, _scrollMode, _stripMode, _barsVisible, _zoomed;
        private int _font, _theme, _imgTheme;
        private Button _dirBtn, _scrollBtn, _modeBtn, _barsBtn, _zoomBtn;
        private TextBlock _fontLabel;

        public BookSettingsPanel(Book book, bool isText)
        {
            _book = book;
            _isText = isText;
        }

        public async Task OpenAsync(bool rtl, bool scrollMode, bool stripMode, bool barsVisible, bool zoomed,
            int font, int theme, int imgTheme)
        {
            _rtl = rtl; _scrollMode = scrollMode; _stripMode = stripMode;
            _barsVisible = barsVisible; _zoomed = zoomed;
            _font = font; _theme = theme; _imgTheme = imgTheme;
            _settings = await SettingsService.LoadAsync();
            Build();
        }

        private static TextBlock Header(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 13,
                Opacity = 0.65,
                Foreground = new SolidColorBrush(Colors.White),
                Margin = new Thickness(2, 14, 0, 6)
            };
        }

        private static Button Big(string text)
        {
            return new Button
            {
                Content = text,
                MinHeight = 46,
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
        }

        private void Build()
        {
            var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(238, 14, 14, 18)) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var head = new Grid { Padding = new Thickness(10, 8, 10, 8) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new TextBlock
            {
                Text = "阅读设置 · " + (_book != null ? _book.Title : ""),
                FontSize = 16,
                Foreground = new SolidColorBrush(Colors.White),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(title, 0);
            head.Children.Add(title);
            var close = new Button { Content = "✕ 关闭", MinHeight = 40 };
            close.Click += (s, e) => { if (Closed != null) Closed(); };
            Grid.SetColumn(close, 1);
            head.Children.Add(close);
            root.Children.Add(head);

            var panel = new StackPanel { Padding = new Thickness(14, 0, 14, 20) };
            var scroll = new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollMode = ScrollMode.Disabled
            };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            if (_isText)
            {
                // ── 字号 ──
                panel.Children.Add(Header("字号"));
                var fontRow = new Grid();
                fontRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                fontRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var slider = new Slider
                {
                    Minimum = 14,
                    Maximum = 40,
                    StepFrequency = 1,
                    Value = _font,
                    VerticalAlignment = VerticalAlignment.Center
                };
                _fontLabel = new TextBlock
                {
                    Text = _font + " px",
                    Foreground = new SolidColorBrush(Colors.White),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 4, 0)
                };
                slider.ValueChanged += (s, e) =>
                {
                    _font = (int)e.NewValue;
                    _fontLabel.Text = _font + " px";
                    if (FontChanged != null) FontChanged(_font);
                };
                // 拖动结束才重排版，避免每格都刷新
                slider.PointerCaptureLost += async (s, e) => { if (FontApplied != null) await FontApplied(_font); };
                Grid.SetColumn(slider, 0);
                Grid.SetColumn(_fontLabel, 1);
                fontRow.Children.Add(slider);
                fontRow.Children.Add(_fontLabel);
                panel.Children.Add(fontRow);

                // ── 主题 ──
                panel.Children.Add(Header("主题"));
                var themeButtons = new List<Button>();
                string[] names = { "纸色", "夜间", "白", "绿" };
                string[][] colors = {
                    new[] { "#f5f1e8", "#222222" },
                    new[] { "#101014", "#c8c8c8" },
                    new[] { "#ffffff", "#111111" },
                    new[] { "#e8f3ea", "#243428" }
                };
                for (int i = 0; i < names.Length; i++)
                {
                    int idx = i;
                    var b = Big(names[i] + (i == _theme ? " ✓" : ""));
                    b.Background = new SolidColorBrush(ParseColor(colors[i][0]));
                    b.Foreground = new SolidColorBrush(ParseColor(colors[i][1]));
                    b.Click += async (s, e) =>
                    {
                        _theme = idx;
                        for (int k = 0; k < themeButtons.Count; k++)
                            themeButtons[k].Content = names[k] + (k == idx ? " ✓" : "");
                        if (ThemeApplied != null) await ThemeApplied(idx);
                    };
                    themeButtons.Add(b);
                }
                panel.Children.Add(TwoCol(themeButtons));

                // ── 翻页方式 ──
                panel.Children.Add(Header("翻页方式"));
                _scrollBtn = Big(_scrollMode ? "当前：滚动阅读（点此切分页）" : "当前：分页阅读（点此切滚动）");
                _scrollBtn.Click += async (s, e) =>
                {
                    _scrollMode = !_scrollMode;
                    _scrollBtn.Content = _scrollMode ? "当前：滚动阅读（点此切分页）" : "当前：分页阅读（点此切滚动）";
                    if (ScrollModeChanged != null) await ScrollModeChanged(_scrollMode);
                };
                panel.Children.Add(_scrollBtn);
            }
            else
            {
                // ── 阅读模式 ──
                panel.Children.Add(Header("阅读模式"));
                _modeBtn = Big(_stripMode ? "当前：条漫（点此切翻页）" : "当前：翻页（点此切条漫）");
                _modeBtn.Click += async (s, e) =>
                {
                    _stripMode = !_stripMode;
                    _modeBtn.Content = _stripMode ? "当前：条漫（点此切翻页）" : "当前：翻页（点此切条漫）";
                    if (ModeToggled != null) await ModeToggled();
                };
                _zoomBtn = Big(_zoomed ? "还原缩放" : "放大 2.5 倍");
                _zoomBtn.Click += async (s, e) =>
                {
                    _zoomed = !_zoomed;
                    _zoomBtn.Content = _zoomed ? "还原缩放" : "放大 2.5 倍";
                    if (ZoomToggled != null) await ZoomToggled();
                };
                panel.Children.Add(TwoCol(new List<Button> { _modeBtn, _zoomBtn }));

                // ── 底色 ──
                panel.Children.Add(Header("底色"));
                var bgButtons = new List<Button>();
                string[] bgNames = { "深", "黑", "纸" };
                Color[] bgColors = { Color.FromArgb(255, 16, 16, 20), Color.FromArgb(255, 0, 0, 0), Color.FromArgb(255, 245, 241, 232) };
                for (int i = 0; i < bgNames.Length; i++)
                {
                    int idx = i;
                    var b = Big(bgNames[i] + (i == _imgTheme ? " ✓" : ""));
                    b.Background = new SolidColorBrush(bgColors[i]);
                    b.Foreground = new SolidColorBrush(i == 2 ? Color.FromArgb(255, 34, 34, 34) : Colors.White);
                    b.Click += async (s, e) =>
                    {
                        _imgTheme = idx;
                        for (int k = 0; k < bgButtons.Count; k++)
                            bgButtons[k].Content = bgNames[k] + (k == idx ? " ✓" : "");
                        if (ImgThemeApplied != null) await ImgThemeApplied(idx);
                    };
                    bgButtons.Add(b);
                }
                panel.Children.Add(TwoCol(bgButtons));
            }

            // ── 翻页方向（共用） ──
            panel.Children.Add(Header("翻页方向"));
            _dirBtn = Big(_rtl ? "当前：右开（日漫）" : "当前：左开");
            _dirBtn.Click += async (s, e) =>
            {
                _rtl = !_rtl;
                _dirBtn.Content = _rtl ? "当前：右开（日漫）" : "当前：左开";
                if (DirectionChanged != null) await DirectionChanged(_rtl);
            };
            var swipeBtn = Big("滑动翻页：" + (_settings.SwipeEnabled ? "开" : "关"));
            swipeBtn.Click += async (s, e) =>
            {
                _settings.SwipeEnabled = !_settings.SwipeEnabled;
                swipeBtn.Content = "滑动翻页：" + (_settings.SwipeEnabled ? "开" : "关");
                await SettingsService.SaveAsync(_settings);
                if (SwipeChanged != null) await SwipeChanged(_settings.SwipeEnabled);
            };
            panel.Children.Add(TwoCol(new List<Button> { _dirBtn, swipeBtn }));

            // ── 快捷操作（共用） ──
            panel.Children.Add(Header("快捷操作"));
            var actButtons = new List<Button>();
            var bm = Big("添加书签");
            bm.Click += async (s, e) => { if (BookmarkRequested != null) await BookmarkRequested(); };
            actButtons.Add(bm);
            var note = Big("添加标注");
            note.Click += async (s, e) => { if (NoteRequested != null) await NoteRequested(); };
            actButtons.Add(note);
            if (_isText)
            {
                var toc = Big("章节目录");
                toc.Click += async (s, e) =>
                {
                    if (Closed != null) Closed();
                    if (TocRequested != null) await TocRequested();
                };
                actButtons.Add(toc);
            }
            _barsBtn = Big(_barsVisible ? "隐藏工具栏" : "显示工具栏");
            _barsBtn.Click += (s, e) =>
            {
                _barsVisible = !_barsVisible;
                _barsBtn.Content = _barsVisible ? "隐藏工具栏" : "显示工具栏";
                if (BarsToggled != null) BarsToggled();
            };
            actButtons.Add(_barsBtn);
            panel.Children.Add(TwoCol(actButtons));

            var hint = new TextBlock
            {
                Text = "本书的字号、主题、方向、翻页方式会自动记住，只影响这本书。滑动翻页开关是全局的。",
                FontSize = 12,
                Opacity = 0.5,
                Foreground = new SolidColorBrush(Colors.White),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 16, 0, 0)
            };
            panel.Children.Add(hint);

            Root = root;
        }

        // 两列等宽网格：按钮自动分行，竖屏大按钮友好（只用 10586 就有的老 API）
        private static Grid TwoCol(List<Button> buttons)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < buttons.Count; i++)
            {
                int row = i / 2;
                while (g.RowDefinitions.Count <= row)
                    g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(buttons[i], row);
                Grid.SetColumn(buttons[i], i % 2);
                buttons[i].Margin = new Thickness(i % 2 == 0 ? 0 : 4, 0, i % 2 == 0 ? 4 : 0, 8);
                g.Children.Add(buttons[i]);
            }
            return g;
        }

        private static Color ParseColor(string hex)
        {
            // "#rrggbb"
            byte r = Convert.ToByte(hex.Substring(1, 2), 16);
            byte g = Convert.ToByte(hex.Substring(3, 2), 16);
            byte b = Convert.ToByte(hex.Substring(5, 2), 16);
            return Color.FromArgb(255, r, g, b);
        }
    }
}