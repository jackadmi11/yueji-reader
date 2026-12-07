using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ReaderApp.Models;
using ReaderApp.Services;
using Windows.Data.Pdf;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace ReaderApp
{
    // 普通类（不继承 Page），由 MainPage 直接承载，绕开旧系统页面激活问题
    public sealed class ReaderView
    {
        private Book _book;
        private List<Book> _books;
        private ComicSource _comic;
        private PdfDocument _pdf;
        private int _index;
        private int _renderSeq;
        private bool _sliderSync;
        private bool _stripMode;
        private bool _stripLoading;
        private int _stripLoaded;
        private int _stripSeq;

        private TextBlock _titleText;
        private TextBlock _pageText;
        private ScrollViewer _scroll;
        private Image _image;
        private ScrollViewer _stripScroll;
        private StackPanel _stripPanel;
        private Slider _slider;
        private Button _prev;
        private Button _next;


        public Grid Root { get; private set; }
        public Action BackRequested { get; set; }
        public string EffectiveKind { get; set; }

        private string Kind
        {
            get { return EffectiveKind ?? (_book != null ? _book.Kind : null); }
        }

        public ReaderView()
        {
            Trace.Log("reader ctor begin");
            BuildUi();
            Trace.Log("reader ctor done");
        }

        private static readonly byte[][] ImageThemes =
        {
            new byte[] { 16, 16, 20 },
            new byte[] { 0, 0, 0 },
            new byte[] { 245, 241, 232 }
        };
        private static readonly string[] ImageThemeNames = { "深", "黑", "纸" };
        private int _imgTheme;

        private AppSettings _settings;
        private bool _rtl;

        private void ApplyDirection()
        {
            if (_book == null) return;
            _rtl = (_book.Direction ?? (_settings != null ? _settings.Direction : "ltr")) == "rtl";
            _slider.FlowDirection = _rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }

        private void BuildUi()
        {
            var root = new Grid();
            root.Background = new SolidColorBrush(Color.FromArgb(255, ImageThemes[_imgTheme][0], ImageThemes[_imgTheme][1], ImageThemes[_imgTheme][2]));

            // 顶栏只留：返回 / 标题 / 设置 / 页码；其余功能收进每本书的设置面板
            var top = new Grid { Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Color.FromArgb(200, 16, 16, 22)), VerticalAlignment = VerticalAlignment.Top };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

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

            _pageText = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Colors.White) };
            Grid.SetColumn(_pageText, 3);
            top.Children.Add(_pageText);

            _topBar = top;
            Canvas.SetZIndex(top, 10); // 悬浮条必须盖在阅读区之上
            root.Children.Add(top);

            _image = new Image
            {
                Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = new TranslateTransform()
            };

            _scroll = new ScrollViewer
            {
                ZoomMode = ZoomMode.Enabled,
                MinZoomFactor = 0.1f,
                MaxZoomFactor = 8f,
                HorizontalScrollMode = ScrollMode.Auto,
                VerticalScrollMode = ScrollMode.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Content = _image
            };
            _scroll.SizeChanged += (s, e) => { if (!_stripMode) FitImage(); };
            AttachGestures(_scroll);
            root.Children.Add(_scroll);

            _stripPanel = new StackPanel { Orientation = Orientation.Vertical };
            _stripScroll = new ScrollViewer
            {
                ZoomMode = ZoomMode.Disabled,
                HorizontalScrollMode = ScrollMode.Disabled,
                VerticalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Content = _stripPanel,
                Visibility = Visibility.Collapsed
            };
            _stripScroll.ViewChanged += StripScroll_ViewChanged;
            AttachGestures(_stripScroll);
            root.Children.Add(_stripScroll);

            var bottom = new Grid { Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Color.FromArgb(200, 16, 16, 22)), VerticalAlignment = VerticalAlignment.Bottom };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _prev = new Button { Content = "上一页" };
            _prev.Click += async (s, e) => await ShowPageAsync(_index - 1);
            Grid.SetColumn(_prev, 0);
            bottom.Children.Add(_prev);

            _slider = new Slider { Minimum = 0, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            _slider.ValueChanged += async (s, e) =>
            {
                if (_sliderSync || _book == null) return;
                if (_stripMode) await JumpStripAsync((int)e.NewValue);
                else await ShowPageAsync((int)e.NewValue);
            };
            Grid.SetColumn(_slider, 1);
            bottom.Children.Add(_slider);

            _next = new Button { Content = "下一页" };
            _next.Click += async (s, e) => await ShowPageAsync(_index + 1);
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

        private bool _ptrDown;
        private Windows.Foundation.Point _ptrStart;
        private DateTime _ptrTime;
        private bool _dragging;
        private double _dragDx;

        private TranslateTransform ImgTransform
        {
            get { return _image.RenderTransform as TranslateTransform; }
        }

        private void AnimateX(double from, double to, int ms, Action done = null)
        {
            var sb = new Windows.UI.Xaml.Media.Animation.Storyboard();
            var anim = new Windows.UI.Xaml.Media.Animation.DoubleAnimation
            {
                From = from,
                To = to,
                Duration = TimeSpan.FromMilliseconds(ms),
                EasingFunction = new Windows.UI.Xaml.Media.Animation.CubicEase { EasingMode = Windows.UI.Xaml.Media.Animation.EasingMode.EaseOut }
            };
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTarget(anim, ImgTransform);
            Windows.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(anim, "X");
            sb.Children.Add(anim);
            if (done != null) sb.Completed += (s, e) => done();
            sb.Begin();
        }

        private void AttachGestures(ScrollViewer sv)
        {
            sv.Tapped += Area_Tapped;
            sv.RightTapped += (s, e) => { e.Handled = true; ShowReaderMenu(sv, e.GetPosition(sv)); };
            sv.Holding += (s, e) =>
            {
                if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return;
                e.Handled = true;
                ShowReaderMenu(sv, e.GetPosition(sv));
            };
            // 滑动翻页：Pointer 按下/释放位移判定（Manipulation 会被 ScrollViewer 系统手势吞掉）
            sv.PointerPressed += (s, e) =>
            {
                _ptrDown = true;
                _dragging = false;
                _dragDx = 0;
                _ptrStart = e.GetCurrentPoint(sv).Position;
                _ptrTime = DateTime.Now;
                if (_barsVisible) ScheduleHideBars();
            };
            sv.PointerMoved += (s, e) =>
            {
                // 鼠标移到顶/底边缘：唤出工具栏
                if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse && !_barsVisible)
                {
                    var hp = e.GetCurrentPoint(sv).Position;
                    if (hp.Y < 12 || hp.Y > sv.ActualHeight - 12) ToggleBars(true);
                }
                if (!_ptrDown || _book == null || _stripMode) return;
                if (_scroll.ZoomFactor > 1.05f) return;
                var p = e.GetCurrentPoint(sv).Position;
                double dx = p.X - _ptrStart.X, dy = p.Y - _ptrStart.Y;
                if (!_dragging && Math.Abs(dx) > 12 && Math.Abs(dx) > Math.Abs(dy) * 1.2)
                    _dragging = true;
                if (_dragging)
                {
                    _dragDx = dx;
                    var t = ImgTransform;
                    if (t != null) t.X = dx * 0.9;
                }
            };
            sv.PointerReleased += (s, e) =>
            {
                if (!_ptrDown) return;
                _ptrDown = false;
                if (_book == null || _stripMode) { _dragging = false; return; }
                var t = ImgTransform;
                if (_dragging)
                {
                    _dragging = false;
                    double dx = _dragDx;
                    bool turn = (_settings == null || _settings.SwipeEnabled) && Math.Abs(dx) > 70;
                    if (turn)
                    {
                        int dir = dx < 0 ? 1 : -1;
                        if (_rtl) dir = -dir;
                        double w = sv.ActualWidth;
                        double from = t != null ? t.X : 0;
                        AnimateX(from, dx < 0 ? -w : w, 140, () =>
                        {
                            if (t != null) t.X = 0;
                            _ = ShowPageAsync(_index + dir, dx < 0 ? 1 : -1);
                        });
                    }
                    else
                    {
                        AnimateX(t != null ? t.X : 0, 0, 160);
                    }
                    return;
                }
                var p2 = e.GetCurrentPoint(sv).Position;
                double ddx = p2.X - _ptrStart.X, ddy = p2.Y - _ptrStart.Y;
                // 鼠标单击：与触控点按相同的分区动作
                if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse
                    && Math.Abs(ddx) < 6 && Math.Abs(ddy) < 6)
                {
                    double w2 = sv.ActualWidth;
                    if (w2 <= 0) return;
                    if (_stripMode) { ToggleBars(!_barsVisible); return; }
                    if (p2.X < w2 * 0.35) _ = ShowPageAsync(_index + (_rtl ? 1 : -1));
                    else if (p2.X > w2 * 0.65) _ = ShowPageAsync(_index + (_rtl ? -1 : 1));
                    else ToggleBars(!_barsVisible);
                    return;
                }
                if (_settings != null && !_settings.SwipeEnabled) return;
                if (_scroll.ZoomFactor > 1.05f) return; // 放大后拖动查看，不翻页
                double ms = (DateTime.Now - _ptrTime).TotalMilliseconds;
                if (ms < 800 && Math.Abs(ddx) > 80 && Math.Abs(ddx) > Math.Abs(ddy) * 1.5)
                {
                    int dir = ddx < 0 ? 1 : -1;
                    if (_rtl) dir = -dir;
                    _ = ShowPageAsync(_index + dir);
                }
            };
            sv.PointerCanceled += (s, e) =>
            {
                _ptrDown = false;
                if (_dragging) { _dragging = false; AnimateX(ImgTransform != null ? ImgTransform.X : 0, 0, 160); }
            };
        }

        private void ShowReaderMenu(ScrollViewer sv, Windows.Foundation.Point pos)
        {
            var menu = new Windows.UI.Xaml.Controls.MenuFlyout();
            var bm = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "添加书签" };
            bm.Click += async (s, e) => await AddBookmarkAsync();
            var note = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "添加标注（笔记）" };
            note.Click += async (s, e) => await AddNoteAsync();
            var prev = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "上一页", IsEnabled = _index > 0 };
            prev.Click += async (s, e) => await ShowPageAsync(_index - 1);
            var next = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "下一页", IsEnabled = _book != null && _index < _book.PageCount - 1 };
            next.Click += async (s, e) => await ShowPageAsync(_index + 1);
            var zoom = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = _scroll.ZoomFactor > 1.05f ? "还原缩放" : "放大 2.5 倍" };
            zoom.Click += (s, e) => ToggleZoom();
            var dirItem = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = _rtl ? "方向：右开→左开" : "方向：左开→右开" };
            dirItem.Click += async (s, e) =>
            {
                if (_book == null) return;
                _book.Direction = _rtl ? "ltr" : "rtl";
                ApplyDirection();
                await LibraryService.SaveAsync(_books);
                _titleText.Text = _rtl ? "已切换：右开（日漫）" : "已切换：左开";
            };
            var barsItem = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = _barsVisible ? "隐藏工具栏" : "显示工具栏" };
            barsItem.Click += (s, e) => ToggleBars(!_barsVisible);
            menu.Items.Add(bm);
            menu.Items.Add(note);
            menu.Items.Add(new Windows.UI.Xaml.Controls.MenuFlyoutSeparator());
            menu.Items.Add(prev);
            menu.Items.Add(next);
            menu.Items.Add(zoom);
            menu.Items.Add(dirItem);
            menu.Items.Add(barsItem);
            menu.ShowAt(sv, pos);
        }

        private async Task AddNoteAsync()
        {
            if (_book == null) return;
            var box = new TextBox { AcceptsReturn = true, Height = 110, PlaceholderText = "写下对当前页的标注…" };
            var dlg = new ContentDialog
            {
                Title = "标注：第" + (_index + 1) + "页",
                Content = box,
                PrimaryButtonText = "保存",
                SecondaryButtonText = "取消"
            };
            dlg.PrimaryButtonClick += async (s, e) =>
            {
                var text = box.Text.Trim();
                if (text.Length == 0) return;
                var list = await StatsService.LoadBookmarksAsync();
                list.Add(new Bookmark
                {
                    BookId = _book.Id,
                    Page = _index,
                    Label = _book.Title + " · 第" + (_index + 1) + "页",
                    Note = text,
                    CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                });
                await StatsService.SaveBookmarksAsync(list);
                _titleText.Text = "已加标注：" + (_index + 1) + "页";
            };
            await dlg.ShowAsync();
        }

        private void Area_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_book == null) return;
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) return; // 鼠标走 PointerReleased
            var sv = (ScrollViewer)sender;
            var pos = e.GetPosition(sv);
            double w = sv.ActualWidth;
            if (w <= 0) return;
            if (_stripMode) { ToggleBars(!_barsVisible); return; }
            if (pos.X < w * 0.35) _ = ShowPageAsync(_index + (_rtl ? 1 : -1));
            else if (pos.X > w * 0.65) _ = ShowPageAsync(_index + (_rtl ? -1 : 1));
            else ToggleBars(!_barsVisible);
        }

        private async Task ToggleModeAsync()
        {
            if (_book == null) return;
            _stripMode = !_stripMode;
            if (_stripMode)
            {
                _scroll.Visibility = Visibility.Collapsed;
                _stripScroll.Visibility = Visibility.Visible;
                _prev.IsEnabled = false;
                _next.IsEnabled = false;
                await BuildStripAsync();
            }
            else
            {
                _stripScroll.Visibility = Visibility.Collapsed;
                _scroll.Visibility = Visibility.Visible;
                await ShowPageAsync(_index);
            }
        }

        private double[] _stripHeights;

        private async Task BuildStripAsync()
        {
            int seq = ++_stripSeq;
            _stripPanel.Children.Clear();
            _stripLoaded = 0;
            _stripLoading = false;
            _stripHeights = new double[_book.PageCount];
            double vw = _stripScroll.ViewportWidth > 0 ? _stripScroll.ViewportWidth : 400;
            for (int i = 0; i < _book.PageCount; i++)
            {
                _stripHeights[i] = vw * 1.4;
                var img = new Image
                {
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Width = vw,
                    Height = vw * 1.4,
                    Tag = i
                };
                _stripPanel.Children.Add(img);
            }
            await LoadStripWindowAsync(_index, seq);
            await JumpStripAsync(_index);
        }

        private async Task LoadStripWindowAsync(int center, int seq)
        {
            if (_stripLoading || _book == null) return;
            _stripLoading = true;
            try
            {
                int lo = Math.Max(0, center - 2);
                int hi = Math.Min(_book.PageCount - 1, center + 5);
                double vw = _stripScroll.ViewportWidth > 0 ? _stripScroll.ViewportWidth : 400;
                // 按物理像素解码：高分屏（如 Lumia 950 缩放 350%）下 vw 是逻辑像素，
                // 直接用它解码会被拉伸约 3.5 倍导致模糊；乘缩放系数并放宽上限
                double scale = 1;
                try { scale = Windows.Graphics.Display.DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel; } catch { }
                if (scale < 1) scale = 1;
                int decodeWidth = (int)Math.Min(2560, Math.Max(640, vw * scale));
                for (int i = lo; i <= hi; i++)
                {
                    if (seq != _stripSeq) return;
                    var img = _stripPanel.Children[i] as Image;
                    if (img == null || img.Source != null) continue;
                    try
                    {
                        var bmp = await DecodePageAsync(i, decodeWidth);
                        if (seq != _stripSeq) return;
                        img.Source = bmp;
                        img.Height = bmp.PixelWidth > 0 ? vw * bmp.PixelHeight / bmp.PixelWidth : vw * 1.4;
                        if (_stripHeights != null && i < _stripHeights.Length) _stripHeights[i] = img.Height;
                    }
                    catch { }
                    if (i >= _stripLoaded) _stripLoaded = i + 1;
                }
            }
            finally { _stripLoading = false; }
        }

        private async Task JumpStripAsync(int index)
        {
            if (_book == null || index < 0 || index >= _stripPanel.Children.Count) return;
            await LoadStripWindowAsync(index, _stripSeq);
            double y = 0;
            if (_stripHeights != null)
                for (int i = 0; i < index && i < _stripHeights.Length; i++) y += _stripHeights[i];
            _stripScroll.ChangeView(null, y, null, true);
            _index = index;
            UpdatePageUi(index);
        }

        private async void StripScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            if (!_stripMode || _book == null) return;
            double top = _stripScroll.VerticalOffset;
            double acc = 0;
            int cur = 0;
            if (_stripHeights != null)
            {
                for (int i = 0; i < _stripHeights.Length; i++)
                {
                    if (acc + _stripHeights[i] > top + 10) { cur = i; break; }
                    acc += _stripHeights[i];
                    cur = i;
                }
            }
            if (cur != _index)
            {
                _index = cur;
                UpdatePageUi(cur);
                _book.CurrentPage = cur;
                await LibraryService.SaveAsync(_books);
            }
            await LoadStripWindowAsync(cur, _stripSeq);
        }

        private void UpdatePageUi(int index)
        {
            _pageText.Text = (index + 1) + " / " + _book.PageCount;
            _sliderSync = true;
            _slider.Value = index;
            _sliderSync = false;
            if (!_stripMode)
            {
                _prev.IsEnabled = index > 0;
                _next.IsEnabled = index < _book.PageCount - 1;
            }
        }

        private Windows.Storage.StorageFolder _pagesFolder;
        private System.Collections.Generic.List<Windows.Storage.StorageFile> _pageFiles;

        private async Task EnsurePagesAsync()
        {
            if (_pageFiles != null) return;
            _pagesFolder = await Windows.Storage.ApplicationData.Current.LocalFolder.GetFolderAsync("pages_" + _book.Id);
            var files = await _pagesFolder.GetFilesAsync();
            _pageFiles = files.OrderBy(f => f.Name).ToList();
        }

        private async Task<BitmapImage> DecodePageAsync(int index, int width = 1440)
        {
            if (width < 64) width = 64;
            if (Kind == "comicimg")
            {
                await EnsurePagesAsync();
                var bmp = new BitmapImage();
                bmp.DecodePixelWidth = width;
                using (var s = await _pageFiles[index].OpenStreamForReadAsync())
                {
                    var ms = new MemoryStream();
                    await s.CopyToAsync(ms);
                    ms.Position = 0;
                    await bmp.SetSourceAsync(ms.AsRandomAccessStream());
                }
                return bmp;
            }
            if (Kind == "comic")
            {
                string kind = _comic.PageKind(index);
                using (var s = _comic.OpenPage(index))
                {
                    if (kind == "webp") return await WebPHelper.DecodeAsync(s, width);
                    var bmp = new BitmapImage();
                    bmp.DecodePixelWidth = width;
                    var ms = new MemoryStream();
                    await s.CopyToAsync(ms);
                    ms.Position = 0;
                    await bmp.SetSourceAsync(ms.AsRandomAccessStream());
                    return bmp;
                }
            }
            else
            {
                var bmp = new BitmapImage();
                using (var page = _pdf.GetPage((uint)index))
                {
                    var ms = new InMemoryRandomAccessStream();
                    var opts = new PdfPageRenderOptions { DestinationWidth = (uint)width };
                    await page.RenderToStreamAsync(ms, opts);
                    ms.Seek(0);
                    await bmp.SetSourceAsync(ms);
                }
                return bmp;
            }
        }

        private int _prefetchIndex = -1;
        private BitmapImage _prefetchBmp;
        private bool _prefetching;

        private async void PrefetchNext(int index)
        {
            if (_book == null || index >= _book.PageCount || _prefetching) return;
            if (_prefetchIndex == index && _prefetchBmp != null) return;
            _prefetching = true;
            try
            {
                var bmp = await DecodePageAsync(index);
                _prefetchIndex = index;
                _prefetchBmp = bmp;
            }
            catch { }
            finally { _prefetching = false; }
        }

        private void FitImage()
        {
            try
            {
                var bmp = _image.Source as BitmapImage;
                if (bmp == null || bmp.PixelWidth <= 0 || bmp.PixelHeight <= 0) return;
                double vw = _scroll.ViewportWidth, vh = _scroll.ViewportHeight;
                if (vw <= 0 || vh <= 0) return;
                double scale = Math.Min(vw / bmp.PixelWidth, vh / bmp.PixelHeight);
                double w = bmp.PixelWidth * scale, h = bmp.PixelHeight * scale;
                if (double.IsNaN(_image.Width) || double.IsNaN(_image.Height)
                    || Math.Abs(_image.Width - w) > 0.5 || Math.Abs(_image.Height - h) > 0.5)
                {
                    _image.Width = w;
                    _image.Height = h;
                }
            }
            catch { }
        }

        public async Task OpenAsync(string bookId)
        {
            try
            {
                Trace.Log("open begin id=" + bookId);
                _books = await LibraryService.LoadAsync();
                _book = LibraryService.Find(_books, bookId);
                if (_book == null) { if (BackRequested != null) BackRequested(); return; }

                _settings = await SettingsService.LoadAsync();
                _imgTheme = _book.ImgThemeOverride > 0 ? (_book.ImgThemeOverride - 1) % ImageThemes.Length : _settings.ImgTheme % ImageThemes.Length;
                Root.Background = new SolidColorBrush(Color.FromArgb(255, ImageThemes[_imgTheme][0], ImageThemes[_imgTheme][1], ImageThemes[_imgTheme][2]));
                ApplyDirection();
                _titleText.Text = _book.Title;
                var file = await LibraryService.ResolveFileAsync(_book);
                Trace.Log("file resolved kind=" + Kind);
                if (Kind == "comic") _comic = await ComicSource.OpenAsync(file);
                else if (Kind == "pdf") _pdf = await PdfDocument.LoadFromFileAsync(file);
                else if (Kind == "comicimg")
                {
                    bool hasPages = false;
                    try
                    {
                        await Windows.Storage.ApplicationData.Current.LocalFolder.GetFolderAsync("pages_" + _book.Id);
                        hasPages = true;
                    }
                    catch { }
                    if (!hasPages)
                    {
                        _titleText.Text = "正在提取插图…";
                        int count = await BookImporter.ExtractPagesAsync(_book, file);
                        if (count == 0) throw new InvalidDataException("这本书里没有可提取的插图");
                        _book.PageCount = count;
                        _book.CurrentPage = 0;
                        await LibraryService.SaveAsync(_books);
                        _titleText.Text = _book.Title;
                    }
                }
                Trace.Log("source opened pages=" + _book.PageCount);

                _index = Math.Max(0, Math.Min(_book.CurrentPage, _book.PageCount - 1));
                _sliderSync = true;
                _slider.Maximum = Math.Max(0, _book.PageCount - 1);
                _slider.Value = _index;
                _sliderSync = false;
                await ShowPageAsync(_index);
                StatsService.StartSession();
                Trace.Log("open done");
            }
            catch (Exception ex)
            {
                Trace.Log("open EXCEPTION " + ex);
                _titleText.Text = "打开失败：" + ex.Message;
            }
        }

        public void Close()
        {
            _stripSeq++;
            if (_hideTimer != null) _hideTimer.Stop();
            CloseBookSettings();
            _ = StatsService.EndSessionAsync();
            if (_comic != null) { _comic.Dispose(); _comic = null; }
            _pdf = null;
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
                var p = new BookSettingsPanel(_book, false);
                p.Closed += CloseBookSettings;
                p.ModeToggled = async () => await ToggleModeAsync();
                p.ImgThemeApplied = async idx =>
                {
                    _imgTheme = idx;
                    Root.Background = new SolidColorBrush(Color.FromArgb(255, ImageThemes[idx][0], ImageThemes[idx][1], ImageThemes[idx][2]));
                    _book.ImgThemeOverride = idx + 1;
                    await LibraryService.SaveAsync(_books);
                };
                p.ZoomToggled = () => { ToggleZoom(); return Task.FromResult(0); };
                p.DirectionChanged = async rtl =>
                {
                    _book.Direction = rtl ? "rtl" : "ltr";
                    ApplyDirection();
                    await LibraryService.SaveAsync(_books);
                };
                p.SwipeChanged = enabled => Task.FromResult(0);
                p.BookmarkRequested = async () => await AddBookmarkAsync();
                p.NoteRequested = async () => { CloseBookSettings(); await AddNoteAsync(); };
                p.BarsToggled = () => ToggleBars(!_barsVisible);
                await p.OpenAsync(_rtl, false, _stripMode, _barsVisible, _scroll.ZoomFactor > 1.05f, 18, 0, _imgTheme);
                _settingsOverlay = p.Root;
                Canvas.SetZIndex(_settingsOverlay, 30);
                Root.Children.Add(_settingsOverlay);
                if (_hideTimer != null) _hideTimer.Stop();
            }
            catch (Exception ex) { Trace.Log("booksettings EXCEPTION " + ex.Message); }
        }

        private async Task AddBookmarkAsync()
        {
            if (_book == null) return;
            var list = await StatsService.LoadBookmarksAsync();
            list.Add(new Bookmark
            {
                BookId = _book.Id,
                Page = _index,
                Label = _book.Title + " · 第" + (_index + 1) + "页",
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
            });
            await StatsService.SaveBookmarksAsync(list);
            _titleText.Text = "已加书签：" + (_index + 1) + "页";
        }

        private async Task ShowPageAsync(int index, int enterDir = 0)
        {
            if (_book == null || _book.PageCount == 0) return;
            index = Math.Max(0, Math.Min(index, _book.PageCount - 1));
            _index = index;
            int seq = ++_renderSeq;

            UpdatePageUi(index);

            try
            {
                BitmapImage bmp;
                if (_prefetchIndex == index && _prefetchBmp != null)
                {
                    bmp = _prefetchBmp;
                    _prefetchIndex = -1;
                    _prefetchBmp = null;
                }
                else
                {
                    bmp = await DecodePageAsync(index);
                }
                Trace.Log("decoded seq=" + seq);
                if (seq == _renderSeq)
                {
                    _image.Source = bmp;
                    FitImage();
                    _scroll.ChangeView(null, null, 1.0f, true);
                    var t = ImgTransform;
                    if (t != null)
                    {
                        if (enterDir != 0)
                        {
                            double w = _scroll.ActualWidth;
                            t.X = enterDir * w * 0.85;
                            AnimateX(t.X, 0, 180);
                        }
                        else t.X = 0;
                    }
                    Trace.Log("page shown " + index);
                    PrefetchNext(index + 1);
                }
            }
            catch (Exception ex)
            {
                Trace.Log("render EXCEPTION " + ex);
                _titleText.Text = "渲染失败：" + ex.Message;
            }

            _book.CurrentPage = index;
            await LibraryService.SaveAsync(_books);
        }

        private void ToggleZoom()
        {
            if (double.IsNaN(_image.Width) || _image.Width <= 0) return;
            if (_scroll.ZoomFactor > 1.05f)
            {
                _scroll.ChangeView(null, null, 1f, false);
            }
            else
            {
                const float z = 2.5f;
                double ox = Math.Max(0, (_image.Width * z - _scroll.ViewportWidth) / 2);
                double oy = Math.Max(0, (_image.Height * z - _scroll.ViewportHeight) / 2);
                _scroll.ChangeView(ox, oy, z, false);
            }
        }
    }
}