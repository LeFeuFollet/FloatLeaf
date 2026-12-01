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
    const byte LeftKey = 0x25, RightKey = 0x27, C = 0x43, Q = 0x51, J = 0x4A, K = 0x4B, L = 0x4C, Esc = 0x1B;
    const int WM_CLOSE = 0x10, WM_HOTKEY = 0x312, WM_KEYDOWN = 0x100, WM_MOUSEWHEEL = 0x20A;
    readonly string work = AppDomain.CurrentDomain.BaseDirectory;
    string settings { get { return Path.Combine(work, "profile", "settings.xml"); } }
    int wheelEvents, conflicts, clicks;
    byte restoreModifier, restoreKey;
    readonly int[] pressed = new int[256], released = new int[256];
    Process reader;
    IntPtr bookWindow;
    string epub;

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint x, uint y, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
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
        while (true) {
            try {
                if (condition()) return;
            } catch (IOException error) {
                // A concurrent settings write may hold the file for a single poll.
                if (error.HResult != unchecked((int)0x80070020)) throw;
            }
            if (reader != null && reader.HasExited) throw new Exception("Reader exited: " + reader.ExitCode);
            if (timer.ElapsedMilliseconds > 6000) throw new TimeoutException("Timed out: " + message);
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

    void Start(bool? hold, bool paged, byte? key = null, uint modifiers = 0, Action<XElement> configure = null)
    {
        // Let WPF place the reader in its normal primary-screen work area, in DIPs.
        var prefs = new XElement("reader", new XAttribute("width", 320), new XAttribute("height", 270),
            new XAttribute("pinned", false), new XAttribute("paged", paged));
        if (hold.HasValue) prefs.Add(new XAttribute("holdReading", hold.Value));
        if (key.HasValue) prefs.Add(new XAttribute("holdKey", key.Value), new XAttribute("holdModifiers", modifiers));
        if (configure != null) configure(prefs);
        prefs.Save(settings);
        OpenReader();
    }

    void OpenReader()
    {
        // The reader chooses the first available global restore shortcut at startup.
        restoreModifier = Alt; restoreKey = 0x52;
        if (!ShortcutAvailable(3, restoreKey)) {
            restoreKey = 0x78; // F9
            if (!ShortcutAvailable(3, restoreKey)) {
                restoreModifier = Shift;
                Require(ShortcutAvailable(6, restoreKey), "all three reader restore shortcuts are in use");
            }
        }
        reader = LocalDesktop.StartReader(Path.Combine(work, "FloatLeaf.exe"), epub, Path.GetDirectoryName(settings));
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

    bool ShortcutAvailable(uint modifiers, byte key)
    {
        if (!RegisterHotKey(Handle, 8, 0x4000 | modifiers, key)) return false;
        UnregisterHotKey(Handle, 8);
        return true;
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

    void Run(bool holdOnly)
    {
        Start(null, false);
        Require(IsWindowVisible(bookWindow), "An old settings file must start in normal reading mode");
        int before = wheelEvents, keys = pressed[F8];
        Key(F8, true); Key(F8, false); Wheel(-120);
        Wait(() => pressed[F8] > keys && wheelEvents > before, "ordinary keys and wheel reach the underlying app");
        Stop();
        Console.WriteLine("PASS old settings and ordinary input");

        ExerciseEscapeExit();
        ExerciseHold(null, 0, Q, Alt); // New settings with no stored shortcut.
        ExerciseHold(F8, 6, Q, Q);     // Original Ctrl+Shift+F8 default.
        ExerciseHold(X, 1, Q, Q);      // Previous release's Alt+X and arrow defaults.
        ExerciseHold(F8, 0, F8, F8);   // A custom single key is preserved.
        ExerciseLegacyPageKeys();
        ExerciseCustomPageKeys();
        if (!holdOnly) ExerciseOrdinaryReading();
        Stop();

        Require(RegisterHotKey(Handle, 7, 0x4001, Q), "could not reserve Alt+Q for the conflict case");
        try {
            Start(true, true);
            Wait(() => IsWindowVisible(bookWindow), "conflicting binding leaves reader accessible");
            Chord(Alt, Q);
            Wait(() => conflicts > 0, "the first app keeps its registered Alt+Q");
            Console.WriteLine("PASS default Alt+Q binding conflict");
        } finally { UnregisterHotKey(Handle, 7); Stop(); }
    }

    void ExerciseEscapeExit()
    {
        Require(ShortcutAvailable(1, Q), "Alt+Q is already in use before starting the hold-to-read fixture");
        Start(true, true);
        Wait(() => !IsWindowVisible(bookWindow), "reader concealed while waiting for Alt+Q");
        Wait(() => Chapter() == 0, "initial bookmark before exiting hold-to-read");
        int escDowns = pressed[Esc], escUps = released[Esc];
        Tap(Esc);
        Wait(() => pressed[Esc] > escDowns && released[Esc] > escUps, "idle Escape belongs to the foreground app");
        Require(!IsWindowVisible(bookWindow), "idle Escape changed hold mode");

        Key(Alt, true); Key(Q, true);
        Wait(() => IsWindowVisible(bookWindow), "Alt+Q shows the reader before exiting");
        escDowns = pressed[Esc]; escUps = released[Esc];
        Key(L, true); Key(Esc, true);
        Wait(() => (bool?)ReadSettings().Attribute("holdReading") == false && Chapter() == 1 && IsWindowVisible(bookWindow),
            "Escape exits to ordinary reading and saves the page reached just before it");
        Require(FindControl("HoldKey") == null, "Escape opened the settings panel instead of the book");
        Key(Alt, false);
        ClickPointer();
        Wait(() => GetForegroundWindow() == Handle, "foreground companion ready for key releases");
        int qDowns = pressed[Q], qUps = released[Q], lDowns = pressed[L], lUps = released[L];
        Key(Q, true); Key(L, true); Key(Esc, true); // Repeats while the original keys are still held.
        Key(Q, false); Key(L, false); Key(Esc, false);
        int marker = released[F8];
        Tap(F8);
        Wait(() => released[F8] > marker, "foreground app processed the final key releases");
        Require(pressed[Q] == qDowns && released[Q] == qUps && pressed[L] == lDowns && released[L] == lUps &&
            pressed[Esc] == escDowns && released[Esc] == escUps,
            "a consumed key leaked a repeat or release after exiting");

        Chord(Alt, Q);
        Wait(() => pressed[Q] > qDowns && released[Q] > qUps, "Alt+Q returns to the foreground app");
        Require(IsWindowVisible(bookWindow) && Chapter() == 1, "releasing Alt+Q hid the reader or changed its page");
        Stop();
        OpenReader();
        Wait(() => IsWindowVisible(bookWindow) && Chapter() == 1 && (bool?)ReadSettings().Attribute("holdReading") == false,
            "the reader reopens normally at the saved passage");
        Stop();
        Console.WriteLine("PASS Escape exits hold mode at the current page, frees the shortcut and persists across restarts");
    }

    void ExerciseHold(byte? storedKey, uint storedModifiers, byte key, byte releaseFirst)
    {
        bool useAlt = key == Q;
        Start(true, useAlt, storedKey, storedModifiers, delegate(XElement prefs) {
            if (storedKey == X) {
                prefs.Add(new XAttribute("previousKey", LeftKey), new XAttribute("previousModifiers", 0),
                    new XAttribute("nextKey", RightKey), new XAttribute("nextModifiers", 0));
            }
        });
        Wait(() => !IsWindowVisible(bookWindow), "reader concealed on opening the book");
        Wait(() => Chapter() == 0, "initial bookmark");
        Rect rect;
        Require(GetWindowRect(bookWindow, out rect), "cannot read the book window bounds");
        var bookBounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        var client = RectangleToScreen(ClientRectangle);
        Require(client.Contains(bookBounds), "book window " + bookBounds + " must be inside the test surface " + client);
        var clickPoint = new Point(bookBounds.Left + bookBounds.Width / 2, bookBounds.Top + bookBounds.Height / 2);
        Require(WindowFromPoint(clickPoint) == Handle, "foreground form must own the click point before revealing the reader");
        var saved = ReadSettings();
        Require((int?)saved.Attribute("holdKey") == key && (int?)saved.Attribute("holdModifiers") == (useAlt ? 1 : 0),
            "migrated or custom binding must match the saved settings");
        Require((bool?)saved.Attribute("singleHold") == !useAlt, "wrong trigger mode for the saved binding");
        if (storedModifiers == 6) {
            int keys = pressed[F8];
            Key(Ctrl, true); Key(Shift, true); Key(F8, true); Key(F8, false); Key(Shift, false); Key(Ctrl, false);
            Wait(() => pressed[F8] > keys, "retired Ctrl+Shift+F8 reaches the underlying app");
        }
        if (useAlt) {
            int keys = pressed[Q];
            Tap(Q);
            Wait(() => pressed[Q] > keys, "Q alone stays with the underlying app");
            Require(!IsWindowVisible(bookWindow), "partial shortcut revealed reader");
            Key(Alt, true);
        }
        Key(key, true);
        Wait(() => IsWindowVisible(bookWindow), "fully held shortcut reveals reader");
        Require(GetForegroundWindow() == Handle, "reader stole focus");
        Require(GetWindowRect(bookWindow, out rect) && Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom).Contains(clickPoint),
            "click point must also be inside the visible reader");
        Point outside = Cursor.Position;
        int priorClicks = clicks;
        Cursor.Position = clickPoint;
        Require(Cursor.Position == clickPoint, "mouse must reach the book window");
        ClickPointer();
        Wait(() => clicks > priorClicks, String.Format("click through the reader at {0} (hit 0x{1:X}, book 0x{2:X}, underlying 0x{3:X}, book exstyle 0x{4:X})",
            clickPoint, WindowFromPoint(clickPoint).ToInt64(), bookWindow.ToInt64(), Handle.ToInt64(), GetWindowLong(bookWindow, -20)));
        Cursor.Position = outside;
        int before = wheelEvents;
        Wheel(-120);
        Wait(() => Chapter() == 1, "wheel outside window advances book");
        Wheel(120);
        Wait(() => Chapter() == 0, "upward wheel returns to the previous chapter");
        Require(wheelEvents == before, "the underlying app received a wheel event while reading");
        if (!storedKey.HasValue || storedKey == X) {
            TurnByKey(L, 1);
            TurnByKey(J, 0);
            Console.WriteLine("PASS default J/L keys page with the pointer outside the reader");
        }
        var release = Stopwatch.StartNew();
        Key(releaseFirst, false);
        Wait(() => !IsWindowVisible(bookWindow), "releasing a required key hides reader");
        Console.WriteLine("Release to hidden HWND observed in " + release.ElapsedMilliseconds + " ms.");
        if (useAlt) Key(releaseFirst == Q ? Alt : Q, false);
        Wheel(-120);
        Wait(() => wheelEvents > before, "wheel returned to the underlying app");
        Require(GetForegroundWindow() == Handle, "reader changed keyboard focus");
        if (releaseFirst == Alt) {
            ShowSettings();
            Key(0x1B, true); Key(0x1B, false);
            Wait(() => !IsWindowVisible(bookWindow), "closing settings rearms the reader");
        }
        Stop();
        Console.WriteLine("PASS " + (releaseFirst == Alt ? "default Alt+Q, release Alt" :
            useAlt ? "migrated default to Alt+Q, release Q" : "custom single F8, scrolling"));
    }

    void TurnByKey(byte key, int target, byte modifier = 0)
    {
        int downs = pressed[key], ups = released[key];
        string context = GetForegroundWindow() == bookWindow ? "ordinary" : "held";
        if (modifier == 0) Tap(key); else Chord(modifier, key);
        Wait(() => Chapter() == target, context + " reading: page key " + (Keys)key + " reached chapter " + target);
        Require(downs == pressed[key] && ups == released[key], "page key leaked to the foreground application");
    }

    void ExerciseLegacyPageKeys()
    {
        // Importing J as the new previous-page default would collide with this user's Alt+J trigger.
        Start(true, true, J, 1, delegate(XElement prefs) {
            prefs.Add(new XAttribute("previousKey", LeftKey), new XAttribute("previousModifiers", 0),
                new XAttribute("nextKey", K), new XAttribute("nextModifiers", 0));
        });
        Wait(() => !IsWindowVisible(bookWindow) && Chapter() == 0, "custom legacy profile opened");
        ExpectBinding("hold", J, 1);
        ExpectBinding("previous", LeftKey, 0);
        ExpectBinding("next", K, 0);
        Key(Alt, true); Key(J, true);
        Wait(() => IsWindowVisible(bookWindow), "legacy custom Alt+J still opens the reader");
        TurnByKey(K, 1);
        TurnByKey(LeftKey, 0);
        Key(J, false); Key(Alt, false);
        Wait(() => !IsWindowVisible(bookWindow), "legacy custom trigger released");
        Stop();
        Console.WriteLine("PASS legacy custom hold and page keys survive a default-key collision");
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
        // Invoke is asynchronous. A second recording on the same button must wait for fresh focus.
        if (button.Current.HasKeyboardFocus) {
            FindControl("HoldReading").SetFocus();
            Wait(() => !button.Current.HasKeyboardFocus, "focus left the previous recording");
        }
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

    void ExpectShortcutError(string message)
    {
        Wait(delegate {
            var status = FindControl("HoldStatus");
            return status != null && !String.IsNullOrWhiteSpace(status.Current.Name);
        }, message);
    }

    void ShowSettings()
    {
        Key(Ctrl, true); Key(restoreModifier, true); Tap(restoreKey); Key(restoreModifier, false); Key(Ctrl, false);
        Wait(() => IsWindowVisible(bookWindow) && GetForegroundWindow() == bookWindow &&
            FindControl("HoldKey") != null, "settings window ready");
    }

    void DisableHoldAndRead()
    {
        var toggle = FindControl("HoldReading");
        ((TogglePattern)toggle.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        Wait(() => (bool?)ReadSettings().Attribute("holdReading") == false, "switch back to ordinary reading");
        Tap(Esc);
        Wait(() => FindControl("HoldKey") == null && GetForegroundWindow() == bookWindow, "ordinary reading has focus");
    }

    void ChooseMode(bool single, byte expectedKey, int expectedModifiers)
    {
        string id = single ? "HoldModeSingle" : "HoldModeCombo";
        var button = FindControl(id);
        Require(button != null, "settings must offer " + id);
        button.SetFocus();
        var mode = (SelectionItemPattern)button.GetCurrentPattern(SelectionItemPattern.Pattern);
        mode.Select();
        Wait(() => mode.Current.IsSelected && (bool?)ReadSettings().Attribute("singleHold") == single,
            "selected " + id);
        ExpectBinding("hold", expectedKey, expectedModifiers);
    }

    void RearmReader()
    {
        Tap(Esc);
        Wait(() => !IsWindowVisible(bookWindow), "closing settings rearms hold-to-read");
        ClickPointer();
        Wait(() => GetForegroundWindow() == Handle, "foreground companion restored");
    }

    void ExerciseSingleMode()
    {
        ChooseMode(true, C, 0);
        RearmReader();
        int prior = pressed[Q];
        Key(Ctrl, true); Key(Q, true);
        Wait(() => pressed[Q] > prior, "inactive Ctrl+Q goes to the foreground app in single-key mode");
        Require(!IsWindowVisible(bookWindow), "the inactive combo opened the reader");
        Key(Q, false); Key(Ctrl, false);
        Key(C, true);
        Wait(() => IsWindowVisible(bookWindow), "default single C reveals the reader");
        TurnByKey(L, 1);
        TurnByKey(J, 0);
        Key(C, false);
        Wait(() => !IsWindowVisible(bookWindow), "releasing C hides the reader");
        ShowSettings();
        RecordShortcut("SingleHoldKey", F8, Shift);
        ExpectShortcutError("single-key recording rejects a modifier");
        ExpectBinding("hold", C, 0);
        RecordShortcut("SingleHoldKey", F8);
        ExpectBinding("hold", F8, 0);
        ChooseMode(false, Q, 2);
        ChooseMode(true, F8, 0);
        Stop();
        OpenReader(); // Reuse the saved profile to check both mode-specific shortcuts across restarts.
        Wait(() => !IsWindowVisible(bookWindow), "custom single mode restored after restarting");
        Key(F8, true);
        Wait(() => IsWindowVisible(bookWindow), "remembered single key F8 reveals the reader");
        Key(F8, false);
        Wait(() => !IsWindowVisible(bookWindow), "releasing the remembered single key hides the reader");
        ShowSettings();
        ChooseMode(false, Q, 2);
        Console.WriteLine("PASS C single-key default and independent F8 / Ctrl+Q bindings across restart");
    }

    void ExerciseCustomPageKeys()
    {
        Start(true, true);
        Wait(() => !IsWindowVisible(bookWindow) && Chapter() == 0, "reader waiting for its shortcut");
        ShowSettings();
        RecordShortcut("HoldKey", Q);
        ExpectShortcutError("combo recording requires a modifier");
        ExpectBinding("hold", Q, 1);
        RecordShortcut("HoldKey", Q, Ctrl);
        ExpectBinding("hold", Q, 2);
        ExerciseSingleMode();
        RecordShortcut("PreviousPageKey", K);
        ExpectBinding("previous", K, 0);
        RecordShortcut("NextPageKey", J, Shift);
        ExpectBinding("next", J, 4);
        RecordShortcut("PreviousPageKey", J, Shift);
        ExpectShortcutError("duplicate page shortcut is reported");
        ExpectBinding("previous", K, 0);
        RecordShortcut("NextPageKey", Esc);
        Require(IsWindowVisible(bookWindow), "Escape during recording must keep settings open");
        RearmReader();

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
        Console.WriteLine("PASS recorded hold and page shortcuts, validation, key routing and release");
    }

    void ExerciseOrdinaryReading()
    {
        ShowSettings();
        DisableHoldAndRead();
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
        Console.WriteLine("PASS ordinary reader and search text entry");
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
        SetProcessDPIAware();
        if (args.Length == 1 && args[0] == "--local-input-desktop") return LocalDesktop.Run();
        if (args.Length != 1 || args[0] != "--dedicated-input-desktop") return 2;
        LocalDesktop.SetLogIfLocal();
        using (var test = new HoldTest()) {
            string profile = Path.GetDirectoryName(test.settings);
            if (Directory.Exists(profile)) { Console.Error.WriteLine("A clean test profile is required."); return 2; }
            Directory.CreateDirectory(profile);
            try {
                test.WriteBook();
                test.Text = "FloatLeaf underlying application";
                test.FormBorderStyle = FormBorderStyle.None;
                test.AutoScaleMode = AutoScaleMode.None;
                test.StartPosition = FormStartPosition.Manual;
                test.Bounds = Screen.PrimaryScreen.WorkingArea;
                test.Show();
                Application.AddMessageFilter(test);
                test.Run(Environment.GetEnvironmentVariable("FLOATLEAF_TEST_HOLD_ONLY") == "1");
                return 0;
            } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally {
                Application.RemoveMessageFilter(test);
                foreach (byte vk in new byte[] { Esc, C, Q, J, K, L, X, Alt, F8, Shift, Ctrl }) Key(vk, false);
                test.Stop();
                File.Delete(test.settings);
                if (!Directory.EnumerateFileSystemEntries(profile).Any()) Directory.Delete(profile);
            }
        }
    }
}
