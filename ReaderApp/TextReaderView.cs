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
        private Button _prev, _next;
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

            // 顶栏只留：返回 / 标题 / 设置 / 页码；其余功能全部收进每本书的设置面板
            var top = new Grid { Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Color.FromArgb(200, 16, 16, 22)), VerticalAlignment = VerticalAlignment.Top };
            for (int i = 0; i < 4; i++)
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

            var setBtn = new Button { Content = "⚙ 设置", Margin = new Thickness(0, 0, 8, 0) };
            setBtn.Click += async (s, e) => await OpenBookSettingsAsync();
            Grid.SetColumn(setBtn, 2);
            top.Children.Add(setBtn);

            _pageText = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Colors.White) };
            Grid.SetColumn(_pageText, 3);
            top.Children.Add(_pageText);

            _topBar = top;
            Canvas.SetZIndex(top, 10); // 悬浮条必须盖在阅读区之上
            root.Children.Add(top);

            // 双通道输入：触控走 XAML 事件（15254 真机验证可用），鼠标走页面脚本（桌面验证可用）；
            // C# 侧按时间戳去重，防止两层同时上报造成双触发
            _web = new WebView();
            _web.ScriptNotify += Web_ScriptNotify;
            // 诊断 + 首屏唤醒：15254 的 WebView 首次渲染不合成（黑屏），
            // 切后台回来才画——等效做法是加载后主动轻推滚动触发重绘
            _web.NavigationCompleted += async (s, e) =>
            {
                Services.Trace.Log("text navdone ok=" + e.IsSuccess + " status=" + e.WebErrorStatus
                    + " webW=" + _web.ActualWidth + " webH=" + _web.ActualHeight);
                if (!e.IsSuccess) return;
                try
                {
                    await Task.Delay(450);
                    await _web.InvokeScriptAsync("eval", new[] { "__nudge&&__nudge();" });
                    // 15254 首帧不合成：微动布局无效，改用 Visibility 切换——
                    // 让系统走一遍"移除/重建视觉树"，等效切后台回来的强制重绘
                    _web.Visibility = Visibility.Collapsed;
                    await Task.Delay(90);
                    _web.Visibility = Visibility.Visible;
                    Services.Trace.Log("text repaint cycle 1");
                    await Task.Delay(800);
                    await _web.InvokeScriptAsync("eval", new[] { "__nudge&&__nudge();" });
                    _web.Visibility = Visibility.Collapsed;
                    await Task.Delay(90);
                    _web.Visibility = Visibility.Visible;
                    Services.Trace.Log("text repaint cycle 2");
                }
                catch { }
            };
            _web.Tapped += (s, e) =>
            {
                if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) return;
                var p = e.GetPosition(_web);
                Services.Trace.Log("xaml tap " + (int)p.X + "," + (int)p.Y);
                CancelJsLongPress();
                CancelJsMenu("xaml tap");
                HandleZoneTap(p.X, p.Y);
            };
            _web.RightTapped += (s, e) => { e.Handled = true; CancelJsMenu("righttap"); Services.Trace.Log("xaml righttap"); TryShowMenu(e.GetPosition(_web)); };
            _web.Holding += (s, e) =>
            {
                if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return;
                e.Handled = true;
                CancelJsMenu("holding");
                Services.Trace.Log("xaml holding");
                TryShowMenu(e.GetPosition(_web));
            };
            _web.PointerPressed += (s, e) =>
            {
                if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) return;
                _touchDown = true;
                _touchSeen = true;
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
                _font = _book.FontSizeOverride > 0 ? _book.FontSizeOverride : settings.FontSize;
                _theme = _book.TextThemeOverride > 0 ? (_book.TextThemeOverride - 1) % TextThemes.Length : settings.TextTheme % TextThemes.Length;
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
                Services.Trace.Log("text open kind=" + _book.Kind + " chapters=" + chapters.Count + " idx=" + _index + " scroll=" + _scrollMode + " font=" + _font);
                await ShowChapterAsync(_index);
                StatsService.StartSession();
            }
            catch (Exception ex)
            {
                Services.Trace.Log("text open EXCEPTION " + ex);
                _titleText.Text = "打开失败：" + ex.Message;
            }
        }

        public void Close()
        {
            if (_hideTimer != null) _hideTimer.Stop();
            if (_jsMenuTimer != null) _jsMenuTimer.Stop();
            CloseBookSettings();
            _ = StatsService.EndSessionAsync();
            if (_epub != null) { _epub.Dispose(); _epub = null; }
            _txt = null;
        }

        private Grid _settingsOverlay;

        private void CloseBookSettings()
        {
            if (_settingsOverlay != null && Root != null)
            {
                Root.Children.Remove(_settingsOverlay);
                _settingsOverlay = null;
            }
        }

        private async Task OpenBookSettingsAsync()
        {
            if (_book == null || _settingsOverlay != null) return;
            try
            {
                var p = new BookSettingsPanel(_book, true);
                p.Closed += CloseBookSettings;
                p.FontApplied = async v =>
                {
                    if (v == _font) return;
                    _font = v;
                    _book.FontSizeOverride = v;
                    await LibraryService.SaveAsync(_books);
                    await ShowChapterAsync(_index, true);
                };
                p.ThemeApplied = async idx =>
                {
                    _theme = idx;
                    _book.TextThemeOverride = idx + 1;
                    await LibraryService.SaveAsync(_books);
                    await ShowChapterAsync(_index, true);
                };
                p.ScrollModeChanged = async scroll =>
                {
                    _scrollMode = scroll;
                    _book.TextLayout = scroll ? "scroll" : "paged";
                    await LibraryService.SaveAsync(_books);
                    await ShowChapterAsync(_index, true);
                };
                p.DirectionChanged = async rtl =>
                {
                    _rtl = rtl;
                    _book.Direction = rtl ? "rtl" : "ltr";
                    await LibraryService.SaveAsync(_books);
                };
                p.SwipeChanged = enabled => Task.FromResult(0);
                p.TocRequested = () =>
                {
                    _tocList.Visibility = Visibility.Visible;
                    ToggleBars(true);
                    return Task.FromResult(0);
                };
                p.BookmarkRequested = async () => { await AddBookmarkAsync(); };
                p.NoteRequested = async () => { CloseBookSettings(); await AddNoteAsync(); };
                p.BarsToggled = () => ToggleBars(!_barsVisible);
                await p.OpenAsync(_rtl, _scrollMode, false, _barsVisible, false, _font, _theme, 0);
                _settingsOverlay = p.Root;
                Canvas.SetZIndex(_settingsOverlay, 30);
                Root.Children.Add(_settingsOverlay);
                if (_hideTimer != null) _hideTimer.Stop();
            }
            catch (Exception ex) { Services.Trace.Log("booksettings EXCEPTION " + ex.Message); }
        }

        private int _subPage, _subCount = 1;
        private bool _rtl;
        private bool _scrollMode;
        private double _restoreFrac = -1;   // 调字号/换主题/切模式后按进度回原位
        private double _scrollFrac;          // 滚动模式当前进度
        private bool _touchDown;
        private Windows.Foundation.Point _touchStart;
        private DateTime _touchTime;
        private DateTime _lastTapAt, _lastMenuAt;

        // 双通道去重：XAML 触控与页面脚本可能同时上报同一动作
        private void HandleZoneTap(double x, double y)
        {
            CancelJsMenu("tap");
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

        private async void CancelJsLongPress()
        {
            try { await _web.InvokeScriptAsync("eval", new[] { "if(__lp){clearTimeout(__lp);__lp=null;}" }); }
            catch { }
        }

        private double _jsViewW;
        // JS 的 CSS 像素 → XAML 逻辑像素。viewport 声明生效时两者 1:1；
        // 若内核仍按虚拟视口缩放（diag 会报出来），按实测比例换算兜底。
        private double JsToXamlScale()
        {
            if (_jsViewW > 0 && _web != null && _web.ActualWidth > 0)
                return _web.ActualWidth / _jsViewW;
            return 1;
        }

        private void TryShowMenu(Windows.Foundation.Point pos)
        {
            if ((DateTime.Now - _lastMenuAt).TotalMilliseconds < 600) return;
            _lastMenuAt = DateTime.Now;
            try { ShowTextMenu(pos); }
            catch (Exception ex) { Services.Trace.Log("menu EXCEPTION " + ex); }
        }

        // 点按优先判定：菜单消息到达时，若最近 800ms 内发生过点按（或手指已抬起），
        // 一律判定为单击并丢弃；短暂挂起只为等待可能晚到的点按信号，弹出前再复查一次。
        // 真长按期间不存在点按，菜单正常放行；XAML Holding/RightTapped 通道不受影响。
        private DispatcherTimer _jsMenuTimer;
        private Windows.Foundation.Point _jsMenuPos;

        private bool _touchSeen; // 是否见过 XAML 按下事件（没见过就不能用"已抬起"否决）

        private bool TapRecently()
        {
            if ((DateTime.Now - _lastTapAt).TotalMilliseconds < 800) return true;
            if (_touchSeen && !_touchDown) return true;
            return false;
        }

        private void ScheduleJsMenu(Windows.Foundation.Point pos)
        {
            if (TapRecently())
            {
                Services.Trace.Log("js menu dropped (tap priority)");
                return;
            }
            _jsMenuPos = pos;
            if (_jsMenuTimer == null)
            {
                _jsMenuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _jsMenuTimer.Tick += (s, e) =>
                {
                    _jsMenuTimer.Stop();
                    if (TapRecently()) { Services.Trace.Log("js menu dropped at fire (tap priority)"); return; }
                    Services.Trace.Log("js menu fired");
                    TryShowMenu(_jsMenuPos);
                };
            }
            _jsMenuTimer.Stop();
            _jsMenuTimer.Start();
        }

        private void CancelJsMenu(string reason)
        {
            if (_jsMenuTimer != null && _jsMenuTimer.IsEnabled)
            {
                _jsMenuTimer.Stop();
                Services.Trace.Log("js menu cancelled by " + reason);
            }
        }

        private async void Web_ScriptNotify(object sender, NotifyEventArgs e)
        {
            try
            {
                string v = e.Value ?? "";
                // 诊断：高频进度消息不记，其余全记，便于手机端取证
                if (!v.StartsWith("sc:") && !v.StartsWith("pg:") && v != "act:1" && v != "hov:1")
                    Services.Trace.Log("text notify " + v);
                await HandleNotifyAsync(v);
            }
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
            else if (v.StartsWith("diag:"))
            {
                // 记录页面自报的视口宽：JS 坐标→XAML 坐标的换算兜底
                var m = Regex.Match(v, @"w=(\d+)");
                double w;
                if (m.Success && double.TryParse(m.Groups[1].Value, out w) && w > 0) _jsViewW = w;
            }
            else if (v.StartsWith("tap:"))
            {
                var parts = v.Split(':');
                double x, y;
                if (parts.Length >= 3
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
                    && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y))
                    HandleZoneTap(x * JsToXamlScale(), y * JsToXamlScale());
            }
            else if (v.StartsWith("swipe:"))
            {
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
                    ScheduleJsMenu(new Windows.Foundation.Point(x * JsToXamlScale(), y * JsToXamlScale()));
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
            // 钳制到 WebView 可视范围内：任何来源的坐标都不允许越界
            double w = _web.ActualWidth > 0 ? _web.ActualWidth : 320;
            double h = _web.ActualHeight > 0 ? _web.ActualHeight : 480;
            double x = double.IsNaN(pos.X) ? w / 2 : Math.Max(4, Math.Min(w - 4, pos.X));
            double y = double.IsNaN(pos.Y) ? h / 2 : Math.Max(4, Math.Min(h - 4, pos.Y));
            try { menu.ShowAt(_web, new Windows.Foundation.Point(x, y)); }
            catch (Exception ex)
            {
                Services.Trace.Log("menu anchor EXCEPTION " + ex.Message);
                try { menu.ShowAt(_web); } catch { }
            }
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
                "if(__scroll){var h=document.documentElement.scrollHeight-window.innerHeight;" +
                "if(__rf>=0&&h>0)window.scrollTo(0,__rf*h);" +
                "window.external.notify('pg:0:1');" +
                "window.external.notify('diag:w='+window.innerWidth+' h='+window.innerHeight+' sh='+document.documentElement.scrollHeight+' scroll=1');return;}" +
                "var cs=window.getComputedStyle(c);" +
                "__s=c.clientWidth-parseFloat(cs.paddingLeft)-parseFloat(cs.paddingRight);" +
                "if(__s<50)__s=50;" +
                "c.style.columnWidth=__s+'px';" +
                "__n=Math.max(1,Math.ceil((c.scrollWidth-32)/(__s+32)));" +
                "if(__rf>=0){__p=Math.min(__n-1,Math.floor(__rf*__n));__rf=-1;}" +
                "if(__p>=__n)__p=__n-1;" +
                "c.style.transition='none';" +
                "c.style.transform='translateX('+(-__p*(__s+32))+'px)';" +
                "window.external.notify('pg:'+__p+':'+__n);" +
                "window.external.notify('diag:w='+window.innerWidth+' h='+window.innerHeight+' s='+__s+' n='+__n+' sw='+c.scrollWidth+' sh='+c.scrollHeight);}" +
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
                "window.addEventListener('load',function(){setTimeout(__init,50);});" +
                "window.addEventListener('resize',function(){__w();});" +
                // 首屏唤醒：微滚动+强制回流，触发 15254 WebView 的合成器重绘
                "function __nudge(){try{" +
                "if(__scroll){var y=window.pageYOffset;window.scrollTo(0,y+1);window.scrollTo(0,y);}" +
                "else{var c=document.getElementById('ct');if(c){var t=c.style.transform;" +
                "c.style.transform='translateX(1px)';void c.offsetWidth;c.style.transform=t;}}" +
                "document.documentElement.style.opacity='0.999';void document.documentElement.offsetWidth;" +
                "document.documentElement.style.opacity='1';" +
                "window.external.notify('nudge:1');}catch(e){window.external.notify('nudge:err');}}" +
                "window.addEventListener('scroll',function(){if(!__scroll)return;" +
                "var h=document.documentElement.scrollHeight-window.innerHeight;" +
                "window.external.notify('sc:'+(h>0?window.pageYOffset/h:0));" +
                "if(h>0&&window.pageYOffset>=h-4)window.external.notify('edge:1');});" +
                "setTimeout(__init,300);" +
                // ── 脚本输入层（鼠标为主；触控另有 XAML 通道，C# 去重） ──
                "var __tx=0,__ty=0,__lp=null,__mv=false,__mf=false,__pd=false;" +
                "function __nt(m){try{window.external.notify(m);}catch(e){}}" +
                "window.onerror=function(m,s,l){__nt('jserr:'+m+'@'+l);return false;};" +
                "__nt('jsok:1');" +
                "__nt('diag:init w='+window.innerWidth+' h='+window.innerHeight+' body='+(document.body?document.body.children.length:-1)+' scroll='+__scroll);" +
                "document.addEventListener('pointerdown',function(e){__pd=true;" +
                "__tx=e.clientX;__ty=e.clientY;__mv=false;__mf=false;__nt('act:1');" +
                "if(e.pointerType!=='mouse'){" +
                "__lp=setTimeout(function(){__lp=null;" +
                // 触发瞬间自检：手指已抬起/移动过 → 不是长按，绝不发菜单
                "if(!__pd||__mv)return;__mf=true;__nt('menu:'+__tx+':'+__ty);},600);}});" +
                "document.addEventListener('pointermove',function(e){" +
                "if(e.pointerType==='mouse'&&(e.clientY<12||e.clientY>window.innerHeight-12))__nt('hov:1');" +
                "if(!__pd)return;" +
                "if(Math.abs(e.clientX-__tx)>10||Math.abs(e.clientY-__ty)>10){__mv=true;" +
                "if(__lp){clearTimeout(__lp);__lp=null;}}});" +
                "document.addEventListener('pointerup',function(e){if(!__pd)return;__pd=false;" +
                "if(__lp){clearTimeout(__lp);__lp=null;}if(__mf)return;" +
                "if(e.pointerType==='mouse'&&!__mv){__nt('tap:'+e.clientX+':'+e.clientY);}});" +
                "document.addEventListener('pointercancel',function(){__pd=false;if(__lp){clearTimeout(__lp);__lp=null;}});" +
                // 15254 内核 pointerup 对触控可能丢失：touchend/mouseup 一律先掐长按计时；
                // click（触控点按必触发）兜底补报 tap，C# 400ms 去重防双触发
                "document.addEventListener('touchend',function(){__pd=false;if(__lp){clearTimeout(__lp);__lp=null;}},true);" +
                "document.addEventListener('touchcancel',function(){__pd=false;if(__lp){clearTimeout(__lp);__lp=null;}},true);" +
                "document.addEventListener('mouseup',function(){__pd=false;if(__lp){clearTimeout(__lp);__lp=null;}},true);" +
                "document.addEventListener('click',function(e){if(__lp){clearTimeout(__lp);__lp=null;}" +
                "if(!__mf&&!__mv){__nt('tap:'+e.clientX+':'+e.clientY);}},true);" +
                "document.addEventListener('contextmenu',function(e){e.preventDefault();" +
                "__mf=true;if(__lp){clearTimeout(__lp);__lp=null;}" +
                "__nt('menu:'+e.clientX+':'+e.clientY);});" +
                "</script>";
            // 关键：15254 的 WebView 默认按 1024px 虚拟视口排版再整体缩放，
            // 导致 JS 坐标（CSS 像素）与 XAML 坐标（逻辑像素）差一个缩放比——
            // 菜单越界崩溃、点按分区错位的共同根因。声明 device-width 让两者 1:1。
            string viewport = "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no\">";
            // 先移除书源自带的 viewport（可能覆盖我们的声明），再统一注入
            html = Regex.Replace(html, "<meta[^>]+name\\s*=\\s*[\"']?viewport[\"']?[^>]*>", "", RegexOptions.IgnoreCase);
            string style = viewport + css + script;
            html = Regex.Replace(html, "<head(\\s[^>]*)?>", m => m.Value + style, RegexOptions.IgnoreCase);
            if (html.IndexOf("<head", StringComparison.OrdinalIgnoreCase) < 0)
            {
                if (Regex.IsMatch(html, "<html(\\s[^>]*)?>", RegexOptions.IgnoreCase))
                    html = Regex.Replace(html, "<html(\\s[^>]*)?>", m => m.Value + "<head>" + style + "</head>", RegexOptions.IgnoreCase);
                else html = "<html><head>" + style + "</head><body>" + html + "</body></html>";
            }

            Services.Trace.Log("text nav idx=" + index + " htmlLen=" + html.Length);
            _web.NavigateToString(html);

            _book.CurrentPage = index;
            await LibraryService.SaveAsync(_books);
        }
    }
}