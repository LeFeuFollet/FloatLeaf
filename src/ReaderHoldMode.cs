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

        private string ConfigureHoldReading(bool enabled, int key, int modifiers)
        {
            if (enabled && !holdInput.CanRegister(modifiers, key)) return HoldKeyUnavailable();
            holdStatus = null;
            return null;
        }

        private void SyncHoldReading(bool readingBook)
        {
            if (closed || holdInput == null || (prefs.HoldReading && readingBook) == HoldArmed) return;
            if (prefs.HoldReading && readingBook) {
                if (!holdInput.Configure(true, prefs.HoldModifiers, prefs.HoldKey)) {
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
                if (holdTray == null) {
                    holdTray = new Forms.NotifyIcon {
                        Icon = System.Drawing.Icon.ExtractAssociatedIcon(typeof(ReaderWindow).Assembly.Location)
                    };
                    holdTray.DoubleClick += delegate { OpenHoldSettings(); };
                }
                holdTray.Text = ReaderText.Get("浮页 · 双击打开阅读设置", "FloatLeaf · Double-click for reading settings");
                holdTray.Visible = true;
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

        private void DisposeHoldReading()
        {
            if (holdInput != null) holdInput.Dispose();
            if (holdTray != null) {
                var icon = holdTray.Icon;
                holdTray.Dispose();
                if (icon != null) icon.Dispose();
            }
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", ExactSpelling = true)]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    }
}
