using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;

namespace FloatLeaf;

public sealed partial class ReaderWindow
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void HoldEvent(int kind);
    [DllImport("FloatLeafReader")] static extern int fl_check_hold(int code, int modifiers, int prompt);
    [DllImport("FloatLeafReader")] static extern int fl_start_hold(nint window, int hold, int holdModifiers,
        int previous, int previousModifiers, int next, int nextModifiers, HoldEvent callback);
    [DllImport("FloatLeafReader")] static extern void fl_stop_hold(int restoreWindow);

    // The native event tap delivers on the AppKit main run loop.
    readonly HoldEvent holdEvent;
    bool holdArmed;

    string? HoldError(int result) => result switch {
        0 => null,
        1 => L("请在「系统设置 → 隐私与安全性 → 辅助功能」允许浮页，再开启按住阅读。",
               "Allow FloatLeaf in System Settings → Privacy & Security → Accessibility, then enable hold-to-read."),
        2 => L("显示键已被占用，请换一个键位。", "The show shortcut is in use. Choose another."),
        _ => L("无法启用全局按键，请重新开启按住阅读。", "Global shortcuts are unavailable. Try enabling hold-to-read again.")
    };

    string? CheckHoldShortcut(MacReaderShortcuts candidate)
    {
        if (!candidate.Enabled) return null;
        var key = candidate.Hold;
        return HoldError(fl_check_hold(key.KeyCode, key.Modifiers, prefs.Shortcuts.Enabled ? 0 : 1));
    }

    void ArmHoldReading()
    {
        var keys = prefs.Shortcuts;
        if (holdArmed || !keys.Enabled || nativeWindow == 0 || view != "read" || dialogOpen || closed) return;
        Conceal(false);
        int result = fl_start_hold(nativeWindow, keys.Hold.KeyCode, keys.Hold.Modifiers,
            keys.Previous.KeyCode, keys.Previous.Modifiers, keys.Next.KeyCode, keys.Next.Modifiers, holdEvent);
        holdArmed = result == 0;
        if (HoldError(result) is string reason) { ShowSettings(); Notify(reason); }
    }

    void DisarmHoldReading()
    {
        if (!holdArmed) return;
        holdArmed = false;
        fl_stop_hold(closed ? 0 : 1);
    }

    void ExitHoldReading()
    {
        if (closed || !prefs.Shortcuts.Enabled) return;
        prefs.Shortcuts = prefs.Shortcuts with { Enabled = false };
        prefsDirty = true;
        DisarmHoldReading();
        if (book != null) Read();
        else {
            ShowLibrary();
            SetMenus();
        }
        Reveal();
        Save();
    }

    void OnHoldEvent(int kind)
    {
        if (!holdArmed || view != "read" || closed) return;
        if (kind == -1 || kind == 2) reader.Turn(kind == -1 ? -1 : 1);
        else if (kind == 3) { Reveal(); Notify(HoldError(3)!); }
        else if (kind == 4) ExitHoldReading();
    }

    // WKWebView handles keystrokes inside the book. This covers the Avalonia part of the reader.
    void HandleReaderPageKey(KeyEventArgs e)
    {
        if (e.Handled || holdArmed || view != "read" || e.Source is TextBox ||
            (e.Source is Button && e.Key is Key.Enter or Key.Space)) return;
        string code = e.PhysicalKey.ToString();
        if (code.Length == 1 && code[0] >= 'A' && code[0] <= 'Z') code = "Key" + code;
        int modifiers = ((e.KeyModifiers & KeyModifiers.Alt) != 0 ? MacShortcut.Option : 0) |
            ((e.KeyModifiers & KeyModifiers.Control) != 0 ? MacShortcut.Control : 0) |
            ((e.KeyModifiers & KeyModifiers.Shift) != 0 ? MacShortcut.Shift : 0) |
            ((e.KeyModifiers & KeyModifiers.Meta) != 0 ? MacShortcut.Command : 0);
        var keys = prefs.Shortcuts;
        int turn = keys.Previous.WebCode == code && keys.Previous.Modifiers == modifiers ? -1 :
            keys.Next.WebCode == code && keys.Next.Modifiers == modifiers ? 1 : 0;
        if (turn == 0) return;
        e.Handled = true;
        if (pressedPageKeys.Add(e.PhysicalKey)) reader.Turn(turn);
    }

    readonly HashSet<PhysicalKey> pressedPageKeys = new();
}
