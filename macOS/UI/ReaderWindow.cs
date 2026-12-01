using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace FloatLeaf;

public sealed partial class ReaderWindow : Window
{
    readonly Library library = new();
    readonly WindowPreferences prefs = WindowPreferences.Load();
    readonly ReaderPage reader = new();
    readonly Grid body = new();
    readonly Border frame = new() { CornerRadius = new(9), BorderThickness = new(1), ClipToBounds = true };
    readonly StackPanel header = Horizontal(), footer = Horizontal();
    readonly TextBlock location = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ContentControl panel = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly SolidColorBrush ink = new(), paper = new(), edge = new();
    readonly DispatcherTimer hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly SemaphoreSlim openGate = new(1);
    LibraryBook? entry;
    EpubBook? book;
    BookPosition position;
    BookPosition? returnPosition;
    int pageNumber = 1, pageCount = 1, openVersion;
    bool dialogOpen, concealed, readingDirty, prefsDirty, closed, initialized;
    DateTime revealUntil;
    string view = "library", notice = "";
    nint nativeWindow;

    [DllImport("FloatLeafReader")] static extern int fl_pointer_in_window(nint handle);
    [DllImport("FloatLeafReader")] static extern int fl_mouse_button_down();
    [DllImport("FloatLeafReader")] static extern void fl_conceal_window(nint handle, int concealed);

