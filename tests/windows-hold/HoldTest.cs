using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using System.Xml.Linq;

// Runs against the packaged EXE on its own test desktop. The form represents the app underneath.
internal sealed class HoldTest : Form, IMessageFilter
{
    const byte Ctrl = 0x11, Shift = 0x10, Alt = 0x12, X = 0x58, F8 = 0x77;
    const byte LeftKey = 0x25, RightKey = 0x27, Q = 0x51, J = 0x4A, K = 0x4B, Esc = 0x1B;
    const int WM_CLOSE = 0x10, WM_HOTKEY = 0x312, WM_KEYDOWN = 0x100, WM_MOUSEWHEEL = 0x20A;
    readonly string work = AppDomain.CurrentDomain.BaseDirectory;
    readonly string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                             "FloatLeaf", "settings.xml");
    int wheelEvents, conflicts, clicks;
    readonly int[] pressed = new int[256], released = new int[256];
    Process reader;
    IntPtr bookWindow;
    string epub;

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint x, uint y, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder text, int length);
    delegate bool EnumWindow(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindow callback, IntPtr state);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }

    protected override void WndProc(ref Message msg)
    {
        if (msg.Msg == WM_MOUSEWHEEL) wheelEvents++;
        if (msg.Msg == WM_HOTKEY) conflicts++;
        if (msg.Msg == 0x201) clicks++; // WM_LBUTTONDOWN
        base.WndProc(ref msg);
    }

    public bool PreFilterMessage(ref Message msg)
    {
        // Count keys delivered to the foreground app before WinForms handles menu/navigation keys.
        if (msg.HWnd == Handle) {
            if (msg.Msg == WM_KEYDOWN || msg.Msg == 0x104) pressed[msg.WParam.ToInt32()]++;
            if (msg.Msg == 0x101 || msg.Msg == 0x105) released[msg.WParam.ToInt32()]++;
        }
        return false;
    }

    static void Pump(int milliseconds)
    {
        var until = Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(2); } while (until.ElapsedMilliseconds < milliseconds);
    }

    void Wait(Func<bool> condition, string message)
    {
        var timer = Stopwatch.StartNew();
        while (!condition()) {
            if (reader != null && reader.HasExited) throw new Exception("Reader exited: " + reader.ExitCode);
            if (timer.ElapsedMilliseconds > 6000) throw new Exception("Timed out: " + message);
            Pump(5);
        }
    }

    static void Require(bool value, string check)
    {
        if (!value) throw new InvalidOperationException(check);
    }

    static void Key(byte vk, bool down) { keybd_event(vk, 0, down ? 0u : 2u, UIntPtr.Zero); }
    static void Tap(byte vk) { Key(vk, true); Key(vk, false); }
    static void Chord(byte modifier, byte key) { Key(modifier, true); Tap(key); Key(modifier, false); }
    static void Wheel(int delta) { mouse_event(0x800, 0, 0, delta, UIntPtr.Zero); }
    static void ClickPointer()
    {
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
    }

    void Start(bool? hold, bool paged, byte? key = null, uint modifiers = 0)
    {
        var area = Screen.PrimaryScreen.WorkingArea;
        var prefs = new XElement("reader", new XAttribute("width", 320), new XAttribute("height", 270),
            new XAttribute("left", area.Right - 350), new XAttribute("top", area.Top + 25),
            new XAttribute("pinned", false), new XAttribute("paged", paged));
        if (hold.HasValue) prefs.Add(new XAttribute("holdReading", hold.Value));
        if (key.HasValue) prefs.Add(new XAttribute("holdKey", key.Value), new XAttribute("holdModifiers", modifiers));
        prefs.Save(settings);
        reader = Process.Start(new ProcessStartInfo(Path.Combine(work, "FloatLeaf.exe"), "\"" + epub + "\"") {
            UseShellExecute = false, WorkingDirectory = work
        });
        bookWindow = IntPtr.Zero;
        Wait(delegate {
            EnumWindows(delegate(IntPtr w, IntPtr unused) {
                uint pid;
                GetWindowThreadProcessId(w, out pid);
                if (pid != reader.Id) return true;
                var caption = new StringBuilder(250);
                GetWindowText(w, caption, caption.Capacity);
                if (!caption.ToString().Contains("FloatLeaf hold fixture")) return true;
                bookWindow = w;
                return false;
            }, IntPtr.Zero);
            return bookWindow != IntPtr.Zero;
        }, "fixture book opened");
        var outside = new Point(Left + 45, Top + 100);
        Rect rect;
        GetWindowRect(bookWindow, out rect);
        Require(!Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom).Contains(outside),
            "test pointer must be outside the reader");
        Cursor.Position = outside;
        int previous = clicks;
        ClickPointer();
        Wait(() => clicks > previous && GetForegroundWindow() == Handle, "underlying form received the click and keyboard focus");
    }

    XElement ReadSettings()
    {
        using (var file = new FileStream(settings, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            return XElement.Load(file);
        }
    }
    int Chapter()
    {
        var book = ReadSettings().Elements("book").FirstOrDefault();
        return book == null ? -1 : (int)book.Attribute("chapter");
    }

    void Stop()
    {
        if (reader == null) return;
        if (!reader.HasExited) {
            if (bookWindow != IntPtr.Zero) PostMessage(bookWindow, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            if (!reader.WaitForExit(2500)) { reader.Kill(); reader.WaitForExit(); }
        }
        reader.Dispose(); reader = null;
    }

    void Run()
    {
        Start(null, false);
        Require(IsWindowVisible(bookWindow), "An old settings file must start in normal reading mode");
        int before = wheelEvents, keys = pressed[F8];
        Key(F8, true); Key(F8, false); Wheel(-120);
        Wait(() => pressed[F8] > keys && wheelEvents > before, "ordinary keys and wheel reach the underlying app");
        Stop();
        Console.WriteLine("PASS old settings and ordinary input");

        ExerciseHold(null, 0, X, Alt);  // New settings with no stored shortcut.
        ExerciseHold(F8, 6, X, X);     // Old shipped Ctrl+Shift+F8 migrates to Alt+X.
        ExerciseHold(F8, 0, F8, F8);   // A custom single key is preserved.
        ExerciseCustomPageKeys();

        Require(RegisterHotKey(Handle, 7, 0x4001, X), "could not reserve Alt+X for the conflict case");
        try {
            Start(true, true);
            Wait(() => IsWindowVisible(bookWindow), "conflicting binding leaves reader accessible");
            Key(Alt, true); Key(X, true); Key(X, false); Key(Alt, false);
            Wait(() => conflicts > 0, "the first app keeps its registered Alt+X");
            Console.WriteLine("PASS default Alt+X binding conflict");
        } finally { UnregisterHotKey(Handle, 7); Stop(); }
    }

    void ExerciseHold(byte? storedKey, uint storedModifiers, byte key, byte releaseFirst)
    {
        bool useAlt = key == X;
        Start(true, useAlt, storedKey, storedModifiers);
        Wait(() => !IsWindowVisible(bookWindow), "reader concealed on opening the book");
        Wait(() => Chapter() == 0, "initial bookmark");
        var saved = ReadSettings();
        Require((int?)saved.Attribute("holdKey") == key && (int?)saved.Attribute("holdModifiers") == (useAlt ? 1 : 0),
            "migrated or custom binding must match the saved settings");
        if (storedModifiers == 6) {
            int keys = pressed[F8];
            Key(Ctrl, true); Key(Shift, true); Key(F8, true); Key(F8, false); Key(Shift, false); Key(Ctrl, false);
            Wait(() => pressed[F8] > keys, "retired Ctrl+Shift+F8 reaches the underlying app");
        }
        if (useAlt) {
            int keys = pressed[X];
            Key(X, true); Key(X, false);
            Wait(() => pressed[X] > keys, "X alone stays with the underlying app");
            Require(!IsWindowVisible(bookWindow), "partial shortcut revealed reader");
            Key(Alt, true);
        }
        Key(key, true);
        Wait(() => IsWindowVisible(bookWindow), "fully held shortcut reveals reader");
        Require(GetForegroundWindow() == Handle, "reader stole focus");
        Rect rect;
        GetWindowRect(bookWindow, out rect);
        Point outside = Cursor.Position;
        int priorClicks = clicks;
        Cursor.Position = new Point((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2);
        ClickPointer();
        Wait(() => clicks > priorClicks, "click through the visible reader reaches the underlying window");
        Cursor.Position = outside;
        int before = wheelEvents;
        Wheel(-120);
        Wait(() => Chapter() == 1, "wheel outside window advances book");
        Wheel(120);
        Wait(() => Chapter() == 0, "upward wheel returns to the previous chapter");
        Require(wheelEvents == before, "the underlying app received a wheel event while reading");
        if (!storedKey.HasValue) {
            TurnByKey(RightKey, 1);
            TurnByKey(LeftKey, 0);
            Console.WriteLine("PASS default left/right keys page with the pointer outside the reader");
        }
        var release = Stopwatch.StartNew();
        Key(releaseFirst, false);
        Wait(() => !IsWindowVisible(bookWindow), "releasing a required key hides reader");
        Console.WriteLine("Release to hidden HWND observed in " + release.ElapsedMilliseconds + " ms.");
        if (useAlt) Key(releaseFirst == X ? Alt : X, false);
        Wheel(-120);
        Wait(() => wheelEvents > before, "wheel returned to the underlying app");
        Require(GetForegroundWindow() == Handle, "reader changed keyboard focus");
        if (releaseFirst == Alt) {
            Key(Ctrl, true); Key(0x12, true); Key(0x52, true);
            Key(0x52, false); Key(0x12, false); Key(Ctrl, false);
            Wait(() => IsWindowVisible(bookWindow) && GetForegroundWindow() == bookWindow,
                "global restore shortcut opens settings on a hidden reader");
            Key(0x1B, true); Key(0x1B, false);
            Wait(() => !IsWindowVisible(bookWindow), "closing settings rearms the reader");
        }
        Stop();
        Console.WriteLine("PASS " + (releaseFirst == Alt ? "default Alt+X, release Alt" :
            useAlt ? "migrated Ctrl+Shift+F8 to Alt+X, release X" : "custom single F8, scrolling"));
    }

    void TurnByKey(byte key, int target, byte modifier = 0)
    {
        int downs = pressed[key], ups = released[key];
        if (modifier == 0) Tap(key); else Chord(modifier, key);
        Wait(() => Chapter() == target, "page key " + key + " reached chapter " + target);
        Require(downs == pressed[key] && ups == released[key], "page key leaked to the foreground application");
    }

    AutomationElement FindControl(string id)
    {
        return AutomationElement.FromHandle(bookWindow).FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, id));
    }

    void RecordShortcut(string id, byte key, byte modifier = 0)
    {
        AutomationElement button = FindControl(id);
        Require(button != null, "recording button is missing: " + id);
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Wait(() => button.Current.HasKeyboardFocus, "recording focus for " + id);
        if (modifier == 0) Tap(key); else Chord(modifier, key);
    }

    void ExpectBinding(string prefix, int key, int modifiers)
    {
        Wait(delegate {
            XElement saved = ReadSettings();
            return (int?)saved.Attribute(prefix + "Key") == key &&
                (int?)saved.Attribute(prefix + "Modifiers") == modifiers;
        }, "saved " + prefix + " shortcut");
    }

    void ShowSettings()
    {
        Key(Ctrl, true); Key(Alt, true); Tap(0x52); Key(Alt, false); Key(Ctrl, false);
        Wait(() => IsWindowVisible(bookWindow) && GetForegroundWindow() == bookWindow &&
            FindControl("HoldKey") != null, "settings window ready");
    }

    void ExerciseCustomPageKeys()
    {
        Start(true, true);
        Wait(() => !IsWindowVisible(bookWindow) && Chapter() == 0, "reader waiting for its shortcut");
        ShowSettings();
        RecordShortcut("HoldKey", Q, Ctrl);
        ExpectBinding("hold", Q, 2);
        RecordShortcut("PreviousPageKey", K);
        ExpectBinding("previous", K, 0);
        RecordShortcut("NextPageKey", J, Shift);
        ExpectBinding("next", J, 4);
        RecordShortcut("PreviousPageKey", J, Shift);
        Wait(delegate {
            var status = FindControl("HoldStatus");
            return status != null && !String.IsNullOrWhiteSpace(status.Current.Name);
        }, "duplicate page shortcut is reported");
        ExpectBinding("previous", K, 0);
        RecordShortcut("NextPageKey", Esc);
        Require(IsWindowVisible(bookWindow), "Escape during recording must keep settings open");
        Tap(Esc);
        Wait(() => !IsWindowVisible(bookWindow), "reading rearmed after recording shortcuts");
        ClickPointer();
        Wait(() => GetForegroundWindow() == Handle, "foreground companion restored");

        Key(Ctrl, true); Key(Q, true);
        Wait(() => IsWindowVisible(bookWindow), "recorded Ctrl+Q reveals the reader");
        int partialDown = pressed[J], partialUp = released[J];
        Tap(J);
        Wait(() => pressed[J] > partialDown && released[J] > partialUp, "J without the required Shift stays with the foreground app");
        Require(Chapter() == 0, "partial page shortcut turned a page");
        Key(Shift, true);
        Pump(100);
        Require(IsWindowVisible(bookWindow), "adding the page modifier must keep the reader open");
        TurnByKey(J, 1);
        Key(Shift, false);
        int downs = pressed[K], ups = released[K];
        Key(K, true);
        Wait(() => Chapter() == 0, "recorded unmodified K turns back");
        Key(Q, false); Key(Ctrl, false);
        Wait(() => !IsWindowVisible(bookWindow), "releasing the show key hides the reader while K is still down");
        Key(K, false);
        int marker = released[F8];
        Tap(F8);
        Wait(() => released[F8] > marker, "foreground input queue processed the release");
        Require(pressed[K] == downs && released[K] == ups, "releasing K after the show key leaked a key-up");
        Tap(K);
        Wait(() => pressed[K] > downs && released[K] > ups, "normal K stroke returns to the foreground app");
        Require(pressed[K] == downs + 1 && released[K] == ups + 1, "foreground app received an unmatched key event");

        ShowSettings();
        AutomationElement toggle = FindControl("HoldReading");
        ((TogglePattern)toggle.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        Wait(() => (bool?)ReadSettings().Attribute("holdReading") == false, "switch back to ordinary reading");
        Tap(Esc);
        Wait(() => FindControl("HoldKey") == null && GetForegroundWindow() == bookWindow, "ordinary reading has focus");
        TurnByKey(J, 1, Shift);
        Tap(K);
        Wait(() => Chapter() == 0, "ordinary reader accepts custom previous shortcut");
        Chord(Ctrl, 0x46); // Find in book.
        Wait(() => FindControl("SearchQuery") != null, "search panel");
        var input = FindControl("SearchQuery");
        input.SetFocus();
        Tap(K); Chord(Shift, J);
        Wait(() => ((ValuePattern)input.GetCurrentPattern(ValuePattern.Pattern)).Current.Value == "kJ",
            "typing into search must not trigger page keys");
        Stop();
        Console.WriteLine("PASS recorded shortcuts, validation, key routing, ordinary reader and search text entry");
    }

    void WriteBook()
    {
        Directory.CreateDirectory(Path.Combine(work, "Books"));
        epub = Path.Combine(work, "Books", "hold-fixture.epub");
        using (var file = File.Create(epub))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create)) {
            Action<string, string> part = (name, xml) => {
                using (var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) w.Write(xml);
            };
            part("mimetype", "application/epub+zip");
            part("META-INF/container.xml", "<container><rootfiles><rootfile full-path='book.opf'/></rootfiles></container>");
            part("book.opf", "<package><metadata><title>FloatLeaf hold fixture</title></metadata><manifest>" +
                "<item id='a' href='a.xhtml' media-type='application/xhtml+xml'/><item id='b' href='b.xhtml' media-type='application/xhtml+xml'/>" +
                "</manifest><spine><itemref idref='a'/><itemref idref='b'/></spine></package>");
            part("a.xhtml", "<html><body><p>First passage.</p></body></html>");
            part("b.xhtml", "<html><body><p>Second passage.</p></body></html>");
        }
    }

    [STAThread] static int Main(string[] args)
    {
        if (args.Length != 1 || args[0] != "--dedicated-input-desktop") return 2;
        using (var test = new HoldTest()) {
            string profile = Path.GetDirectoryName(test.settings);
            if (Directory.Exists(profile)) { Console.Error.WriteLine("A clean test profile is required."); return 2; }
            Directory.CreateDirectory(profile);
            try {
                test.WriteBook();
                test.Text = "FloatLeaf underlying application";
                test.StartPosition = FormStartPosition.Manual;
                test.Bounds = Screen.PrimaryScreen.WorkingArea;
                test.Show();
                Application.AddMessageFilter(test);
                test.Run();
                return 0;
            } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally {
                Application.RemoveMessageFilter(test);
                Key(Q, false); Key(J, false); Key(K, false); Key(X, false); Key(Alt, false); Key(F8, false); Key(Shift, false); Key(Ctrl, false);
                test.Stop();
                File.Delete(test.settings);
                if (!Directory.EnumerateFileSystemEntries(profile).Any()) Directory.Delete(profile);
            }
        }
    }
}
