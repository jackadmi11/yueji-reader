using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ReaderApp.Models;
using ReaderApp.Services;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace ReaderApp
{
    public sealed class TextReaderView
    {
        private Book _book;
        private List<Book> _books;
        private EpubSource _epub;
        private TxtSource _txt;
        private MobiSource _mobi;
        private int _index;
        private int _font = 18;
        private double _line = 1.7;
        private bool _navSync;

        private static readonly string[][] TextThemes =
        {
            new[] { "#f5f1e8", "#222222" },
            new[] { "#101014", "#c8c8c8" },
            new[] { "#ffffff", "#111111" },
            new[] { "#e8f3ea", "#243428" }
        };
        private static readonly string[] TextThemeNames = { "纸色", "夜间", "白", "绿" };
        private int _theme;

        private TextBlock _titleText;
        private TextBlock _pageText;
        private WebView _web;
        private Slider _slider;
        private Button _prev, _next, _tocBtn, _aaBtn, _themeBtn;
        private ListView _tocList;

        public Grid Root { get; private set; }
        public Action BackRequested { get; set; }

        public TextReaderView()
        {
            BuildUi();
        }

        private void BuildUi()
        {
            var root = new Grid();
            root.Background = new SolidColorBrush(Color.FromArgb(255, 16, 16, 20));

            var top = new Grid { Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Color.FromArgb(200, 16, 16, 22)), VerticalAlignment = VerticalAlignment.Top };
            for (int i = 0; i < 8; i++)
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

            var back = new Button { Content = "← 书架" };
            back.Click += (s, e) => { if (BackRequested != null) BackRequested(); };
            Grid.SetColumn(back, 0);
            top.Children.Add(back);

            _titleText = new TextBlock
            {
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(8, 0, 8, 0),
                Foreground = new SolidColorBrush(Colors.White)
            };
            Grid.SetColumn(_titleText, 1);
            top.Children.Add(_titleText);

            _tocBtn = new Button { Content = "目录", Margin = new Thickness(0, 0, 4, 0) };
            _tocBtn.Click += (s, e) => { _tocList.Visibility = _tocList.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; };
            Grid.SetColumn(_tocBtn, 2);
            top.Children.Add(_tocBtn);

            _aaBtn = new Button { Content = "字号", Margin = new Thickness(0, 0, 4, 0) };
            _aaBtn.Click += (s, e) =>
            {
                var slider = new Slider { Minimum = 14, Maximum = 40, StepFrequency = 1, Value = _font, Width = 240 };
                var valText = new TextBlock { Text = _font + " px", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
                slider.ValueChanged += (ss, ev) => { valText.Text = (int)ev.NewValue + " px"; };
                var sp = new StackPanel { Padding = new Thickness(12) };
                sp.Children.Add(new TextBlock { Text = "字号（松开后生效）", FontSize = 12, Opacity = 0.7 });
                sp.Children.Add(slider);
                sp.Children.Add(valText);
                var fly = new Flyout { Content = sp };
                fly.Closed += async (ss, ev) =>
                {
                    int v = (int)slider.Value;
                    if (v == _font) return;
                    _font = v;
                    _aaBtn.Content = "字号" + _font;
                    if (_book != null) { _book.FontSizeOverride = _font; await LibraryService.SaveAsync(_books); }
                    await ShowChapterAsync(_index, true);
                };
                fly.ShowAt(_aaBtn);
            };
            Grid.SetColumn(_aaBtn, 3);
            top.Children.Add(_aaBtn);

            _themeBtn = new Button { Content = "纸色", Margin = new Thickness(0, 0, 4, 0) };
            _themeBtn.Click += async (s, e) =>
            {
                _theme = (_theme + 1) % TextThemes.Length;
                _themeBtn.Content = TextThemeNames[_theme];
                if (_book != null) { _book.TextThemeOverride = _theme + 1; await LibraryService.SaveAsync(_books); }
                await ShowChapterAsync(_index, true);
            };
            Grid.SetColumn(_themeBtn, 4);
            top.Children.Add(_themeBtn);

            _layoutBtn = new Button { Content = "滚动", Margin = new Thickness(0, 0, 4, 0) };
            _layoutBtn.Click += async (s, e) =>
            {
                _scrollMode = !_scrollMode;
                _layoutBtn.Content = _scrollMode ? "分页" : "滚动";
                if (_book != null) { _book.TextLayout = _scrollMode ? "scroll" : "paged"; await LibraryService.SaveAsync(_books); }
                await ShowChapterAsync(_index, true);
            };
            Grid.SetColumn(_layoutBtn, 5);
            top.Children.Add(_layoutBtn);

            var bmBtn = new Button { Content = "书签", Margin = new Thickness(0, 0, 4, 0) };
            bmBtn.Click += async (s, e) => await AddBookmarkAsync();
            Grid.SetColumn(bmBtn, 6);
            top.Children.Add(bmBtn);

            _pageText = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Colors.White) };
            Grid.SetColumn(_pageText, 7);
            top.Children.Add(_pageText);

            _topBar = top;
            Canvas.SetZIndex(top, 10); // 悬浮条必须盖在阅读区之上
            root.Children.Add(top);

            // 双通道输入：触控走 XAML 事件（15254 真机验证可用），鼠标走页面脚本（桌面验证可用）；
            // C# 侧按时间戳去重，防止两层同时上报造成双触发
            _web = new WebView();
            _web.ScriptNotify += Web_ScriptNotify;
            _web.Tapped += (s, e) =>
            {
                if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) return;
                // 点按已成立：立刻取消页面里的长按计时，防止"点按也弹菜单"
                CancelLongPress();
                var p = e.GetPosition(_web);
                HandleZoneTap(p.X, p.Y);
            };
            // 加载完成后主动补一次排版探测：15254 首屏可能黑屏，等不到 resize
            _web.NavigationCompleted += async (s, e) =>
            {
                try
                {
                    await Task.Delay(350);
                    await _web.InvokeScriptAsync("eval", new[] { "if(typeof __try==='function')__try();if(typeof __w==='function')__w();" });
                    await Task.Delay(900);
                    await _web.InvokeScriptAsync("eval", new[] { "if(typeof __w==='function')__w();" });
                }
                catch { }
            };
            _web.RightTapped += (s, e) => { e.Handled = true; TryShowMenu(e.GetPosition(_web)); };
            _web.Holding += (s, e) =>
            {
                if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return;
                e.Handled = true;
                TryShowMenu(e.GetPosition(_web));
            };
            _web.PointerPressed += (s, e) =>
            {
                if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) return;
                _touchDown = true;
                _touchStart = e.GetCurrentPoint(_web).Position;
                _touchTime = DateTime.Now;
            };
            _web.PointerReleased += async (s, e) =>
            {
                if (!_touchDown) return;
                _touchDown = false;
                if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) return;
                if (_scrollMode) return;
                var settings = await SettingsService.LoadAsync();
                if (!settings.SwipeEnabled) return;
                var p = e.GetCurrentPoint(_web).Position;
                double dx = p.X - _touchStart.X, dy = p.Y - _touchStart.Y;
                double ms = (DateTime.Now - _touchTime).TotalMilliseconds;
                if (ms < 800 && Math.Abs(dx) > 60 && Math.Abs(dx) > Math.Abs(dy) * 1.5)
                {
                    if ((DateTime.Now - _lastSwipeAt).TotalMilliseconds < 500) return;
                    _lastSwipeAt = DateTime.Now;
                    int dir = dx < 0 ? 1 : -1;
                    if (_rtl) dir = -dir;
                    await TurnPageAsync(dir);
                }
            };
            _web.PointerCanceled += (s, e) => { _touchDown = false; };
            root.Children.Add(_web);

            _tocList = new ListView
            {
                Visibility = Visibility.Collapsed,
                Background = new SolidColorBrush(Color.FromArgb(240, 24, 24, 28)),
                Width = 260,
                HorizontalAlignment = HorizontalAlignment.Left,
                SelectionMode = ListViewSelectionMode.Single
            };
            _tocList.SelectionChanged += async (s, e) =>
            {
                if (_navSync) return;
                var idx = _tocList.SelectedIndex;
                if (idx >= 0)
                {
                    _tocList.Visibility = Visibility.Collapsed;
                    await ShowChapterAsync(idx);
                }
            };
            Canvas.SetZIndex(_tocList, 10);
            root.Children.Add(_tocList);

            var bottom = new Grid { Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Color.FromArgb(200, 16, 16, 22)), VerticalAlignment = VerticalAlignment.Bottom };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _prev = new Button { Content = "上一页" };
            _prev.Click += async (s, e) => await TurnPageAsync(-1);
            Grid.SetColumn(_prev, 0);
            bottom.Children.Add(_prev);

            _slider = new Slider { Minimum = 0, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            _slider.ValueChanged += async (s, e) =>
            {
                if (_navSync || _book == null) return;
                await ShowChapterAsync((int)e.NewValue);
            };
            Grid.SetColumn(_slider, 1);
            bottom.Children.Add(_slider);

            _next = new Button { Content = "下一页" };
            _next.Click += async (s, e) => await TurnPageAsync(1);
            Grid.SetColumn(_next, 2);
            bottom.Children.Add(_next);

            _bottomBar = bottom;
            Canvas.SetZIndex(bottom, 10);
            root.Children.Add(bottom);

            Root = root;
            ScheduleHideBars();
        }

        private Grid _topBar, _bottomBar;
        private bool _barsVisible = true;
        private DispatcherTimer _hideTimer;

        private void ScheduleHideBars()
        {
            if (_hideTimer == null)
            {
                _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                _hideTimer.Tick += (s, e) => { _hideTimer.Stop(); if (_barsVisible) ToggleBars(false); };
            }
            _hideTimer.Stop();
            _hideTimer.Start();
        }

        private void ToggleBars(bool show)
        {
            _barsVisible = show;
            if (_topBar != null) FadeBar(_topBar, show ? 1 : 0);
            if (_bottomBar != null) FadeBar(_bottomBar, show ? 1 : 0);
            if (show) ScheduleHideBars();
            else if (_hideTimer != null) _hideTimer.Stop();
        }

        private static void FadeBar(UIElement bar, double to)
        {
            var sb = new Windows.UI.Xaml.Media.Animation.Storyboard();
            var anim = new Windows.UI.Xaml.Media.Animation.DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(180),
                EasingFunction = new Windows.UI.Xaml.Media.Animation.CubicEase { EasingMode = Windows.UI.Xaml.Media.Animation.EasingMode.EaseOut }
            };
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(anim, bar);
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(anim, "Opacity");
            sb.Children.Add(anim);
            sb.Begin();
            bar.IsHitTestVisible = to > 0.5;
        }

        public async Task OpenAsync(string bookId)
        {
            try
            {
                _books = await LibraryService.LoadAsync();
                _book = LibraryService.Find(_books, bookId);
                if (_book == null) { if (BackRequested != null) BackRequested(); return; }
                var settings = await SettingsService.LoadAsync();
                _rtl = (_book.Direction ?? settings.Direction) == "rtl";
                _scrollMode = _book.TextLayout == "scroll";
                if (_layoutBtn != null) _layoutBtn.Content = _scrollMode ? "分页" : "滚动";
                _font = _book.FontSizeOverride > 0 ? _book.FontSizeOverride : settings.FontSize;
                _theme = _book.TextThemeOverride > 0 ? (_book.TextThemeOverride - 1) % TextThemes.Length : settings.TextTheme % TextThemes.Length;
                _themeBtn.Content = TextThemeNames[_theme];
                _aaBtn.Content = "字号" + _font;
                _titleText.Text = _book.Title;
                var file = await LibraryService.ResolveFileAsync(_book);
                if (_book.Kind == "epub") _epub = await EpubSource.OpenAsync(file);
                else if (_book.Kind == "mobi") _mobi = await MobiSource.OpenAsync(file);
                else _txt = await TxtSource.OpenAsync(file);

                var chapters = _epub != null ? _epub.Chapters : (_mobi != null ? _mobi.Chapters : _txt.Chapters);
                _navSync = true;
                _tocList.ItemsSource = chapters;
                _tocList.DisplayMemberPath = "Title";
                _slider.Maximum = Math.Max(0, chapters.Count - 1);
                _navSync = false;

                _index = Math.Max(0, Math.Min(_book.CurrentPage, chapters.Count - 1));
                await ShowChapterAsync(_index);
                StatsService.StartSession();
            }
            catch (Exception ex)
            {
                _titleText.Text = "打开失败：" + ex.Message;
            }
        }

        public void Close()
        {
            if (_hideTimer != null) _hideTimer.Stop();
            _ = StatsService.EndSessionAsync();
            if (_epub != null) { _epub.Dispose(); _epub = null; }
            _txt = null;
        }

        private int _subPage, _subCount = 1;
        private bool _rtl;
        private bool _scrollMode;
        private Button _layoutBtn;
        private double _restoreFrac = -1;   // 调字号/换主题/切模式后按进度回原位
        private double _scrollFrac;          // 滚动模式当前进度
        private bool _touchDown;
        private Windows.Foundation.Point _touchStart;
        private DateTime _touchTime;
        private DateTime _lastTapAt, _lastMenuAt;

        // 双通道去重：XAML 触控与页面脚本可能同时上报同一动作
        private void HandleZoneTap(double x, double y)
        {
            if ((DateTime.Now - _lastTapAt).TotalMilliseconds < 400) return;
            _lastTapAt = DateTime.Now;
            double w = _web.ActualWidth, h = _web.ActualHeight;
            if (w <= 0) return;
            if (_scrollMode)
            {
                if (h > 0 && y < h * 0.2) { _ = TurnPageAsync(-1); return; }
                if (h > 0 && y > h * 0.8) { _ = TurnPageAsync(1); return; }
                ToggleBars(!_barsVisible);
                return;
            }
            if (x < w * 0.3) _ = TurnPageAsync(_rtl ? 1 : -1);
            else if (x > w * 0.7) _ = TurnPageAsync(_rtl ? -1 : 1);
            else ToggleBars(!_barsVisible);
        }

        private async Task TurnPageAsync(int dir)
        {
            try { await _web.InvokeScriptAsync("eval", new[] { "__go(" + dir + ")" }); }
            catch { }
        }

        private DateTime _lastSwipeAt;

        private async void CancelLongPress()
        {
            try { await _web.InvokeScriptAsync("eval", new[] { "if(typeof __clr==='function')__clr();" }); }
            catch { }
        }

        // 把任意来源的坐标钳制到 WebView 可视范围内（留 4px 边距），
        // 保证 MenuFlyout.ShowAt 永远不会收到窗口外的点
        private Windows.Foundation.Point ToWebPoint(double x, double y)
        {
            double w = _web != null ? _web.ActualWidth : 0;
            double h = _web != null ? _web.ActualHeight : 0;
            if (w <= 0) w = 320;
            if (h <= 0) h = 480;
            if (double.IsNaN(x) || double.IsInfinity(x)) x = w / 2;
            if (double.IsNaN(y) || double.IsInfinity(y)) y = h / 2;
            x = Math.Max(4, Math.Min(w - 4, x));
            y = Math.Max(4, Math.Min(h - 4, y));
            return new Windows.Foundation.Point(x, y);
        }

        private void TryShowMenu(Windows.Foundation.Point pos)
        {
            if ((DateTime.Now - _lastMenuAt).TotalMilliseconds < 600) return;
            _lastMenuAt = DateTime.Now;
            try { ShowTextMenu(ToWebPoint(pos.X, pos.Y)); }
            catch (Exception ex)
            {
                Services.Trace.Log("menu EXCEPTION " + ex);
                // 兜底：锚到 WebView 中心，保证菜单至少能弹出来
                try { ShowTextMenu(new Windows.Foundation.Point(_web.ActualWidth / 2, _web.ActualHeight / 2)); }
                catch (Exception ex2) { Services.Trace.Log("menu FALLBACK EXCEPTION " + ex2); }
            }
        }

        private async void Web_ScriptNotify(object sender, NotifyEventArgs e)
        {
            try { await HandleNotifyAsync(e.Value ?? ""); }
            catch (Exception ex) { Services.Trace.Log("notify EXCEPTION msg=" + (e.Value ?? "") + " " + ex); }
        }

        private async Task HandleNotifyAsync(string v)
        {
            if (v.StartsWith("pg:"))
            {
                var parts = v.Split(':');
                int p, n;
                if (parts.Length >= 3 && int.TryParse(parts[1], out p) && int.TryParse(parts[2], out n))
                {
                    _subPage = p; _subCount = Math.Max(1, n);
                    int count = _epub != null ? _epub.Chapters.Count : (_mobi != null ? _mobi.Chapters.Count : (_txt != null ? _txt.Chapters.Count : 0));
                    _pageText.Text = (_index + 1) + "/" + count + " · " + (p + 1) + "/" + _subCount;
                }
            }
            else if (v.StartsWith("sc:"))
            {
                double f;
                if (double.TryParse(v.Substring(3), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f))
                    _scrollFrac = f;
            }
            else if (v.StartsWith("tap:"))
            {
                // JS 上报的是 0~1 比例，按 WebView 实际尺寸换算成 XAML 坐标
                var parts = v.Split(':');
                double x, y;
                if (parts.Length >= 3
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
                    && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y))
                    HandleZoneTap(x * _web.ActualWidth, y * _web.ActualHeight);
            }
            else if (v.StartsWith("swipe:"))
            {
                if ((DateTime.Now - _lastSwipeAt).TotalMilliseconds < 500) return;
                _lastSwipeAt = DateTime.Now;
                int dir;
                var settings = await SettingsService.LoadAsync();
                if (settings.SwipeEnabled && int.TryParse(v.Substring(6), out dir))
                {
                    if (_rtl) dir = -dir;
                    await TurnPageAsync(dir);
                }
            }
            else if (v.StartsWith("menu:"))
            {
                var parts = v.Split(':');
                double x, y;
                if (parts.Length >= 3
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
                    && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y))
                    TryShowMenu(ToWebPoint(x * _web.ActualWidth, y * _web.ActualHeight));
            }
            else if (v.StartsWith("jserr:"))
            {
                Services.Trace.Log("JS ERROR " + v.Substring(6));
            }
            else if (v.StartsWith("jsok:"))
            {
                Services.Trace.Log("JS INIT " + v.Substring(5));
            }
            else if (v == "hov:1")
            {
                if (!_barsVisible) ToggleBars(true);
            }
            else if (v == "act:1")
            {
                if (_barsVisible) ScheduleHideBars();
            }
            else if (v == "edge:1")
            {
                int count = _epub != null ? _epub.Chapters.Count : (_mobi != null ? _mobi.Chapters.Count : (_txt != null ? _txt.Chapters.Count : 0));
                if (_index < count - 1) await ShowChapterAsync(_index + 1);
            }
            else if (v == "edge:-1")
            {
                if (_index > 0) await ShowChapterAsync(_index - 1);
            }
        }

        private void ShowTextMenu(Windows.Foundation.Point pos)
        {
            var menu = new Windows.UI.Xaml.Controls.MenuFlyout();
            var bm = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "添加书签" };
            bm.Click += async (s, e) => await AddBookmarkAsync();
            var note = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "添加标注（笔记）" };
            note.Click += async (s, e) => await AddNoteAsync();
            int count = _epub != null ? _epub.Chapters.Count : (_mobi != null ? _mobi.Chapters.Count : (_txt != null ? _txt.Chapters.Count : 0));
            var prevP = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "上一页" };
            prevP.Click += async (s, e) => await TurnPageAsync(-1);
            var nextP = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "下一页" };
            nextP.Click += async (s, e) => await TurnPageAsync(1);
            var prev = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "上一章", IsEnabled = _index > 0 };
            prev.Click += async (s, e) => await ShowChapterAsync(_index - 1);
            var next = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "下一章", IsEnabled = _index < count - 1 };
            next.Click += async (s, e) => await ShowChapterAsync(_index + 1);
            var barsItem = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = _barsVisible ? "隐藏工具栏" : "显示工具栏" };
            barsItem.Click += (s, e) => ToggleBars(!_barsVisible);
            menu.Items.Add(bm);
            menu.Items.Add(note);
            menu.Items.Add(new Windows.UI.Xaml.Controls.MenuFlyoutSeparator());
            menu.Items.Add(prevP);
            menu.Items.Add(nextP);
            menu.Items.Add(prev);
            menu.Items.Add(next);
            menu.Items.Add(barsItem);
            menu.ShowAt(_web, pos);
        }

        private async Task AddNoteAsync()
        {
            if (_book == null) return;
            var box = new TextBox { AcceptsReturn = true, Height = 110, PlaceholderText = "写下对当前章节的标注…" };
            var dlg = new ContentDialog
            {
                Title = "标注：第" + (_index + 1) + "章",
                Content = box,
                PrimaryButtonText = "保存",
                SecondaryButtonText = "取消"
            };
            dlg.PrimaryButtonClick += async (s, e) =>
            {
                var text = box.Text.Trim();
                if (text.Length == 0) return;
                var chapters = _epub != null ? _epub.Chapters : (_mobi != null ? _mobi.Chapters : _txt.Chapters);
                string label = _index < chapters.Count ? chapters[_index].Title : ("第" + (_index + 1) + "章");
                var list = await StatsService.LoadBookmarksAsync();
                list.Add(new Bookmark
                {
                    BookId = _book.Id,
                    Page = _index,
                    Label = _book.Title + " · " + label,
                    Note = text,
                    CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                });
                await StatsService.SaveBookmarksAsync(list);
                _titleText.Text = "已加标注：" + label;
            };
            await dlg.ShowAsync();
        }

        private async Task AddBookmarkAsync()
        {
            if (_book == null) return;
            var list = await StatsService.LoadBookmarksAsync();
            var chapters = _epub != null ? _epub.Chapters : (_mobi != null ? _mobi.Chapters : _txt.Chapters);
            string label = _index < chapters.Count ? chapters[_index].Title : ("第" + (_index + 1) + "章");
            list.Add(new Bookmark
            {
                BookId = _book.Id,
                Page = _index,
                Label = _book.Title + " · " + label,
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
            });
            await StatsService.SaveBookmarksAsync(list);
            _titleText.Text = "已加书签：" + label;
        }

        private async Task ShowChapterAsync(int index, bool keepPos = false)
        {
            if (_book == null) return;
            int count = _epub != null ? _epub.Chapters.Count : (_mobi != null ? _mobi.Chapters.Count : _txt.Chapters.Count);
            index = Math.Max(0, Math.Min(index, count - 1));
            // 记录当前进度，供重排版后恢复
            if (keepPos)
                _restoreFrac = _scrollMode ? _scrollFrac : (_subCount > 1 ? (double)_subPage / _subCount : 0);
            else
                _restoreFrac = -1;
            _index = index;
            _subPage = 0; _subCount = 1;

            _pageText.Text = (index + 1) + "/" + count;
            _navSync = true;
            _slider.Value = index;
            _tocList.SelectedIndex = index;
            _navSync = false;
            _prev.IsEnabled = index > 0;
            _next.IsEnabled = index < count - 1;

            string html = _epub != null ? await _epub.GetChapterHtmlAsync(index)
                : (_mobi != null ? _mobi.GetChapterHtml(index) : _txt.GetChapterHtml(index));
            string bg = TextThemes[_theme][0];
            string fg = TextThemes[_theme][1];
            string lineStr = _line.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string restoreStr = _restoreFrac >= 0 ? _restoreFrac.ToString(System.Globalization.CultureInfo.InvariantCulture) : "-1";
            string css;
            if (_scrollMode)
            {
                css = "<style>html,body{margin:0;padding:0;background:" + bg + ";color:" + fg +
                    ";font-size:" + _font + "px;line-height:" + lineStr + ";word-wrap:break-word;}" +
                    "#ct{padding:14px 16px;}" +
                    "p{margin:0 0 0.8em 0;}" +
                    "img{display:block;max-width:100%;height:auto;margin:0 auto 0.8em;}</style>";
            }
            else
            {
                css = "<style>html,body{margin:0;padding:0;background:" + bg + ";color:" + fg +
                    ";font-size:" + _font + "px;line-height:" + lineStr + ";word-wrap:break-word;overflow:hidden;height:100%;}" +
                    "#vp{overflow:hidden;width:100vw;height:100vh;}" +
                    "#ct{box-sizing:border-box;height:100vh;padding:14px 16px;column-gap:32px;column-fill:auto;}" +
                    "p{margin:0 0 0.8em 0;}" +
                    "img{display:block;max-width:100%;max-height:92vh;height:auto;margin:0 auto 0.8em;break-inside:avoid;}</style>";
            }
            string script = "<script>" +
                "var __scroll=" + (_scrollMode ? "true" : "false") + ",__p=0,__n=1,__s=0,__rf=" + restoreStr + ";" +
                "function __w(){var c=document.getElementById('ct');if(!c)return;" +
                // 15254 WebView 初次加载视口可能为 0：用实测像素显式定高，不依赖 vh
                "var vh=window.innerHeight,vw=window.innerWidth,v=document.getElementById('vp');" +
                "if(v&&vh>0){v.style.height=vh+'px';v.style.width=vw+'px';}" +
                "if(vh>0)c.style.height=vh+'px';" +
                "if(__scroll){var h=document.documentElement.scrollHeight-window.innerHeight;" +
                "if(__rf>=0&&h>0)window.scrollTo(0,__rf*h);" +
                "window.external.notify('pg:0:1');return;}" +
                "var cs=window.getComputedStyle(c);" +
                "__s=c.clientWidth-parseFloat(cs.paddingLeft)-parseFloat(cs.paddingRight);" +
                "if(__s<50)__s=50;" +
                "c.style.columnWidth=__s+'px';" +
                "__n=Math.max(1,Math.ceil((c.scrollWidth-32)/(__s+32)));" +
                "if(__rf>=0){__p=Math.min(__n-1,Math.floor(__rf*__n));__rf=-1;}" +
                "if(__p>=__n)__p=__n-1;" +
                "c.style.transition='none';" +
                "c.style.transform='translateX('+(-__p*(__s+32))+'px)';" +
                "window.external.notify('pg:'+__p+':'+__n);}" +
                "function __go(d){if(__scroll){window.scrollBy(0,d*window.innerHeight*0.9);return;}" +
                "var c=document.getElementById('ct');if(!c)return;" +
                "var t=__p+d;if(t<0){window.external.notify('edge:-1');return;}" +
                "if(t>=__n){window.external.notify('edge:1');return;}" +
                "__p=t;c.style.transition='transform .22s ease-out';" +
                "c.style.transform='translateX('+(-__p*(__s+32))+'px)';" +
                "window.external.notify('pg:'+__p+':'+__n);}" +
                "function __init(){var b=document.body;if(!b)return;" +
                "if(!document.getElementById('ct')){var c=document.createElement('div');c.id='ct';" +
                "while(b.firstChild){c.appendChild(b.firstChild);}b.appendChild(c);}" +
                "if(!__scroll&&!document.getElementById('vp')){var v=document.createElement('div');v.id='vp';" +
                "b.insertBefore(v,c);v.appendChild(c);}" +
                "__w();}" +
                // 视口就绪探测：15254 首次加载 innerWidth/Height 可能短暂为 0，
                // 每 250ms 重试直到拿到尺寸再正式排版（最多 8 秒），杜绝"黑屏等切后台"
                "var __rt=0;" +
                "function __try(){if(window.innerHeight>0&&window.innerWidth>0){__init();}" +
                "else if(__rt<32){__rt++;setTimeout(__try,250);}}" +
                "window.addEventListener('load',function(){__try();setTimeout(__w,400);});" +
                "window.addEventListener('resize',function(){__w();});" +
                "window.addEventListener('pageshow',function(){setTimeout(__w,100);});" +
                "window.addEventListener('scroll',function(){if(!__scroll)return;" +
                "var h=document.documentElement.scrollHeight-window.innerHeight;" +
                "window.external.notify('sc:'+(h>0?window.pageYOffset/h:0));" +
                "if(h>0&&window.pageYOffset>=h-4)window.external.notify('edge:1');});" +
                "__try();" +
                // ── 脚本输入层：触控+鼠标统一走此通道；坐标一律归一化为 0~1 比例上报， ──
                // ── C# 按 WebView 实际尺寸换算，杜绝 15254 高 DPI 下像素坐标越界崩溃 ──
                "var __tx=0,__ty=0,__tt=0,__lp=null,__mv=false,__mf=false,__pd=false;" +
                "function __nt(m){try{window.external.notify(m);}catch(e){}}" +
                "function __fx(v){return Math.max(0,Math.min(1,v/Math.max(1,window.innerWidth)));}" +
                "function __fy(v){return Math.max(0,Math.min(1,v/Math.max(1,window.innerHeight)));}" +
                "window.onerror=function(m,s,l){__nt('jserr:'+m+'@'+l);return false;};" +
                "__nt('jsok:2');" +
                "document.addEventListener('pointerdown',function(e){__pd=true;" +
                "__tx=e.clientX;__ty=e.clientY;__tt=Date.now();__mv=false;__mf=false;__nt('act:1');" +
                "__lp=setTimeout(function(){__lp=null;__mf=true;" +
                "__nt('menu:'+__fx(__tx)+':'+__fy(__ty));},600);});" +
                "function __clr(){if(__lp){clearTimeout(__lp);__lp=null;}}" +
                "document.addEventListener('pointermove',function(e){" +
                "if(e.pointerType==='mouse'&&(e.clientY<12||e.clientY>window.innerHeight-12))__nt('hov:1');" +
                "if(!__pd)return;" +
                "if(Math.abs(e.clientX-__tx)>10||Math.abs(e.clientY-__ty)>10){__mv=true;__clr();}});" +
                "document.addEventListener('pointerup',function(e){if(!__pd)return;__pd=false;" +
                "__clr();if(__mf)return;" +
                "var dx=e.clientX-__tx,dy=e.clientY-__ty,ms=Date.now()-__tt;" +
                "if(!__mv){__nt('tap:'+__fx(e.clientX)+':'+__fy(e.clientY));}" +
                "else if(ms<800&&Math.abs(dx)>60&&Math.abs(dx)>Math.abs(dy)*1.5){" +
                "__nt('swipe:'+(dx<0?1:-1));}});" +
                "document.addEventListener('pointercancel',function(){__pd=false;__clr();});" +
                // 15254 内核 pointerup 可能丢失：touchend/mouseup/click 一律先掐掉长按计时，
                // click 再兜底补报一次点按（C# 400ms 去重，不会双触发）
                "document.addEventListener('touchend',function(){__clr();},true);" +
                "document.addEventListener('touchcancel',function(){__pd=false;__clr();},true);" +
                "document.addEventListener('mouseup',function(){__clr();},true);" +
                "document.addEventListener('click',function(e){__clr();" +
                "if(!__mf&&!__mv){__nt('tap:'+__fx(e.clientX)+':'+__fy(e.clientY));}},true);" +
                "document.addEventListener('contextmenu',function(e){e.preventDefault();" +
                "__mf=true;if(__lp){clearTimeout(__lp);__lp=null;}" +
                "__nt('menu:'+__fx(e.clientX)+':'+__fy(e.clientY));});" +
                "</script>";
            string style = css + script;
            html = Regex.Replace(html, "<head(\\s[^>]*)?>", m => m.Value + style, RegexOptions.IgnoreCase);
            if (html.IndexOf("<head", StringComparison.OrdinalIgnoreCase) < 0)
            {
                if (Regex.IsMatch(html, "<html(\\s[^>]*)?>", RegexOptions.IgnoreCase))
                    html = Regex.Replace(html, "<html(\\s[^>]*)?>", m => m.Value + "<head>" + style + "</head>", RegexOptions.IgnoreCase);
                else html = "<html><head>" + style + "</head><body>" + html + "</body></html>";
            }

            _web.NavigateToString(html);

            _book.CurrentPage = index;
            await LibraryService.SaveAsync(_books);
        }
    }
}