using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace FloatLeaf;

public sealed partial class ReaderWindow
{
    CancellationTokenSource? searchRequest;
    static readonly string[] ChineseFonts = ["Noto Serif SC", "Noto Sans SC", "LXGW WenKai GB Lite", "Zhuque Fangsong (technical preview)", "Songti SC", "PingFang SC"];
    static readonly string[] EnglishFonts = ["Source Serif 4", "Crimson Pro", "Inter", "Fira Mono", "Georgia", "Helvetica Neue"];

    TextBlock Label(string text, double size = 13, bool strong = false) => new() {
        Text = text, FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap,
        FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal
    };
    Button Row(string text, Action? action, bool compact = false)
    {
        var b = new Button {
            Content = Label(text), HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent,
            Foreground = ink, BorderBrush = edge, BorderThickness = new(0, 0, 0, 1), Padding = new(3, 7)
        };
        if (action != null) b.Click += (_, _) => action();
        return b;
    }

    (StackPanel Fixed, StackPanel Rows) OpenPanel(string name, string title)
    {
        CancelSearch();
        ResetShortcutRecorder();
        DisarmHoldReading();
        Conceal(false);
        view = name;
        reader.IsVisible = false;
        panel.IsVisible = true;
        var layout = new Grid {
            RowDefinitions = new("Auto,Auto,*"), Margin = new(14, 0, 14, 0)
        };
        var top = new DockPanel { Margin = new(0, 1, 0, 6) };
        if (book != null || name != "library") {
            var done = Tool("close", L("收起", "Dismiss"), Read);
            DockPanel.SetDock(done, Dock.Right);
            top.Children.Add(done);
        }
        var heading = Label(title, 19, true);
        heading.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(heading);
        var fixedArea = new StackPanel { Spacing = 4 };
        var rows = new StackPanel { Spacing = 2 };
        var scroll = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(fixedArea, 1);
        Grid.SetRow(scroll, 2);
        layout.Children.Add(top); layout.Children.Add(fixedArea); layout.Children.Add(scroll);
        panel.Content = layout;
        UpdateLocation();
        return (fixedArea, rows);
    }

    void ShowLibrary()
    {
        var (actions, rows) = OpenPanel("library", L("书架", "Library"));
        actions.Children.Add(Row(L("打开 EPUB…", "Open EPUB…"), () => _ = PickBook(), true));
        if (library.Books.Count == 0) rows.Children.Add(Label(L("将一本 EPUB 拖到这里。", "Drop an EPUB here.")));
        foreach (var item in library.Books)
            rows.Children.Add(Row(item.Title, () => _ = LoadBook(item)));
    }

    void ShowContents()
    {
        if (book == null) return;
        var (_, rows) = OpenPanel("toc", L("目录", "Contents"));
        for (int i = 0; i < book.Chapters.Count; i++) {
            int index = i;
            rows.Children.Add(Row((i == position.Chapter ? "•  " : "") + book.Chapters[i].Title,
                () => Navigate(new(index, 0, 0))));
        }
    }

    void ShowExcerpts(string? bookId)
    {
        var (actions, rows) = OpenPanel("excerpts", L("摘抄本", "Notebook"));
        var groups = library.Excerpts.GroupBy(x => x.BookId).ToList();
        var selected = groups.FirstOrDefault(g => g.Key == bookId);
        if (selected == null) {
            if (groups.Count == 0)
                rows.Children.Add(Label(L("选中正文，松开鼠标后点「摘抄」。", "Select a passage, then choose Save excerpt.")));
            foreach (var group in groups) {
                var owner = library.Books.FirstOrDefault(b => b.Id == group.Key);
                if (owner != null) rows.Children.Add(Row($"{owner.Title}  ·  {group.Count()}", () => ShowExcerpts(owner.Id)));
            }
            return;
        }
        var item = library.Books.First(b => b.Id == selected.Key);
        actions.Children.Add(Row(L("‹  书目", "‹  All books"), () => ShowExcerpts(null), true));
        rows.Children.Add(Label(item.Title, 15, true));
        foreach (var excerpt in selected) {
            rows.Children.Add(Row(excerpt.ChapterTitle + "\n" + excerpt.Text, () => {
                if (entry?.Id != item.Id || book == null) { _ = LoadBook(item, excerpt: excerpt); return; }
                if (library.Locate(book, excerpt) is { } found) Navigate(found, excerpt.Text);
                else Notify(L("找不到这条摘抄的原文", "Passage could not be located"));
            }));
        }
    }

