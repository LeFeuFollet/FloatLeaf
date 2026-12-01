using System.Runtime.InteropServices;
using System.Windows.Input;

namespace FloatLeaf
{
    internal struct ReaderShortcut
    {
        internal static readonly ReaderShortcut DefaultHold = new ReaderShortcut(0x58, 1);
        internal static readonly ReaderShortcut DefaultPrevious = new ReaderShortcut(0x25, 0);
        internal static readonly ReaderShortcut DefaultNext = new ReaderShortcut(0x27, 0);

        internal readonly int Key;
        internal readonly int Modifiers;

        internal ReaderShortcut(int key, int modifiers)
        {
            Key = key;
            Modifiers = modifiers;
        }

        internal static ReaderShortcut FromEvent(KeyEventArgs e)
        {
            var key = e.Key;
            if (key == System.Windows.Input.Key.System) key = e.SystemKey;
            else if (key == System.Windows.Input.Key.ImeProcessed) key = e.ImeProcessedKey;
            else if (key == System.Windows.Input.Key.DeadCharProcessed) key = e.DeadCharProcessedKey;
            // WPF ModifierKeys and RegisterHotKey use the same Alt/Ctrl/Shift/Win bits.
            return new ReaderShortcut(KeyInterop.VirtualKeyFromKey(key), (int)e.KeyboardDevice.Modifiers);
        }

        internal static bool IsModifier(int vk)
        {
            return (vk >= 0x10 && vk <= 0x12) || vk == 0x5B || vk == 0x5C || (vk >= 0xA0 && vk <= 0xA5);
        }

        internal bool IsValid
        {
            get {
                return (Modifiers & ~7) == 0 && Key >= 8 && Key <= 254 && !IsModifier(Key) &&
                    Key != 0x7B && Key != 0xE5 && Key != 0xE7 && !(Key == 0x2E && (Modifiers & 3) == 3);
            }
        }

        internal static string Validate(ReaderShortcut hold, ReaderShortcut previous, ReaderShortcut next)
        {
            if (!hold.IsValid || !previous.IsValid || !next.IsValid)
                return ReaderText.Get("请选择一个普通按键，可搭配 Ctrl、Alt 或 Shift。F12 由系统保留。",
                    "Choose a key, optionally with Ctrl, Alt or Shift. F12 is reserved by Windows.");
            if (hold.Key == previous.Key || hold.Key == next.Key)
                return ReaderText.Get("翻页主键和按住阅读的主键需要分开。", "Use different primary keys for holding and paging.");
            int previousMods = hold.Modifiers | previous.Modifiers;
            int nextMods = hold.Modifiers | next.Modifiers;
            if (previous.Key == next.Key && previousMods == nextMods)
                return ReaderText.Get("按住阅读时，这两个翻页键相同。请换其中一个。", "These page shortcuts overlap while reading. Change one of them.");
            if (!new ReaderShortcut(previous.Key, previousMods).IsValid || !new ReaderShortcut(next.Key, nextMods).IsValid)
                return ReaderText.Get("按住阅读时，这个翻页组合由系统保留。", "This page shortcut is reserved by Windows while the hold shortcut is down.");
            return null;
        }

        public override string ToString()
        {
            string prefix = ((Modifiers & 2) != 0 ? "Ctrl+" : "") + ((Modifiers & 1) != 0 ? "Alt+" : "") +
                ((Modifiers & 4) != 0 ? "Shift+" : "");
            string name;
            switch (Key) {
                case 0x20: name = ReaderText.Get("空格", "Space"); break;
                case 0x21: name = "Page Up"; break;
                case 0x22: name = "Page Down"; break;
                case 0x25: name = "←"; break;
                case 0x26: name = "↑"; break;
                case 0x27: name = "→"; break;
                case 0x28: name = "↓"; break;
                default: name = KeyName(Key); break;
            }
            return prefix + name;
        }

        private static string KeyName(int vk)
        {
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if ((vk >= 0xBA && vk <= 0xC0) || (vk >= 0xDB && vk <= 0xDF) || vk == 0xE2) {
                // OEM punctuation depends on the keyboard layout.
                char symbol = (char)MapVirtualKey((uint)vk, 2);
                if (!char.IsControl(symbol)) return symbol.ToString();
            }
            return KeyInterop.KeyFromVirtualKey(vk).ToString();
        }

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW", ExactSpelling = true)]
        private static extern uint MapVirtualKey(uint key, uint translation);
    }
}
