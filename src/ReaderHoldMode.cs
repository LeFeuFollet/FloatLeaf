using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Forms = System.Windows.Forms;

namespace FloatLeaf
{
    internal sealed partial class ReaderWindow
    {
        private HoldReadingInput holdInput;
        private ReaderShortcut toggleShortcut;
        private Forms.NotifyIcon holdTray;
        private string holdStatus;
        private int originalHoldStyles;
        private const int ExtendedStyle = -20;
        private const int PassiveWindow = 0x08000000 | 0x00000020; // WS_EX_NOACTIVATE | WS_EX_TRANSPARENT

        private bool HoldArmed { get { return holdInput != null && holdInput.Registered; } }

        private string HoldKeyUnavailable()
        {
            return ReaderText.Get("这个快捷键已被占用或由 Windows 保留，请换一个。",
                "This shortcut is in use or reserved by Windows. Choose another.");
        }

        private string ConfigureHoldReading(bool enabled, ReaderShortcut hold, ReaderShortcut previous, ReaderShortcut next)
        {
            string error = ReaderShortcut.Validate(hold, previous, next);
            if (error != null) return error;
            foreach (ReaderShortcut page in new[] { previous, next }) {
                if (IsReaderCommand(page) || (page.Key == toggleShortcut.Key &&
                    (page.Modifiers | hold.Modifiers) == toggleShortcut.Modifiers))
                    return page + ReaderText.Get(" 与浮页的现有快捷键冲突，请换一个翻页键。",
                        " conflicts with a FloatLeaf command. Choose another page shortcut.");
            }
            if (enabled && !holdInput.CanRegister(hold.Modifiers, hold.Key)) return HoldKeyUnavailable();
            holdStatus = null;
            return null;
        }

        private bool IsReaderCommand(ReaderShortcut shortcut)
        {
            if (shortcut.Equals(toggleShortcut)) return true;
            if (shortcut.Modifiers == 1 && shortcut.Key == 0x25) return true; // Alt+Left: return to passage
            if (shortcut.Modifiers != 2) return false;
            switch (KeyInterop.KeyFromVirtualKey(shortcut.Key)) {
                case Key.O: case Key.D: case Key.F: case Key.B: case Key.T:
                case Key.Home: case Key.OemComma: case Key.C: case Key.A: return true;
                default: return false;
            }
        }

        private void SyncHoldReading(bool readingBook)
        {
            if (closed || holdInput == null || (prefs.HoldReading && readingBook) == HoldArmed) return;
            if (prefs.HoldReading && readingBook) {
                holdInput.SetPageShortcuts(prefs.PreviousShortcut, prefs.NextShortcut);
                if (!holdInput.Configure(true, prefs.HoldShortcut.Modifiers, prefs.HoldShortcut.Key)) {
                    holdStatus = HoldKeyUnavailable();
                    ShowPanel("settings");
                    return;
                }

                holdStatus = null;
                hoverTimer.Stop();
                Hide();
                ShowActivated = false;
                ShowInTaskbar = false;
                int style = GetWindowLong(source.Handle, ExtendedStyle);
                originalHoldStyles = style & PassiveWindow;
                SetWindowLong(source.Handle, ExtendedStyle, style | PassiveWindow);
                Topmost = true;
                SetChrome(true);
                ShowHoldTray();
            } else {
                holdInput.Configure(false, 0, 0);
                int style = GetWindowLong(source.Handle, ExtendedStyle);
                SetWindowLong(source.Handle, ExtendedStyle, (style & ~PassiveWindow) | originalHoldStyles);
                ShowActivated = true;
                ShowInTaskbar = true;
                Topmost = prefs.Pinned;
                holdTray.Visible = false;
                RevealControls();
                Show();
                hoverTimer.Start();
            }
        }

        private void ShowHeldPage(bool visible)
        {
            if (visible) {
                wheelDelta = 0;
                Opacity = 1;
                Show();
            } else if (!closed) Hide();
        }

        private void TurnHeldWheel(int delta)
        {
            if (Math.Sign(wheelDelta) != Math.Sign(delta)) wheelDelta = 0;
            wheelDelta += delta;
            int step = Mouse.MouseWheelDeltaForOneLine;
            while (Math.Abs(wheelDelta) >= step) {
                int direction = Math.Sign(wheelDelta);
                wheelDelta -= direction * step;
                TurnPage(-direction);
            }
        }

        private void OpenHoldSettings()
        {
            if (!HoldArmed) return;
            ShowPanel("settings");
            Activate();
        }

        private void ShowHoldTray()
        {
            if (holdTray == null) {
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("", null, delegate { ExitHoldReading(); });
                menu.Items.Add("", null, delegate { OpenHoldSettings(); });
                holdTray = new Forms.NotifyIcon {
                    Icon = System.Drawing.Icon.ExtractAssociatedIcon(typeof(ReaderWindow).Assembly.Location),
                    ContextMenuStrip = menu
                };
                holdTray.DoubleClick += delegate { OpenHoldSettings(); };
            }
            holdTray.ContextMenuStrip.Items[0].Text = ReaderText.Get("退出按住阅读", "Exit hold-to-read");
            holdTray.ContextMenuStrip.Items[1].Text = ReaderText.Get("阅读设置", "Reading settings");
            holdTray.Text = ReaderText.Get("浮页 · 右键退出按住阅读", "FloatLeaf · Right-click to exit hold-to-read");
            holdTray.Visible = true;
        }

        private void ExitHoldReading()
        {
            if (!HoldArmed) return;
            prefs.HoldReading = false;
            SyncHoldReading(IsReading());
            Activate();
            reading.Focus();
            SaveState();
        }

        private void DisposeHoldReading()
        {
            if (holdInput != null) holdInput.Dispose();
            if (holdTray != null) {
                var icon = holdTray.Icon;
                var menu = holdTray.ContextMenuStrip;
                holdTray.Dispose();
                menu.Dispose();
                if (icon != null) icon.Dispose();
            }
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", ExactSpelling = true)]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    }
}
