using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace FloatLeaf
{
    internal sealed class HoldReadingInput : IDisposable
    {
        private const int FirstHotKey = 0x464D, SecondHotKey = 0x464E, ProbeHotKey = 0x464F;
        private const int WmHotKey = 0x0312, WmMouseWheel = 0x020A;
        private const int WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;
        private const uint NoRepeat = 0x4000;
        private readonly IntPtr window;
        private readonly Func<bool> canBegin;
        private readonly Action<bool> visibilityChanged;
        private readonly Action<int> wheelDelta, turnPage;
        private readonly Action exitHold;
        private readonly Dispatcher dispatcher;
        private readonly DispatcherTimer checkRelease;
        private readonly HookProc mouseProc, keyProc;
        private readonly Queue<Action> pendingInput = new Queue<Action>();
        private readonly HashSet<int> capturedKeys = new HashSet<int>(), passedKeys = new HashSet<int>();
        private ReaderShortcut previous = ReaderShortcut.DefaultPrevious, next = ReaderShortcut.DefaultNext;
        private IntPtr mouseHook, keyHook;
        private int hotKeyId, modifiers, key, holdNumber;
        private bool releaseQueued;
        private DispatcherOperation exitRequest;

        internal bool Registered { get { return hotKeyId != 0; } }
        internal bool Held { get { return mouseHook != IntPtr.Zero; } }
        private bool AcceptsInput { get { return Held && !releaseQueued && exitRequest == null; } }

        internal HoldReadingInput(IntPtr hwnd, Func<bool> canBegin, Action<bool> visibilityChanged,
            Action<int> wheelDelta, Action<int> turnPage, Action exitHold)
        {
            window = hwnd;
            this.canBegin = canBegin;
            this.visibilityChanged = visibilityChanged;
            this.wheelDelta = wheelDelta;
            this.turnPage = turnPage;
            this.exitHold = exitHold;
            dispatcher = Dispatcher.CurrentDispatcher;
            mouseProc = MouseInput;
            keyProc = KeyInput;
            // Windows can withhold a key-up when the input desktop changes (for example, on lock).
            checkRelease = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(35) };
            checkRelease.Tick += delegate { if (!HoldKeysDown()) EndHold(true); };
        }

        internal void SetPageShortcuts(ReaderShortcut previous, ReaderShortcut next)
        {
            this.previous = previous;
            this.next = next;
        }

        internal bool CanRegister(int newModifiers, int newKey)
        {
            if (!new ReaderShortcut(newKey, newModifiers).IsValid) return false;
            if (Registered && modifiers == newModifiers && key == newKey) return true;
            if (!RegisterHotKey(window, ProbeHotKey, NoRepeat | (uint)newModifiers, (uint)newKey)) return false;
            UnregisterHotKey(window, ProbeHotKey);
            return true;
        }

        internal bool Configure(bool enabled, int newModifiers, int newKey)
        {
            int nextId = 0;
            if (enabled) {
                if (!new ReaderShortcut(newKey, newModifiers).IsValid) return false;
                if (Registered && modifiers == newModifiers && key == newKey) return true;
                // Keep the old binding until Windows has granted the replacement.
                nextId = hotKeyId == FirstHotKey ? SecondHotKey : FirstHotKey;
                if (!RegisterHotKey(window, nextId, NoRepeat | (uint)newModifiers, (uint)newKey)) return false;
            }
            if (Registered) UnregisterHotKey(window, hotKeyId);
            if (exitRequest != null) { exitRequest.Abort(); exitRequest = null; }
            hotKeyId = nextId;
            modifiers = newModifiers;
            key = newKey;
            Release();
            return true;
        }

        internal bool ProcessMessage(int message, IntPtr wParam, IntPtr lParam)
        {
            if (message != WmHotKey || !Registered || wParam.ToInt32() != hotKeyId) return false;
            int chord = lParam.ToInt32();
            if ((chord >> 16) != key || (chord & 15) != modifiers) return true;
            if (exitRequest != null) return true;
            if (releaseQueued) EndHold(true);
            if (Held || !canBegin() || !Down(key) || CurrentModifiers() != modifiers) return true;
            IntPtr module = GetModuleHandle(null);
            if (keyHook == IntPtr.Zero) keyHook = SetWindowsHookEx(13, keyProc, module, 0); // WH_KEYBOARD_LL
            if (keyHook == IntPtr.Zero) return true;
            mouseHook = SetWindowsHookEx(14, mouseProc, module, 0); // WH_MOUSE_LL
            if (!Held) {
                UnhookKeysWhenIdle();
                return true;
            }
            // A key already down belongs to the foreground app until its release.
            passedKeys.Clear();
            if (Down(previous.Key)) passedKeys.Add(previous.Key);
            if (Down(next.Key)) passedKeys.Add(next.Key);
            if (Down(ReaderShortcut.EscapeKey)) passedKeys.Add(ReaderShortcut.EscapeKey);
            holdNumber++;
            checkRelease.Start();
            visibilityChanged(true);
            return true;
        }

        private static bool Down(int vk) { return GetAsyncKeyState(vk) < 0; }

        private static int CurrentModifiers()
        {
            return (Down(0x12) ? 1 : 0) | (Down(0x11) ? 2 : 0) | (Down(0x10) ? 4 : 0) |
                (Down(0x5B) || Down(0x5C) ? 8 : 0);
        }

        private bool HoldKeysDown()
        {
            return Down(key) && (CurrentModifiers() & (modifiers | 8)) == modifiers;
        }

        private IntPtr KeyInput(int code, IntPtr message, IntPtr data)
        {
            if (code < 0) return CallNextHookEx(IntPtr.Zero, code, message, data);
            int kind = message.ToInt32();
            int vk = Marshal.ReadInt32(data);
            if (kind == WmKeyUp || kind == WmSysKeyUp) {
                passedKeys.Remove(vk);
                if (capturedKeys.Remove(vk)) {
                    UnhookKeysWhenIdle();
                    return new IntPtr(1);
                }
                if (AcceptsInput && (vk == key || ReleasesModifier(vk, 1, 0x12, 0xA4) ||
                    ReleasesModifier(vk, 2, 0x11, 0xA2) || ReleasesModifier(vk, 4, 0x10, 0xA0))) {
                    releaseQueued = true;
                    int number = holdNumber;
                    dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(delegate {
                        if (releaseQueued && number == holdNumber) EndHold(true);
                    }));
                }
            } else if (kind == WmKeyDown || kind == WmSysKeyDown) {
                if (capturedKeys.Contains(vk)) return new IntPtr(1);
                if (AcceptsInput && vk == ReaderShortcut.EscapeKey && !passedKeys.Contains(vk) && HoldKeysDown()) {
                    capturedKeys.Add(vk);
                    // Unregistering while the trigger is down must not leak its repeats or key-up.
                    capturedKeys.Add(key);
                    exitRequest = dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(delegate {
                        exitRequest = null;
                        DeliverInput();
                        exitHold();
                    }));
                    return new IntPtr(1);
                }
                if (AcceptsInput && (vk == previous.Key || vk == next.Key) && !passedKeys.Contains(vk)) {
                    int pressed = CurrentModifiers();
                    int direction = 0;
                    if (vk == previous.Key && pressed == (modifiers | previous.Modifiers)) direction = -1;
                    if (vk == next.Key && pressed == (modifiers | next.Modifiers)) direction = 1;
                    if (direction != 0 && Down(key)) {
                        capturedKeys.Add(vk);
                        QueueInput(delegate { turnPage(direction); });
                        return new IntPtr(1);
                    }
                    passedKeys.Add(vk);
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
            if (code >= 0 && AcceptsInput && message.ToInt32() == WmMouseWheel && HoldKeysDown()) {
                // MSLLHOOKSTRUCT.mouseData follows POINT; its high word is a signed wheel delta.
                int delta = (short)(Marshal.ReadInt32(data, 8) >> 16);
                QueueInput(delegate { wheelDelta(delta); });
                return new IntPtr(1);
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        private void QueueInput(Action action)
        {
            if (pendingInput.Count == 0) {
                int number = holdNumber;
                dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                    if (AcceptsInput && number == holdNumber) DeliverInput();
                }));
            }
            pendingInput.Enqueue(action);
        }

        private void DeliverInput()
        {
            while (pendingInput.Count > 0) pendingInput.Dequeue()();
        }

        private void UnhookKeysWhenIdle()
        {
            // A consumed down keeps its matching up, including after the book hides or the mode exits.
            if (!Held && capturedKeys.Count == 0 && keyHook != IntPtr.Zero) {
                UnhookWindowsHookEx(keyHook);
                keyHook = IntPtr.Zero;
            }
        }

        private void EndHold(bool finishInput)
        {
            if (!Held) return;
            checkRelease.Stop();
            UnhookWindowsHookEx(mouseHook);
            mouseHook = IntPtr.Zero;
            UnhookKeysWhenIdle();
            releaseQueued = false;
            visibilityChanged(false);
            if (finishInput) DeliverInput();
            else pendingInput.Clear();
        }

        internal void Release() { EndHold(false); }
        public void Dispose()
        {
            capturedKeys.Clear();
            Configure(false, 0, 0);
            UnhookKeysWhenIdle();
        }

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
