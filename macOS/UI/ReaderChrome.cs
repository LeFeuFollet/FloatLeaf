using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace FloatLeaf;

public sealed partial class ReaderWindow
{
    static readonly Dictionary<string, string> IconPaths = new() {
        ["library"] = "M3,4 L6,4 6,20 3,20 Z M9,4 L12,4 12,20 9,20 Z M14,5 L17,4 21,19 18,20 Z",
        ["open"] = "M2,18 V5 H9 L12,8 H21 V11 M2,18 L5,11 H22 L19,19 H2 Z",
        ["toc"] = "M8,5 H21 M8,12 H21 M8,19 H21 M3,5 H4 M3,12 H4 M3,19 H4",
        ["search"] = "M16,16 L22,22 M18,10 A8,8 0 1 1 2,10 A8,8 0 1 1 18,10 Z",
        ["excerpts"] = "M4,3 H20 V21 H4 Z M8,3 V21 M12,7 H17 M12,11 H17",
        ["privacy"] = "M3,3 H21 V21 H3 Z",
        ["private"] = "M3,8 V3 H8 M12,3 H16 M20,3 H21 V8 M21,12 V16 M21,20 V21 H16 M12,21 H8 M4,21 H3 V16 M3,12 V10",
        ["settings"] = "M2,7 H7 M13,7 H22 M2,17 H13 M19,17 H22 M13,7 A3,3 0 1 1 7,7 A3,3 0 1 1 13,7 Z M19,17 A3,3 0 1 1 13,17 A3,3 0 1 1 19,17 Z",
        ["pin"] = "M14,3 L21,10 18,11 15,15 16,18 13,19 9,15 3,21 8,14 5,10 6,8 9,9 13,5 Z",
        ["minimize"] = "M3,12 H21", ["close"] = "M4,4 L20,20 M20,4 L4,20",
        ["back"] = "M10,5 L3,12 10,19 M3,12 H21",
        ["grip"] = "M8,20 L20,8 M15,20 L20,15"
    };

    ShapePath ToolIcon(string name) => new() {
        Data = Geometry.Parse(IconPaths[name]), Stroke = ink, StrokeThickness = 1.6,
        StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        Stretch = Stretch.Uniform, Width = name == "grip" ? 10 : 16, Height = name == "grip" ? 10 : 16
    };

    Button Tool(string name, string label, Action action)
    {
        var b = new Button {
            Content = ToolIcon(name), Background = Brushes.Transparent, BorderThickness = new(0),
            Foreground = ink, Padding = new(6), Width = 29, Height = 29, CornerRadius = new(4),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        Avalonia.Automation.AutomationProperties.SetName(b, label);
        ToolTip.SetTip(b, label);
        b.Click += (_, _) => action();
        return b;
    }

    void BuildChrome()
    {
        header.Children.Clear(); footer.Children.Clear();
        header.Children.Add(Tool("excerpts", L("摘抄本", "Notebook"), () => RunCommand("excerpts")));
        header.Children.Add(Tool(prefs.HoverHide ? "private" : "privacy",
            prefs.HoverHide ? L("关闭移开隐藏", "Turn off auto-hide") : L("移开鼠标时隐藏", "Hide when the pointer leaves"), () => RunCommand("privacy")));
        header.Children.Add(Tool("settings", L("阅读设置", "Settings"), () => RunCommand("settings")));
        var pin = Tool("pin", prefs.Pinned ? L("取消置顶", "Unpin window") : L("始终置顶", "Always on top"), () => RunCommand("pin"));
        pin.Opacity = prefs.Pinned ? 1 : .58;
        header.Children.Add(pin);
        header.Children.Add(Tool("minimize", L("最小化", "Minimize"), () => WindowState = WindowState.Minimized));
        header.Children.Add(Tool("close", L("关闭", "Close"), Close));
        footer.Children.Add(Tool("library", L("书架", "Library"), () => RunCommand("home")));
        footer.Children.Add(Tool("open", L("打开 EPUB", "Open EPUB"), () => RunCommand("open")));
        if (book != null) {
            footer.Children.Add(Tool("toc", L("目录", "Contents"), () => RunCommand("toc")));
            footer.Children.Add(Tool("search", L("搜索", "Search"), () => RunCommand("search")));
        }
        if (returnPosition.HasValue) footer.Children.Add(Tool("back", L("返回原段", "Return to reading position"), () => RunCommand("back")));
        SetMenus();
    }

    void SetMenus()
    {
        NativeMenuItem Item(string label, string command, Key key, KeyModifiers modifiers = KeyModifiers.Meta)
        {
            var item = new NativeMenuItem(label) { Gesture = new KeyGesture(key, modifiers) };
            item.Click += (_, _) => RunCommand(command);
            return item;
        }
        var files = new NativeMenu();
        files.Add(Item(L("打开 EPUB…", "Open EPUB…"), "open", Key.O));
        files.Add(Item(L("书架", "Library"), "home", Key.Home));
        var reading = new NativeMenu();
        reading.Add(Item(L("目录", "Contents"), "toc", Key.D));
        reading.Add(Item(L("书内搜索", "Find in book"), "search", Key.F));
        reading.Add(Item(L("返回原段", "Return to reading position"), "back", Key.Left, KeyModifiers.Alt));
        reading.Add(Item(L("摘抄本", "Notebook"), "excerpts", Key.B));
        reading.Add(Item(L("阅读设置…", "Reading settings…"), "settings", Key.OemComma));
        var dock = new NativeMenu();
        if (prefs.Shortcuts.Enabled) {
            NativeMenuItem ExitItem()
            {
                var item = new NativeMenuItem(L("退出按住阅读", "Exit hold-to-read"));
                item.Click += (_, _) => ExitHoldReading();
                return item;
            }
            reading.Add(ExitItem());
            dock.Add(ExitItem());
        }
        NativeDock.SetMenu(Application.Current!, dock);
        var reset = new NativeMenuItem(L("恢复默认透明度", "Restore default opacity"));
        reset.Click += (_, _) => {
            prefs.Page = prefs.Page with { TextOpacity = .8, PaperOpacity = .18 };
            ApplyStyle();
            PreferencesChanged();
            if (view == "settings") ShowSettings();
            Reveal();
        };
        reading.Add(reset);
        reading.Add(Item(L("切换置顶", "Toggle always on top"), "pin", Key.T));
        var menu = new NativeMenu();
        menu.Add(new NativeMenuItem(L("文件", "File")) { Menu = files });
        menu.Add(new NativeMenuItem(L("阅读", "Reading")) { Menu = reading });
        NativeMenu.SetMenu(this, menu);
    }

    void ApplyStyle()
    {
        PageStyle style = prefs.Page;
        Library.English = style.English;
        ink.Color = Color.Parse(style.Ink);
        var background = Color.Parse(style.Paper);
        paper.Color = Color.FromArgb((byte)Math.Round(255 * style.PaperOpacity), background.R, background.G, background.B);
        edge.Color = Color.FromArgb((byte)Math.Round(26 * style.TextOpacity), ink.Color.R, ink.Color.G, ink.Color.B);
        header.Opacity = footer.Opacity = 1;
        location.Foreground = ink;
        panel.Opacity = style.TextOpacity;
        reader.Apply(style);
    }
}
