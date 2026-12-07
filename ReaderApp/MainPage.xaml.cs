using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ReaderApp.Models;
using ReaderApp.Services;
using Windows.Storage.Pickers;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace ReaderApp
{
    public sealed partial class MainPage : Page
    {
        private List<Book> _books = new List<Book>();
        private readonly ObservableCollection<Book> _display = new ObservableCollection<Book>();
        private bool _filterInit;
        private Book _continueBook;
        private bool _statsBuilt, _settingsBuilt;

        public MainPage()
        {
            InitializeComponent();
            BooksGrid.ItemsSource = _display;
        }

        private async void MainPivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MainPivot == null) return;
            int idx = MainPivot.SelectedIndex;
            if (idx == 1) BuildTagLists();
            else if (idx == 2 && !_statsBuilt) { _statsBuilt = true; await BuildStatsAsync(); }
            else if (idx == 3 && !_settingsBuilt) { _settingsBuilt = true; await BuildSettingsAsync(); }
        }

        private void BuildTagLists()
        {
            var series = _books.Where(b => !string.IsNullOrEmpty(b.Series)).Select(b => b.Series).Distinct().OrderBy(x => x).ToList();
            var tags = _books.Where(b => !string.IsNullOrEmpty(b.Tags))
                .SelectMany(b => b.Tags.Split(new[] { ',', '，', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                .Distinct().OrderBy(x => x).ToList();
            SeriesList.ItemsSource = series;
            TagList.ItemsSource = tags;
        }

        private void SeriesList_ItemClick(object sender, ItemClickEventArgs e)
        {
            var s = e.ClickedItem as string;
            if (s == null) return;
            SeriesFilter.SelectedItem = s;
            MainPivot.SelectedIndex = 0;
        }

        private void TagList_ItemClick(object sender, ItemClickEventArgs e)
        {
            var t = e.ClickedItem as string;
            if (t == null) return;
            TagFilter.SelectedItem = t;
            MainPivot.SelectedIndex = 0;
        }

        private void ContinueButton_Click(object sender, RoutedEventArgs e)
        {
            if (_continueBook != null) OpenBook(_continueBook);
        }

        private void UpdateContinueCard()
        {
            _continueBook = _books.Where(b => b.PageCount > 0)
                .OrderByDescending(b => b.LastReadAt ?? "")
                .FirstOrDefault();
            if (_continueBook == null)
            {
                ContinueCard.Visibility = Visibility.Collapsed;
                return;
            }
            ContinueCard.Visibility = Visibility.Visible;
            ContinueTitle.Text = _continueBook.Title;
            ContinueProgress.Text = _continueBook.ProgressText;
            ContinueCover.Source = _continueBook.CoverImage;
        }

        private async Task UpdateTodayAsync()
        {
            var data = await Services.StatsService.LoadAsync();
            int sec; data.PerDaySeconds.TryGetValue(DateTime.Today.ToString("yyyy-MM-dd"), out sec);
            int min = sec / 60;
            TodayText.Text = "今日阅读 " + min + " 分钟";
            TodayGoal.Text = "目标 " + data.DailyGoalMinutes + " 分钟";
            TodayProgress.Maximum = Math.Max(1, data.DailyGoalMinutes);
            TodayProgress.Value = Math.Min(min, data.DailyGoalMinutes);
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            var trace = Services.Trace.ReadAndClear();
            if (!string.IsNullOrEmpty(trace) &&
                (trace.IndexOf("EXCEPTION", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 trace.IndexOf("失败", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                if (trace.Length > 400) trace = trace.Substring(trace.Length - 400);
                TraceText.Text = "上次运行异常（完整信息见“日志”）：\n" + trace;
                TraceText.Visibility = Visibility.Visible;
            }
            await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            _books = await LibraryService.LoadAsync();
            RebuildFilters();
            ApplyFilter();
            UpdateContinueCard();
            await UpdateTodayAsync();
            if (MainPivot != null && MainPivot.SelectedIndex == 1) BuildTagLists();
        }

        private void RebuildFilters()
        {
            _filterInit = true;
            var series = new List<string> { "全部系列" };
            series.AddRange(_books.Where(b => !string.IsNullOrEmpty(b.Series)).Select(b => b.Series).Distinct().OrderBy(x => x));
            var tags = new List<string> { "全部标签" };
            tags.AddRange(_books.Where(b => !string.IsNullOrEmpty(b.Tags))
                .SelectMany(b => b.Tags.Split(new[] { ',', '，', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                .Distinct().OrderBy(x => x));
            SeriesFilter.ItemsSource = series;
            TagFilter.ItemsSource = tags;
            SeriesFilter.SelectedIndex = 0;
            TagFilter.SelectedIndex = 0;
            _filterInit = false;
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (_filterInit) return;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string q = (SearchBox.Text ?? "").Trim();
            string series = SeriesFilter.SelectedItem as string;
            string tag = TagFilter.SelectedItem as string;
            _display.Clear();
            foreach (var b in _books)
            {
                if (q.Length > 0 &&
                    (b.Title ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (b.Series ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (b.Tags ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (series != null && series != "全部系列" && b.Series != series) continue;
                if (tag != null && tag != "全部标签" && (b.Tags ?? "").IndexOf(tag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _display.Add(b);
            }
            EmptyHint.Visibility = _display.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            BooksGrid.UpdateLayout();
            _ = FixWebPCoversAsync();
        }

        private async Task FixWebPCoversAsync()
        {
            foreach (var item in BooksGrid.Items)
            {
                var book = item as Book;
                if (book == null || book.CoverPath == null || !book.CoverPath.EndsWith(".webp")) continue;
                var container = BooksGrid.ContainerFromItem(item) as Windows.UI.Xaml.FrameworkElement;
                if (container == null) continue;
                var img = FindChildImage(container);
                if (img == null) continue;
                try
                {
                    var file = await Windows.Storage.ApplicationData.Current.LocalFolder.GetFileAsync(book.CoverPath);
                    using (var s = await file.OpenStreamForReadAsync())
                    {
                        img.Source = await Services.WebPHelper.DecodeAsync(s, 240);
                    }
                }
                catch { }
            }
        }

        private static Windows.UI.Xaml.Controls.Image FindChildImage(Windows.UI.Xaml.DependencyObject root)
        {
            int n = Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                var img = child as Windows.UI.Xaml.Controls.Image;
                if (img != null) return img;
                var deeper = FindChildImage(child);
                if (deeper != null) return deeper;
            }
            return null;
        }

        private async void ImportButton_Click(object sender, RoutedEventArgs e)
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".cbz");
            picker.FileTypeFilter.Add(".zip");
            picker.FileTypeFilter.Add(".pdf");
            picker.FileTypeFilter.Add(".epub");
            picker.FileTypeFilter.Add(".txt");
            picker.FileTypeFilter.Add(".mobi");
            picker.FileTypeFilter.Add(".azw3");
            picker.FileTypeFilter.Add(".azw");
            var files = await picker.PickMultipleFilesAsync();
            if (files == null || files.Count == 0) return;

            ImportButton.IsEnabled = false;
            ImportButton.Label = "导入中…";
            int ok = 0, fail = 0;
            string lastErr = "";
            foreach (var file in files)
            {
                try
                {
                    var book = await BookImporter.ImportAsync(file);
                    _books.Insert(0, book);
                    ok++;
                }
                catch (Exception ex) { fail++; lastErr = ex.Message; }
            }
            await LibraryService.SaveAsync(_books);
            await ReloadAsync();
            ImportButton.IsEnabled = true;
            ImportButton.Label = "导入";
            if (fail > 0)
                await new Windows.UI.Popups.MessageDialog("成功 " + ok + " 本，失败 " + fail + " 本。\n" + lastErr, "导入结果").ShowAsync();
        }

        private async void ManageButton_Click(object sender, RoutedEventArgs e)
        {
            if (_books.Count == 0) return;
            await ShowManageDialog(null);
        }

        private async Task ShowManageDialog(Book preselect)
        {
            if (_books.Count == 0) return;
            var seriesBox = new TextBox { Header = "系列", Margin = new Thickness(0, 8, 0, 0) };
            var tagsBox = new TextBox { Header = "标签（逗号分隔）", Margin = new Thickness(0, 8, 0, 0) };
            var modeBox = new ComboBox { Header = "阅读方式", Margin = new Thickness(0, 8, 0, 0), ItemsSource = new List<string> { "自动", "文本", "漫画" } };
            var dirBox = new ComboBox { Header = "翻页方向", Margin = new Thickness(0, 8, 0, 0), ItemsSource = new List<string> { "跟随全局", "左开（左→右）", "右开（右→左，日漫）" } };
            var fontBox = new ComboBox { Header = "字号", Margin = new Thickness(0, 8, 0, 0), ItemsSource = new List<string> { "跟随全局", "14", "16", "18", "20", "22", "24", "26", "28", "30", "32", "34", "36", "38", "40" } };
            var textThemeBox = new ComboBox { Header = "文本主题", Margin = new Thickness(0, 8, 0, 0), ItemsSource = new List<string> { "跟随全局", "纸色", "夜间", "白", "绿" } };
            var imgThemeBox = new ComboBox { Header = "漫画底色", Margin = new Thickness(0, 8, 0, 0), ItemsSource = new List<string> { "跟随全局", "深", "黑", "纸" } };
            var panel = new StackPanel();
            ListView list = null;
            Action<Book> loadBook = b =>
            {
                seriesBox.Text = b.Series ?? ""; tagsBox.Text = b.Tags ?? "";
                modeBox.SelectedIndex = b.ModeOverride == "text" ? 1 : (b.ModeOverride == "comic" ? 2 : 0);
                dirBox.SelectedIndex = b.Direction == "ltr" ? 1 : (b.Direction == "rtl" ? 2 : 0);
                fontBox.SelectedIndex = b.FontSizeOverride > 0 ? Math.Max(1, Math.Min(14, (b.FontSizeOverride - 14) / 2 + 1)) : 0;
                textThemeBox.SelectedIndex = b.TextThemeOverride;
                imgThemeBox.SelectedIndex = b.ImgThemeOverride;
            };

            if (preselect != null)
            {
                // 单本书专属编辑：无列表，只编辑这一本
                loadBook(preselect);
                panel.Children.Add(new TextBlock { Text = preselect.Title, TextWrapping = TextWrapping.Wrap, FontWeight = Windows.UI.Text.FontWeights.SemiBold });
            }
            else
            {
                list = new ListView
                {
                    ItemsSource = _books,
                    DisplayMemberPath = "Title",
                    SelectionMode = ListViewSelectionMode.Single,
                    Height = 220
                };
                list.SelectionChanged += (s, ev) =>
                {
                    var b = list.SelectedItem as Book;
                    if (b != null) loadBook(b);
                };
                panel.Children.Add(new TextBlock { Text = "选择书籍后编辑，点保存生效\n删除请在书架长按或右键该书" });
                panel.Children.Add(list);
            }
            panel.Children.Add(seriesBox);
            panel.Children.Add(tagsBox);
            panel.Children.Add(modeBox);
            panel.Children.Add(new TextBlock { Text = "本书专属设置（跟随全局=用设置页的默认值）", Margin = new Thickness(0, 12, 0, 0), Opacity = 0.7 });
            panel.Children.Add(dirBox);
            panel.Children.Add(fontBox);
            panel.Children.Add(textThemeBox);
            panel.Children.Add(imgThemeBox);
            var dlg = new ContentDialog
            {
                Title = preselect != null ? "编辑信息" : "书库管理",
                Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
                PrimaryButtonText = "保存",
                SecondaryButtonText = "关闭"
            };
            dlg.PrimaryButtonClick += async (s, ev) =>
            {
                var b = preselect ?? (list != null ? list.SelectedItem as Book : null);
                if (b != null)
                {
                    b.Series = seriesBox.Text.Trim();
                    b.Tags = tagsBox.Text.Trim();
                    b.ModeOverride = modeBox.SelectedIndex == 1 ? "text" : (modeBox.SelectedIndex == 2 ? "comic" : null);
                    b.Direction = dirBox.SelectedIndex == 1 ? "ltr" : (dirBox.SelectedIndex == 2 ? "rtl" : null);
                    b.FontSizeOverride = fontBox.SelectedIndex > 0 ? 14 + (fontBox.SelectedIndex - 1) * 2 : 0;
                    b.TextThemeOverride = textThemeBox.SelectedIndex;
                    b.ImgThemeOverride = imgThemeBox.SelectedIndex;
                    await LibraryService.SaveAsync(_books);
                    await ReloadAsync();
                }
            };
            await dlg.ShowAsync();
        }

        private async Task BuildSettingsAsync()
        {
            try
            {
                var view = new SettingsView();
                view.ExportLog = ExportLogAsync;
                await view.OpenAsync();
                SettingsHost.Content = view.Root;
            }
            catch (Exception ex)
            {
                Services.Trace.Log("settings EXCEPTION " + ex);
                SettingsHost.Content = new TextBlock { Text = "设置页加载失败：" + ex.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16) };
            }
        }

        private async void LogButton_Click(object sender, RoutedEventArgs e)
        {
            await ExportLogAsync();
        }

        private async Task ExportLogAsync()
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker
            {
                SuggestedFileName = "阅己Reader日志_" + DateTime.Now.ToString("yyyyMMdd_HHmm")
            };
            picker.FileTypeChoices.Add("文本文件", new List<string> { ".txt" });
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            var sb = new System.Text.StringBuilder();
            var folder = Windows.Storage.ApplicationData.Current.LocalFolder;
            foreach (var name in new[] { "app.log", "crash.txt", "trace.txt" })
            {
                try
                {
                    var f = await folder.TryGetItemAsync(name) as Windows.Storage.StorageFile;
                    if (f == null) continue;
                    sb.AppendLine("===== " + name + " =====");
                    sb.AppendLine(await Windows.Storage.FileIO.ReadTextAsync(f));
                }
                catch { }
            }
            if (sb.Length == 0) sb.AppendLine("（暂无日志）");
            await Windows.Storage.FileIO.WriteTextAsync(file, sb.ToString());
            await new Windows.UI.Popups.MessageDialog("日志已导出。", "阅己 Reader").ShowAsync();
        }

        private async Task BuildStatsAsync()
        {
            var data = await Services.StatsService.LoadAsync();
            var bms = await Services.StatsService.LoadBookmarksAsync();

            var panel = new StackPanel { Margin = new Thickness(12, 8, 12, 24), MaxWidth = 680 };
            var today = DateTime.Today;
            int todaySec; data.PerDaySeconds.TryGetValue(today.ToString("yyyy-MM-dd"), out todaySec);
            int totalSec = data.PerDaySeconds.Values.Sum();
            int days = data.PerDaySeconds.Count(kv => kv.Value > 0);
            panel.Children.Add(new TextBlock
            {
                Text = "今日 " + (todaySec / 60) + " 分钟 / 目标 " + data.DailyGoalMinutes + " 分钟\n累计 " + (totalSec / 3600) + " 小时 " + ((totalSec % 3600) / 60) + " 分 · 阅读 " + days + " 天",
                TextWrapping = TextWrapping.Wrap
            });
            var goalBar = new ProgressBar
            {
                Minimum = 0,
                Maximum = Math.Max(1, data.DailyGoalMinutes),
                Value = Math.Min(todaySec / 60, data.DailyGoalMinutes),
                Height = 6,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 127, 180, 255))
            };
            panel.Children.Add(goalBar);

            var cal = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            for (int i = 0; i < 7; i++) cal.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 6; i++) cal.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string[] wd = { "一", "二", "三", "四", "五", "六", "日" };
            for (int i = 0; i < 7; i++)
            {
                var h = new TextBlock { Text = wd[i], HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Opacity = 0.6 };
                Grid.SetColumn(h, i); Grid.SetRow(h, 0); cal.Children.Add(h);
            }
            var first = new DateTime(today.Year, today.Month, 1);
            int lead = ((int)first.DayOfWeek + 6) % 7;
            int dim = DateTime.DaysInMonth(today.Year, today.Month);
            for (int d = 1; d <= dim; d++)
            {
                int idx = lead + d - 1;
                var cellDate = first.AddDays(d - 1);
                int sec; data.PerDaySeconds.TryGetValue(cellDate.ToString("yyyy-MM-dd"), out sec);
                var cell = new Border
                {
                    Height = 26,
                    Margin = new Thickness(2),
                    CornerRadius = new CornerRadius(4),
                    Background = new Windows.UI.Xaml.Media.SolidColorBrush(
                        sec > 0 ? Windows.UI.Color.FromArgb(255, 63, 140, 100) : Windows.UI.Color.FromArgb(255, 29, 29, 38)),
                    BorderBrush = new Windows.UI.Xaml.Media.SolidColorBrush(
                        cellDate == today ? Windows.UI.Color.FromArgb(255, 127, 180, 255) : Windows.UI.Color.FromArgb(255, 44, 44, 58)),
                    BorderThickness = new Thickness(cellDate == today ? 2 : 1),
                    Child = new TextBlock
                    {
                        Text = d.ToString(),
                        FontSize = 11,
                        Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(
                            sec > 0 ? Windows.UI.Colors.White : Windows.UI.Color.FromArgb(255, 138, 147, 166)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                Grid.SetColumn(cell, idx % 7); Grid.SetRow(cell, idx / 7 + 1);
                cal.Children.Add(cell);
            }
            panel.Children.Add(cal);

            panel.Children.Add(new TextBlock { Text = "每日目标（分钟）", Margin = new Thickness(0, 16, 0, 4) });
            var goalRow = new Grid();
            goalRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            goalRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var goalSlider = new Slider { Minimum = 10, Maximum = 180, StepFrequency = 5, Value = Math.Min(180, Math.Max(10, data.DailyGoalMinutes)), VerticalAlignment = VerticalAlignment.Center };
            var goalValue = new TextBlock { Text = data.DailyGoalMinutes + " 分钟", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Width = 64 };
            goalSlider.ValueChanged += async (s, ev) =>
            {
                int g = (int)ev.NewValue;
                data.DailyGoalMinutes = g;
                goalValue.Text = g + " 分钟";
                goalBar.Maximum = Math.Max(1, g);
                goalBar.Value = Math.Min(todaySec / 60, g);
                await Services.StatsService.SaveAsync();
            };
            Grid.SetColumn(goalSlider, 0); Grid.SetColumn(goalValue, 1);
            goalRow.Children.Add(goalSlider); goalRow.Children.Add(goalValue);
            panel.Children.Add(goalRow);

            panel.Children.Add(new TextBlock { Text = "书签（选中后点下方按钮跳转）", Margin = new Thickness(0, 16, 0, 4) });
            var bmList = new ListView { ItemsSource = bms, DisplayMemberPath = "DisplayLabel", Height = 160, SelectionMode = ListViewSelectionMode.Single };
            panel.Children.Add(bmList);
            var bmBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var jumpBtn = new Button { Content = "跳转", Margin = new Thickness(0, 0, 8, 0) };
            var delBtn = new Button { Content = "删除书签" };
            bmBtns.Children.Add(jumpBtn); bmBtns.Children.Add(delBtn);
            panel.Children.Add(bmBtns);

            jumpBtn.Click += async (s, ev) =>
            {
                var bm = bmList.SelectedItem as Services.Bookmark;
                if (bm == null) return;
                var book = _books.FirstOrDefault(b => b.Id == bm.BookId);
                if (book == null) return;
                book.CurrentPage = bm.Page;
                await LibraryService.SaveAsync(_books);
                OpenBook(book);
            };
            delBtn.Click += async (s, ev) =>
            {
                var bm = bmList.SelectedItem as Services.Bookmark;
                if (bm == null) return;
                bms.Remove(bm);
                await Services.StatsService.SaveBookmarksAsync(bms);
                bmList.ItemsSource = null;
                bmList.ItemsSource = bms;
            };
            StatsHost.Content = panel;
        }

        private ReaderView _reader;
        private TextReaderView _textReader;

        private async void OpenBook(Book book)
        {
            try
            {
                book.LastReadAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                await LibraryService.SaveAsync(_books);
                var host = (Grid)Content;
                string kind = book.Kind;
                if (book.ModeOverride == "text" && (kind == "comic" || kind == "comicimg")) kind = "mobi";
                else if (book.ModeOverride == "comic" && kind != "comic" && kind != "pdf") kind = "comicimg";
                if (kind == "epub" || kind == "txt" || kind == "mobi")
                {
                    _textReader = new TextReaderView();
                    _textReader.BackRequested = CloseReader;
                    Grid.SetRowSpan(_textReader.Root, 2);
                    host.Children.Add(_textReader.Root);
                    await _textReader.OpenAsync(book.Id);
                }
                else
                {
                    _reader = new ReaderView();
                    _reader.EffectiveKind = kind;
                    _reader.BackRequested = CloseReader;
                    Grid.SetRowSpan(_reader.Root, 2);
                    host.Children.Add(_reader.Root);
                    await _reader.OpenAsync(book.Id);
                }
            }
            catch (Exception ex)
            {
                Services.Trace.Log("open EXCEPTION " + ex);
                CloseReader();
            }
        }

        private async void BooksGrid_ItemClick(object sender, ItemClickEventArgs e)
        {
            var book = e.ClickedItem as Book;
            if (book == null) return;
            if (_suppressClick) { _suppressClick = false; return; }
            Services.Trace.Log("click book kind=" + book.Kind + " id=" + book.Id);
            OpenBook(book);
        }

        private bool _suppressClick;

        private void BooksGrid_Holding(object sender, Windows.UI.Xaml.Input.HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return;
            var fe = e.OriginalSource as FrameworkElement;
            var book = fe != null ? fe.DataContext as Book : null;
            if (book == null) return;
            _suppressClick = true;
            e.Handled = true;
            ShowBookMenu(book, e.GetPosition(BooksGrid));
        }

        private void BooksGrid_RightTapped(object sender, Windows.UI.Xaml.Input.RightTappedRoutedEventArgs e)
        {
            var fe = e.OriginalSource as FrameworkElement;
            var book = fe != null ? fe.DataContext as Book : null;
            if (book == null) return;
            _suppressClick = true;
            e.Handled = true;
            ShowBookMenu(book, e.GetPosition(BooksGrid));
        }

        private void ShowBookMenu(Book book, Windows.Foundation.Point pos)
        {
            var menu = new Windows.UI.Xaml.Controls.MenuFlyout();
            var open = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "打开" };
            open.Click += (s, e) => OpenBook(book);
            var edit = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "编辑信息（系列/标签/阅读方式）" };
            edit.Click += (s, e) => ShowManageDialog(book);
            var del = new Windows.UI.Xaml.Controls.MenuFlyoutItem { Text = "移出书架（不删源文件）" };
            del.Click += (s, e) => _ = ConfirmDeleteBook(book);
            menu.Items.Add(open);
            menu.Items.Add(edit);
            menu.Items.Add(new Windows.UI.Xaml.Controls.MenuFlyoutSeparator());
            menu.Items.Add(del);
            menu.ShowAt(BooksGrid, pos);
        }

        private async Task ConfirmDeleteBook(Book b)
        {
            var confirm = new Windows.UI.Popups.MessageDialog(
                "将《" + b.Title + "》移出书架？\n源文件不会被删除，可重新导入。", "删除图书");
            confirm.Commands.Add(new Windows.UI.Popups.UICommand("删除", async cmd =>
            {
                _books.Remove(b);
                await LibraryService.SaveAsync(_books);
                try
                {
                    if (!string.IsNullOrEmpty(b.Token))
                        Windows.Storage.AccessCache.StorageApplicationPermissions.FutureAccessList.Remove(b.Token);
                }
                catch { }
                try
                {
                    if (!string.IsNullOrEmpty(b.CoverPath))
                    {
                        var cf = await Windows.Storage.ApplicationData.Current.LocalFolder.TryGetItemAsync(b.CoverPath) as Windows.Storage.StorageFile;
                        if (cf != null) await cf.DeleteAsync();
                    }
                }
                catch { }
                try
                {
                    var pf = await Windows.Storage.ApplicationData.Current.LocalFolder.TryGetItemAsync("pages_" + b.Id) as Windows.Storage.StorageFolder;
                    if (pf != null) await pf.DeleteAsync();
                }
                catch { }
                _display.Remove(b);
                RebuildFilters();
                ApplyFilter();
            }));
            confirm.Commands.Add(new Windows.UI.Popups.UICommand("取消"));
            await confirm.ShowAsync();
        }

        private async void CloseReader()
        {
            var host = (Grid)Content;
            if (_reader != null)
            {
                _reader.Close();
                host.Children.Remove(_reader.Root);
                _reader = null;
            }
            if (_textReader != null)
            {
                _textReader.Close();
                host.Children.Remove(_textReader.Root);
                _textReader = null;
            }
            await ReloadAsync();
            if (_statsBuilt) await BuildStatsAsync();
        }
    }
}