    public ReaderWindow()
    {
        holdEvent = OnHoldEvent;
        Title = "浮页 · FloatLeaf";
        MinWidth = 322;
        MinHeight = 270;
        Width = Math.Max(MinWidth, prefs.Width);
        Height = Math.Max(MinHeight, prefs.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Foreground = ink;
        Topmost = prefs.Pinned;
        FontSize = 13;

        var layout = new Grid { RowDefinitions = new("35,*,34") };
        var titlebar = new DockPanel { Background = Brushes.Transparent, Margin = new(9, 0, 5, 0) };
        DockPanel.SetDock(header, Dock.Right);
        titlebar.Children.Add(header);
        var drag = new Border { Background = Brushes.Transparent };
        drag.PointerPressed += (_, e) => { if (e.GetCurrentPoint(drag).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        titlebar.Children.Add(drag);
        layout.Children.Add(titlebar);

        body.Children.Add(reader);
        body.Children.Add(panel);
        Grid.SetRow(body, 1);
        layout.Children.Add(body);

        var bottom = new DockPanel { Margin = new(7, 0, 5, 0) };
        DockPanel.SetDock(footer, Dock.Left);
        bottom.Children.Add(footer);
        var grip = new Border { Child = ToolIcon("grip"), Width = 15, Height = 17, Cursor = new Cursor(StandardCursorType.BottomRightCorner), VerticalAlignment = VerticalAlignment.Bottom };
        grip.PointerPressed += (_, e) => { if (e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.SouthEast, e); };
        DockPanel.SetDock(grip, Dock.Right);
        bottom.Children.Add(grip);
        location.HorizontalAlignment = HorizontalAlignment.Right;
        location.Margin = new(4, 0);
        bottom.Children.Add(location);
        Grid.SetRow(bottom, 2);
        layout.Children.Add(bottom);

        frame.Background = paper;
        frame.BorderBrush = edge;
        frame.Child = layout;
        Content = frame;
        reader.PositionChanged += (paragraph, offset, page, count) => {
            if (book == null) return;
            position = new(position.Chapter, paragraph, offset);
            (pageNumber, pageCount) = (page, count);
            readingDirty = true;
            QueueSave();
            UpdateLocation();
        };
        reader.Boundary += direction => {
            if (book == null) return;
            int next = position.Chapter + direction;
            if (next >= 0 && next < book.Chapters.Count) Navigate(new(next, 0, 0), atEnd: direction < 0);
        };
        reader.Excerpt += (paragraph, offset, text) => {
            if (entry == null) return;
            try {
                library.AddExcerpt(entry, new(position.Chapter, paragraph, offset), text);
                Notify(L("已摘抄", "Excerpt saved"));
            } catch (IOException ex) { Notify(ex.Message); }
        };
        reader.BookDropped += OpenBook;
        reader.Shortcut += RunCommand;

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => {
            e.DragEffects = DroppedBook(e) == null ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) => {
            if (DroppedBook(e) is string path) OpenBook(path);
            e.Handled = true;
        });
        KeyDown += (_, e) => {
            if (e.Key == Key.Escape && view != "read" && book != null) { Read(); e.Handled = true; }
            else HandleReaderPageKey(e);
        };
        KeyUp += (_, e) => pressedPageKeys.Remove(e.PhysicalKey);
        Deactivated += (_, _) => pressedPageKeys.Clear();
        Opened += (_, _) => {
            nativeWindow = TryGetPlatformHandle()?.Handle ?? 0;
            if (prefs.Left is int x && prefs.Top is int y &&
                Screens.All.Any(s => s.WorkingArea.Contains(new PixelPoint(x + 40, y + 14))))
                Position = new(x, y);
            initialized = true;
            GrantHoverGrace();
            hoverTimer.Start();
            var last = library.Books.FirstOrDefault(item => item.Id == library.LastBookId);
            if (openVersion == 0 && last != null) _ = LoadBook(last);
        };
        PositionChanged += (_, _) => MarkGeometry();
        SizeChanged += (_, _) => MarkGeometry();
        Closed += (_, _) => {
            closed = true;
            ResetShortcutRecorder();
            DisarmHoldReading();
            CancelSearch();
            hoverTimer.Stop();
            saveTimer.Stop();
            noticeTimer.Stop();
            Save();
        };
        hoverTimer.Tick += (_, _) => {
            if (holdArmed) {
                titlebar.Opacity = bottom.Opacity = 0;
                titlebar.IsHitTestVisible = bottom.IsHitTestVisible = false;
                return;
            }
            if (nativeWindow == 0 || !IsVisible || WindowState == WindowState.Minimized) return;
            bool inside = fl_pointer_in_window(nativeWindow) != 0;
            bool away = !inside && view == "read" && !dialogOpen && DateTime.UtcNow >= revealUntil;
            if (away && fl_mouse_button_down() != 0 && !concealed) return;
            Conceal(away && prefs.HoverHide);
            var chrome = away && prefs.Page.PaperOpacity < .48 ? 0 : prefs.Page.TextOpacity;
            titlebar.Opacity = bottom.Opacity = chrome;
            titlebar.IsHitTestVisible = bottom.IsHitTestVisible = chrome > 0;
        };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Save(); };
        noticeTimer.Tick += (_, _) => { noticeTimer.Stop(); notice = ""; UpdateLocation(); };
        BuildChrome();
        ApplyStyle();
        ShowLibrary();
    }

    string L(string zh, string en) => prefs.Page.English ? en : zh;
    static StackPanel Horizontal() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    static string? DroppedBook(DragEventArgs e) => e.DataTransfer.TryGetFiles()?.Select(i => i.TryGetLocalPath())
        .FirstOrDefault(path => path?.EndsWith(".epub", StringComparison.OrdinalIgnoreCase) == true);

    void MarkGeometry()
    {
        if (!initialized || WindowState != WindowState.Normal) return;
        prefs.Left = Position.X; prefs.Top = Position.Y;
        prefs.Width = Bounds.Width; prefs.Height = Bounds.Height;
        PreferencesChanged();
    }

    void PreferencesChanged() { prefsDirty = true; QueueSave(); }
    void QueueSave() { saveTimer.Stop(); saveTimer.Start(); }
    void Save()
    {
        try {
            if (readingDirty && entry != null) { library.SavePosition(position, entry.Id); readingDirty = false; }
            if (prefsDirty) { prefs.Save(); prefsDirty = false; }
        } catch (IOException ex) { if (!closed) Notify(ex.Message); }
    }

    void Conceal(bool hide)
    {
        if (concealed == hide || nativeWindow == 0) return;
        fl_conceal_window(nativeWindow, hide ? 1 : 0);
        concealed = hide;
    }

    void GrantHoverGrace() { revealUntil = DateTime.UtcNow.AddSeconds(2); if (!holdArmed) Conceal(false); }

    public void Reveal()
    {
        if (holdArmed) ShowSettings();
        GrantHoverGrace();
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void ToggleVisibility()
    {
        if (holdArmed) Reveal();
        else if (IsVisible && !concealed && WindowState != WindowState.Minimized) WindowState = WindowState.Minimized;
        else Reveal();
    }

    void Notify(string message)
    {
        notice = message;
        UpdateLocation();
        noticeTimer.Stop();
        noticeTimer.Start();
    }

    void UpdateLocation()
    {
        location.Text = notice.Length > 0 ? notice : book == null || view != "read" ? "" :
            $"{position.Chapter + 1}/{book.Chapters.Count}  ·  {pageNumber}/{pageCount}";
        ToolTip.SetTip(location, location.Text);
    }

    async Task PickBook()
    {
        DisarmHoldReading();
        dialogOpen = true;
        try {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = L("打开 EPUB", "Open EPUB"),
                FileTypeFilter = [new("EPUB") { Patterns = ["*.epub"], AppleUniformTypeIdentifiers = ["org.idpf.epub-container"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is string path) OpenBook(path);
        } finally { dialogOpen = false; GrantHoverGrace(); ArmHoldReading(); }
    }

    public void OpenBook(string path)
    {
        DisarmHoldReading();
        Reveal();
        _ = LoadBook(null, path);
    }

    async Task LoadBook(LibraryBook? requested, string? importPath = null, BookExcerpt? excerpt = null)
    {
        int version = ++openVersion;
        Save();
        await openGate.WaitAsync();
        try {
            if (version != openVersion || closed) return;
            var loaded = await Task.Run(() => {
                var item = requested ?? library.Import(importPath!);
                return (Item: item, Book: library.Open(item));
            });
            if (version != openVersion || closed) return;
            Save();
            entry = loaded.Item;
            book = loaded.Book;
            Title = book.Title + " · FloatLeaf";
            returnPosition = null;
            var saved = library.PositionFor(entry.Id);
            var target = excerpt == null ? saved : library.Locate(book, excerpt);
            Navigate(target ?? saved, target.HasValue ? excerpt?.Text : null);
            if (!target.HasValue) Notify(L("找不到这条摘抄的原文", "Passage could not be located"));
        } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or NotSupportedException or FormatException) {
            if (version == openVersion && !closed) Notify(ex.Message);
        } finally { openGate.Release(); }
    }

    void Navigate(BookPosition target, string? highlight = null, bool atEnd = false)
    {
        if (book == null) return;
        var chapter = Math.Clamp(target.Chapter, 0, book.Chapters.Count - 1);
        position = target with { Chapter = chapter };
        Read();
        reader.Show(book.Title, book.Chapters[chapter], position.Paragraph, position.Offset, atEnd, highlight);
        pageNumber = pageCount = 1;
        readingDirty = true;
        QueueSave();
        UpdateLocation();
    }

    void Read()
    {
        if (book == null) { ShowLibrary(); return; }
        ResetShortcutRecorder();
        CancelSearch();
        view = "read";
        panel.IsVisible = false;
        panel.Content = null;
        reader.IsVisible = true;
        reader.SetPageKeys(prefs.Shortcuts.Previous, prefs.Shortcuts.Next);
        GrantHoverGrace();
        BuildChrome();
        UpdateLocation();
        ArmHoldReading();
    }

    void RunCommand(string command)
    {
        switch (command) {
            case "open": _ = PickBook(); break;
            case "home": if (view == "library" && book != null) Read(); else ShowLibrary(); break;
            case "toc": if (book != null) { if (view == "toc") Read(); else ShowContents(); } break;
            case "search": if (book != null) { if (view == "search") Read(); else ShowSearch(); } break;
            case "excerpts": if (view == "excerpts") Read(); else ShowExcerpts(view == "library" ? null : entry?.Id); break;
            case "settings": if (view == "settings") Read(); else ShowSettings(); break;
            case "back": if (returnPosition is { } origin) { returnPosition = null; Navigate(origin); } break;
            case "pin": prefs.Pinned = Topmost = !Topmost; BuildChrome(); PreferencesChanged(); break;
            case "privacy": prefs.HoverHide = !prefs.HoverHide; GrantHoverGrace(); BuildChrome(); PreferencesChanged(); break;
            case "previous": if (view == "read") reader.Turn(-1); break;
            case "next": if (view == "read") reader.Turn(1); break;
            case "escape": if (view != "read") Read(); break;
        }
    }
}
