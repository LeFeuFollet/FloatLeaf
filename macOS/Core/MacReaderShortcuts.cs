#nullable enable
using System.Text.Json.Serialization;

namespace FloatLeaf;

public readonly record struct MacShortcut(int KeyCode, int Modifiers)
{
    public const int Option = 1, Control = 2, Shift = 4, Command = 8;

    // Carbon virtual key codes identify the physical keys delivered by NSEvent and CGEvent.
    static readonly Dictionary<int, string> Codes = new() {
        [0x00] = "KeyA", [0x01] = "KeyS", [0x02] = "KeyD", [0x03] = "KeyF",
        [0x04] = "KeyH", [0x05] = "KeyG", [0x06] = "KeyZ", [0x07] = "KeyX",
        [0x08] = "KeyC", [0x09] = "KeyV", [0x0a] = "IntlBackslash", [0x0b] = "KeyB",
        [0x0c] = "KeyQ", [0x0d] = "KeyW", [0x0e] = "KeyE", [0x0f] = "KeyR",
        [0x10] = "KeyY", [0x11] = "KeyT", [0x12] = "Digit1", [0x13] = "Digit2",
        [0x14] = "Digit3", [0x15] = "Digit4", [0x16] = "Digit6", [0x17] = "Digit5",
        [0x18] = "Equal", [0x19] = "Digit9", [0x1a] = "Digit7", [0x1b] = "Minus",
        [0x1c] = "Digit8", [0x1d] = "Digit0", [0x1e] = "BracketRight", [0x1f] = "KeyO",
        [0x20] = "KeyU", [0x21] = "BracketLeft", [0x22] = "KeyI", [0x23] = "KeyP",
        [0x24] = "Enter", [0x25] = "KeyL", [0x26] = "KeyJ", [0x27] = "Quote",
        [0x28] = "KeyK", [0x29] = "Semicolon", [0x2a] = "Backslash", [0x2b] = "Comma",
        [0x2c] = "Slash", [0x2d] = "KeyN", [0x2e] = "KeyM", [0x2f] = "Period",
        [0x30] = "Tab", [0x31] = "Space", [0x32] = "Backquote", [0x33] = "Backspace",
        [0x40] = "F17", [0x41] = "NumpadDecimal", [0x43] = "NumpadMultiply",
        [0x45] = "NumpadAdd", [0x4b] = "NumpadDivide", [0x4c] = "NumpadEnter",
        [0x4e] = "NumpadSubtract", [0x4f] = "F18", [0x50] = "F19", [0x51] = "NumpadEqual",
        [0x52] = "Numpad0", [0x53] = "Numpad1", [0x54] = "Numpad2", [0x55] = "Numpad3",
        [0x56] = "Numpad4", [0x57] = "Numpad5", [0x58] = "Numpad6", [0x59] = "Numpad7",
        [0x5a] = "F20", [0x5b] = "Numpad8", [0x5c] = "Numpad9", [0x5d] = "IntlYen",
        [0x5e] = "IntlRo", [0x5f] = "NumpadComma", [0x60] = "F5", [0x61] = "F6",
        [0x62] = "F7", [0x63] = "F3", [0x64] = "F8", [0x65] = "F9",
        [0x67] = "F11", [0x69] = "F13", [0x6a] = "F16", [0x6b] = "F14",
        [0x6d] = "F10", [0x6f] = "F12", [0x71] = "F15", [0x72] = "Help",
        [0x73] = "Home", [0x74] = "PageUp", [0x75] = "Delete", [0x76] = "F4",
        [0x77] = "End", [0x78] = "F2", [0x79] = "PageDown", [0x7a] = "F1",
        [0x7b] = "ArrowLeft", [0x7c] = "ArrowRight", [0x7d] = "ArrowDown", [0x7e] = "ArrowUp"
    };

    [JsonIgnore] public string WebCode => Codes.GetValueOrDefault(KeyCode, "");
    internal bool Valid => Codes.ContainsKey(KeyCode) && (Modifiers & ~15) == 0;
    internal bool Recovery => WebCode == "KeyR" && Modifiers == (Command | Option);
    internal bool Reserved => Recovery || (Modifiers, WebCode) switch {
        (Command, "KeyQ" or "KeyW" or "KeyH" or "KeyM" or "Tab" or "Space" or
            "KeyO" or "Home" or "KeyF" or "KeyD" or "Comma" or "KeyT" or "KeyB" or "KeyA" or "KeyC") => true,
        (Option, "ArrowLeft") => true,
        _ => false
    };

    public override string ToString()
    {
        string code = WebCode;
        string key = code switch {
            _ when code.StartsWith("Key") => code[3..],
            _ when code.StartsWith("Digit") => code[5..],
            "Minus" => "−", "Equal" => "=", "BracketLeft" => "[", "BracketRight" => "]", "Quote" => "'",
            "Semicolon" => ";", "Backslash" => "\\", "Comma" => ",", "Slash" => "/", "Period" => ".",
            "Backquote" => "`", "ArrowLeft" => "←", "ArrowRight" => "→", "ArrowUp" => "↑", "ArrowDown" => "↓",
            "Enter" => "↩", "Backspace" => "⌫", "Delete" => "⌦", "Tab" => "⇥", "PageUp" => "⇞", "PageDown" => "⇟",
            "Home" => "↖", "End" => "↘", "IntlYen" => "¥", "IntlRo" or "IntlBackslash" => "\\",
            _ => code
        };
        return ((Modifiers & Control) != 0 ? "⌃" : "") + ((Modifiers & Option) != 0 ? "⌥" : "") +
            ((Modifiers & Shift) != 0 ? "⇧" : "") + ((Modifiers & Command) != 0 ? "⌘" : "") + key;
    }
}