    void CancelSearch()
    {
        searchRequest?.Cancel();
        searchRequest = null;
    }

    void ShowSearch()
    {
        if (book == null) return;
        var (controls, rows) = OpenPanel("search", L("书内搜索", "Search in book"));
        var origin = returnPosition ?? position;
        var search = new BookSearch(book, origin);
        bool later = false;
        int preview = -1;
        var results = new List<BookHit>();
        var input = new TextBox {
            Watermark = L("搜索词", "Search text"), Background = Brushes.Transparent, Foreground = ink,
            BorderBrush = edge, BorderThickness = new(1), Padding = new(7, 4), FontSize = 14
        };
        controls.Children.Add(input);
        var directions = Horizontal();
        var earlier = Row(L("向前搜索", "Search earlier"), null, true);
        var laterButton = Row(L("向后搜索", "Search later"), null, true);
        laterButton.Margin = new(12, 0);
        directions.Children.Add(earlier); directions.Children.Add(laterButton);
        controls.Children.Add(directions);
        var status = Label("", 12);
        controls.Children.Add(status);
        earlier.Click += (_, _) => Direction(false);
        laterButton.Click += (_, _) => Direction(true);
        Direction(false);
        input.TextChanged += (_, _) => _ = Refresh();
        Dispatcher.UIThread.Post(() => input.Focus());

        void Direction(bool next)
        {
            later = next;
            earlier.Opacity = next ? .58 : 1;
            laterButton.Opacity = next ? 1 : .58;
            _ = Refresh();
        }
        async Task Refresh(bool append = false)
        {
            CancelSearch();
            string query = input.Text?.Trim() ?? "";
            if (!append) { rows.Children.Clear(); results.Clear(); preview = -1; }
            if (query.Length == 0) { status.Text = L("输入要查找的文字", "Enter text to search for"); return; }
            using var request = new CancellationTokenSource();
            searchRequest = request;
            var after = results.LastOrDefault();
            bool isLater = later;
            status.Text = L("正在搜索…", "Searching…");
            try {
                if (!append) await Task.Delay(160, request.Token);
                var found = await Task.Run(() => search.Find(query, isLater, after, 41, request.Token), request.Token);
                request.Token.ThrowIfCancellationRequested();
                int added = Math.Min(found.Count, 40);
                results.AddRange(found.Take(added));
                bool more = found.Count > added;
                status.Text = results.Count == 0 ? L("未找到匹配", "No matches") :
                    L($"匹配 {results.Count}{(more ? "+" : "")} 处", $"{results.Count}{(more ? "+" : "")} matches");
                Draw(more);
            } catch (OperationCanceledException) when (request.IsCancellationRequested) {
            } finally { if (ReferenceEquals(request, searchRequest)) searchRequest = null; }
        }
        string Describe(int i) => later && i == preview
            ? search.Describe(results[i], true, true) + "\n" + L("再点一次跳转到原文", "Click again to go to the passage")
            : later && !prefs.ShowFuture ? L($"后文结果 {i + 1}  ·  点击预览", $"Later match {i + 1}  ·  Click to preview")
            : search.Describe(results[i], later);
        void Draw(bool more)
        {
            rows.Children.Clear();
            for (int i = 0; i < results.Count; i++) {
                int index = i;
                rows.Children.Add(Row(Describe(i), () => {
                    if (later && preview != index) {
                        int previous = preview;
                        preview = index;
                        if (previous >= 0) Paint(previous);
                        Paint(index);
                        return;
                    }
                    var hit = results[index];
                    var p = hit.Position;
                    string match = book!.Chapters[p.Chapter].Paragraphs[p.Paragraph].Substring(p.Offset, hit.Length);
                    returnPosition = origin;
                    Navigate(p, match);
                }));
            }
            if (more) rows.Children.Add(Row(L("更多结果", "More results"), () => _ = Refresh(true)));
        }
        void Paint(int i) => ((TextBlock)((Button)rows.Children[i]).Content!).Text = Describe(i);
    }

