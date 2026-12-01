using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace FloatLeaf
{
    internal sealed class HoldReadingInput : IDisposable
    {
        private const int FirstHotKey = 0x464D, SecondHotKey = 0x464E, ProbeHotKey = 0x464F;
        private const int WmHotKey = 0x0312, WmMouseWheel = 0x020A, WmKeyUp = 0x0101, WmSysKeyUp = 0x0105;
        private const uint NoRepeat = 0x4000;
        private readonly IntPtr window;
        private readonly Func<bool> canBegin;
        private readonly Action<bool> visibilityChanged;
        private readonly Action<int> wheelDelta;
        private readonly Dispatcher dispatcher;
        private readonly DispatcherTimer checkRelease;
        private readonly HookProc mouseProc, keyProc;
        private readonly Queue<int> pendingWheel = new Queue<int>();
        private IntPtr mouseHook, keyHook;
        private int hotKeyId, modifiers, key, holdNumber;
        private bool releaseQueued;

        internal bool Registered { get { return hotKeyId != 0; } }
        internal bool Held { get { return mouseHook != IntPtr.Zero; } }

        internal HoldReadingInput(IntPtr hwnd, Func<bool> canBegin, Action<bool> visibilityChanged, Action<int> wheelDelta)
        {
            window = hwnd;
            this.canBegin = canBegin;
            this.visibilityChanged = visibilityChanged;
            this.wheelDelta = wheelDelta;
            dispatcher = Dispatcher.CurrentDispatcher;
            mouseProc = MouseInput;
            keyProc = KeyInput;
            // Windows can withhold a key-up when the input desktop changes (for example, on lock).
            checkRelease = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(35) };
            checkRelease.Tick += delegate { if (!ChordDown()) EndHold(true); };
        }

        internal bool CanRegister(int newModifiers, int newKey)
        {
            if (!ValidShortcut(newModifiers, newKey)) return false;
            if (Registered && modifiers == newModifiers && key == newKey) return true;
            if (!RegisterHotKey(window, ProbeHotKey, NoRepeat | (uint)newModifiers, (uint)newKey)) return false;
            UnregisterHotKey(window, ProbeHotKey);
            return true;
        }

        internal bool Configure(bool enabled, int newModifiers, int newKey)
        {
            int nextId = 0;
            if (enabled) {
                if (!ValidShortcut(newModifiers, newKey)) return false;
                if (Registered && modifiers == newModifiers && key == newKey) return true;
                // Keep the old binding until Windows has granted the replacement.
                nextId = hotKeyId == FirstHotKey ? SecondHotKey : FirstHotKey;
                if (!RegisterHotKey(window, nextId, NoRepeat | (uint)newModifiers, (uint)newKey)) return false;
            }
            if (Registered) UnregisterHotKey(window, hotKeyId);
            hotKeyId = nextId;
            modifiers = newModifiers;
            key = newKey;
            Release();
            return true;
        }

        private static bool ValidShortcut(int mods, int vk)
        {
            // Keep the primary key separate from modifiers, the mouse, and F12 (reserved for debuggers).
            if ((mods & ~7) != 0 || vk < 8 || vk > 254 || vk == 0x7B ||
                (vk >= 0x10 && vk <= 0x12) || (vk >= 0x5B && vk <= 0x5C) ||
                (vk >= 0xA0 && vk <= 0xA5)) return false;
            return !(vk == 0x2E && (mods & 3) == 3);
        }

        internal bool ProcessMessage(int message, IntPtr wParam, IntPtr lParam)
        {
            if (message != WmHotKey || !Registered || wParam.ToInt32() != hotKeyId) return false;
            int chord = lParam.ToInt32();
            if ((chord >> 16) != key || (chord & 15) != modifiers) return true;
            if (releaseQueued) EndHold(true);
            if (Held || !canBegin() || !ChordDown()) return true;
            IntPtr module = GetModuleHandle(null);
            keyHook = SetWindowsHookEx(13, keyProc, module, 0); // WH_KEYBOARD_LL
            if (keyHook == IntPtr.Zero) return true;
            mouseHook = SetWindowsHookEx(14, mouseProc, module, 0); // WH_MOUSE_LL
            if (!Held) {
                UnhookWindowsHookEx(keyHook);
                keyHook = IntPtr.Zero;
                return true;
            }
            holdNumber++;
            checkRelease.Start();
            visibilityChanged(true);
            return true;
        }

        private static bool Down(int vk) { return GetAsyncKeyState(vk) < 0; }

        private bool ChordDown()
        {
            return Down(key) && Down(0x12) == ((modifiers & 1) != 0) && Down(0x11) == ((modifiers & 2) != 0) &&
                Down(0x10) == ((modifiers & 4) != 0) && !Down(0x5B) && !Down(0x5C);
        }

        private IntPtr KeyInput(int code, IntPtr message, IntPtr data)
        {
            int kind = message.ToInt32();
            if (code >= 0 && Held && !releaseQueued && (kind == WmKeyUp || kind == WmSysKeyUp)) {
                int released = Marshal.ReadInt32(data);
                if (released == key || ReleasesModifier(released, 1, 0x12, 0xA4) ||
                    ReleasesModifier(released, 2, 0x11, 0xA2) || ReleasesModifier(released, 4, 0x10, 0xA0)) {
                    releaseQueued = true;
                    int number = holdNumber;
                    dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(delegate {
                        if (releaseQueued && number == holdNumber) EndHold(true);
                    }));
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        private bool ReleasesModifier(int released, int mask, int generic, int left)
        {
            if ((modifiers & mask) == 0) return false;
            return released == generic || (released == left && !Down(left + 1)) || (released == left + 1 && !Down(left));
        }

        private IntPtr MouseInput(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0 && Held && !releaseQueued && message.ToInt32() == WmMouseWheel && ChordDown()) {
                // MSLLHOOKSTRUCT.mouseData follows POINT; its high word is a signed wheel delta.
                int delta = (short)(Marshal.ReadInt32(data, 8) >> 16);
                if (pendingWheel.Count == 0) {
                    int number = holdNumber;
                    dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                        if (Held && !releaseQueued && number == holdNumber) DeliverWheel();
                    }));
                }
                pendingWheel.Enqueue(delta);
                return new IntPtr(1);
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        private void DeliverWheel()
        {
            while (pendingWheel.Count > 0) wheelDelta(pendingWheel.Dequeue());
        }

        private void EndHold(bool finishWheel)
        {
            if (!Held) return;
            checkRelease.Stop();
            UnhookWindowsHookEx(mouseHook);
            UnhookWindowsHookEx(keyHook);
            mouseHook = keyHook = IntPtr.Zero;
            releaseQueued = false;
            visibilityChanged(false);
            // Hide before laying out any pages from the last wheel burst of this hold.
            if (finishWheel) DeliverWheel();
            else pendingWheel.Clear();
        }

        internal void Release() { EndHold(false); }
        public void Dispose() { Configure(false, 0, 0); }

        private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SetWindowsHookEx(int type, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    }
}