public sealed record MacReaderShortcuts
{
    public bool Enabled { get; init; }
    public bool SingleMode { get; init; }
    public MacShortcut Combo { get; init; } = new(0x0c, MacShortcut.Option);
    public MacShortcut Single { get; init; } = new(0x08, 0);
    public MacShortcut Previous { get; init; } = new(0x26, 0);
    public MacShortcut Next { get; init; } = new(0x25, 0);
    [JsonIgnore] public MacShortcut Hold => SingleMode ? Single : Combo;

    public string? Validate(bool english = false)
    {
        string L(string zh, string en) => english ? en : zh;
        if (!Combo.Valid || !Single.Valid || !Previous.Valid || !Next.Valid)
            return L("请选择字母、数字、符号、导航键或功能键。", "Choose a letter, number, punctuation, navigation or function key.");
        if (Combo.Modifiers == 0)
            return L("组合键需搭配 ⌘、⌥、⌃ 或 ⇧。", "Include ⌘, ⌥, ⌃ or ⇧ in the combination.");
        if (Single.Modifiers != 0)
            return L("单键只需按一个键。", "Press a single key without modifiers.");
        if (Hold.Reserved || Previous.Reserved || Next.Reserved)
            return L("这个键位已用于其他命令，请换一个。", "This shortcut is assigned to another command.");
        if (Hold.KeyCode == Previous.KeyCode || Hold.KeyCode == Next.KeyCode)
            return L("显示键和翻页键需要使用不同的主键。", "Use different primary keys for showing the book and turning pages.");
        var earlier = Previous with { Modifiers = Previous.Modifiers | Hold.Modifiers };
        var later = Next with { Modifiers = Next.Modifiers | Hold.Modifiers };
        if (earlier == later)
            return L("按住阅读时，两个翻页键会重合。", "The page shortcuts overlap while holding the reader open.");
        if (earlier.Recovery || later.Recovery)
            return L("这个翻页组合会触发 ⌘⌥R 唤回浮页。", "This page shortcut would trigger ⌘⌥R to restore FloatLeaf.");
        return null;
    }
}