    void ShowSettings()
    {
        var (_, rows) = OpenPanel("settings", L("阅读设置", "Reading settings"));
        Range(L("背景不透明度", "Background opacity"), 0, 100, prefs.Page.PaperOpacity * 100,
            x => Update(prefs.Page with { PaperOpacity = x / 100 }), "%");
        Range(L("文字不透明度", "Text opacity"), 0, 100, prefs.Page.TextOpacity * 100,
            x => Update(prefs.Page with { TextOpacity = x / 100 }), "%");
        Range(L("字号", "Font size"), 8, 72, prefs.Page.FontSize, x => Update(prefs.Page with { FontSize = x }), "");
        Option(L("阅读方式", "Reading mode"), prefs.Page.Paged ? L("左右翻页", "Pages") : L("上下滚动", "Scroll"),
            () => Update(prefs.Page with { Paged = !prefs.Page.Paged }));
        Option(L("默认显示后文", "Show later excerpts"), OnOff(prefs.ShowFuture), () => { prefs.ShowFuture = !prefs.ShowFuture; PreferencesChanged(); });
        AddHoldSettings(rows);
        FontChoice(true); FontChoice(false);
        ColorChoice(true); ColorChoice(false);
        Option(L("界面语言", "Language"), L("中文", "English"), () => {
            Update(prefs.Page with { English = !prefs.Page.English });
            BuildChrome();
        });

        string OnOff(bool enabled) => enabled ? L("开", "On") : L("关", "Off");
        void Update(PageStyle updated)
        {
            prefs.Page = updated;
            ApplyStyle();
            PreferencesChanged();
        }
        void Range(string title, double min, double max, double initial, Action<double> change, string suffix)
        {
            var caption = Label(title + "   " + Math.Round(initial) + suffix);
            caption.Margin = new(0, 6, 0, 0);
            rows.Children.Add(caption);
            var slider = new Slider { Minimum = min, Maximum = max, Value = initial, TickFrequency = 1, IsSnapToTickEnabled = true };
            Avalonia.Automation.AutomationProperties.SetName(slider, title);
            slider.PropertyChanged += (_, e) => {
                if (e.Property == RangeBase.ValueProperty) {
                    double value = Math.Round(slider.Value);
                    caption.Text = title + "   " + value + suffix;
                    change(value);
                }
            };
            rows.Children.Add(slider);
        }
        void Option(string title, string value, Action change)
        {
            rows.Children.Add(Row(title + "   ·   " + value, () => { change(); ShowSettings(); }));
        }
        void FontChoice(bool chinese)
        {
            var list = new StackPanel { Margin = new(12, 0, 0, 0), IsVisible = false };
            string family = chinese ? prefs.Page.ChineseFont : prefs.Page.EnglishFont;
            var imported = UserFonts.List().ToList();
            string display = imported.FirstOrDefault(f => f.Family == family)?.Label ?? family;
            rows.Children.Add(Row((chinese ? L("中文字体", "Chinese font") : L("英文字体", "Latin font")) + "   ·   " + display, () => list.IsVisible = !list.IsVisible));
            rows.Children.Add(list);
            void SelectFont(string font) {
                Update(chinese ? prefs.Page with { ChineseFont = font } : prefs.Page with { EnglishFont = font });
                ShowSettings();
            }
            foreach (var font in chinese ? ChineseFonts : EnglishFonts)
                list.Children.Add(Row(font, () => SelectFont(font)));
            foreach (var font in imported)
                list.Children.Add(Row(font.Label, () => SelectFont(font.Family)));
            list.Children.Add(Row(L("导入字体…", "Import font…"), async () => {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                    Title = L("导入字体", "Import font"),
                    FileTypeFilter = [new("Fonts") {
                        Patterns = ["*.ttf", "*.otf", "*.ttc"],
                        AppleUniformTypeIdentifiers = ["public.truetype-font", "public.opentype-font", "public.truetype-collection-font"]
                    }]
                });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not string path) return;
                try { SelectFont(UserFonts.Import(path).Family); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) {
                    Notify(ex.Message);
                }
            }));
        }
        void ColorChoice(bool background)
        {
            var box = Horizontal();
            var label = Label(background ? L("背景色", "Paper color") : L("文字色", "Text color"));
            label.Width = 94;
            var field = new TextBox {
                Text = background ? prefs.Page.Paper : prefs.Page.Ink, Width = 94, Padding = new(6, 2),
                Background = Brushes.Transparent, Foreground = ink, BorderBrush = edge
            };
            void Change() {
                var value = field.Text?.Trim();
                if (value == null || !Color.TryParse(value, out var color)) { Notify(L("请输入十六进制颜色，如 #202421", "Enter a hex color such as #202421")); return; }
                string hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                Update(background ? prefs.Page with { Paper = hex } : prefs.Page with { Ink = hex });
                field.Text = hex;
            }
            field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Change(); e.Handled = true; } };
            box.Spacing = 6;
            box.Children.Add(label); box.Children.Add(field); box.Children.Add(Row(L("应用", "Apply"), Change, true));
            rows.Children.Add(box);
        }
    }
}
