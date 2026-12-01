using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace FloatLeaf
{
    internal static partial class ReaderPanels
    {
        internal static bool RecordingShortcut
        {
            get {
                var button = Keyboard.FocusedElement as ShortcutButton;
                return button != null && button.Recording;
            }
        }

        internal static void RejectRegisteredShortcut()
        {
            var button = Keyboard.FocusedElement as ShortcutButton;
            if (button != null && button.Recording) button.Reject();
        }

        private static void AddHoldSettings(Panel owner, FrameworkElement page, ReaderStore prefs, Action changed,
            Func<bool, ReaderShortcut, ReaderShortcut, ReaderShortcut, string> configure, string registrationError)
        {
            string caption = ReaderText.Get("按住快捷键阅读", "Hold a shortcut to read");
            var toggle = new CheckBox { Content = caption, IsChecked = prefs.HoldReading, Height = 29 };
            toggle.SetResourceReference(FrameworkElement.StyleProperty, "PanelSwitch");
            AutomationProperties.SetName(toggle, caption);
            AutomationProperties.SetAutomationId(toggle, "HoldReading");
            owner.Children.Add(toggle);

            var status = Label("", 11, "PanelInk");
            status.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(status, "HoldStatus");
            Action<string> report = delegate(string message) {
                status.Text = message ?? "";
                status.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
            };
            report(registrationError);

            Action<bool, ReaderShortcut, ReaderShortcut, ReaderShortcut> save = delegate(bool enabled,
                ReaderShortcut hold, ReaderShortcut previous, ReaderShortcut next) {
                string error = configure(enabled, hold, previous, next);
                report(error);
                if (error == null) {
                    prefs.HoldReading = enabled;
                    prefs.HoldShortcut = hold;
                    prefs.PreviousShortcut = previous;
                    prefs.NextShortcut = next;
                    changed();
                }
                toggle.IsChecked = prefs.HoldReading;
            };
            RoutedEventHandler changeMode = delegate {
                bool enabled = toggle.IsChecked == true;
                if (enabled != prefs.HoldReading)
                    save(enabled, prefs.HoldShortcut, prefs.PreviousShortcut, prefs.NextShortcut);
            };
            toggle.Checked += changeMode;
            toggle.Unchecked += changeMode;

            AddShortcutRow(owner, page, "HoldKey", ReaderText.Get("按住显示", "Hold to show"),
                () => prefs.HoldShortcut, value => save(prefs.HoldReading, value, prefs.PreviousShortcut, prefs.NextShortcut), report);
            AddShortcutRow(owner, page, "PreviousPageKey", ReaderText.Get("上一页", "Previous page"),
                () => prefs.PreviousShortcut, value => save(prefs.HoldReading, prefs.HoldShortcut, value, prefs.NextShortcut), report);
            AddShortcutRow(owner, page, "NextPageKey", ReaderText.Get("下一页", "Next page"),
                () => prefs.NextShortcut, value => save(prefs.HoldReading, prefs.HoldShortcut, prefs.PreviousShortcut, value), report);

            var hint = Label(ReaderText.Get("点击键位，直接按下新组合。Esc 取消。按住阅读时，翻页键和滚轮在屏幕任意位置都能用。双击托盘图标可返回设置。",
                "Click a binding and press your new shortcut. Esc cancels. While holding the reader open, page keys and the wheel work anywhere. Double-click the tray icon to return to settings."),
                11, "PanelMuted");
            hint.Margin = new Thickness(0, 4, 0, 2);
            hint.TextWrapping = TextWrapping.Wrap;
            owner.Children.Add(hint);
            owner.Children.Add(status);
        }

        private static void AddShortcutRow(Panel owner, FrameworkElement page, string id, string name,
            Func<ReaderShortcut> current, Action<ReaderShortcut> save, Action<string> report)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            var label = Label(name, 12, "PanelInk");
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Width = 85;
            DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(label);
            var button = new ShortcutButton(current, save, report) { Style = (Style)page.FindResource("PanelButton") };
            AutomationProperties.SetName(button, name);
            AutomationProperties.SetAutomationId(button, id);
            row.Children.Add(button);
            owner.Children.Add(row);
        }

        private sealed class ShortcutButton : Button
        {
            private readonly Func<ReaderShortcut> current;
            private readonly Action<ReaderShortcut> save;
            private readonly Action<string> report;
            private ReaderShortcut? pending;
            private Window host;
            internal bool Recording { get; private set; }

            internal ShortcutButton(Func<ReaderShortcut> current, Action<ReaderShortcut> save, Action<string> report)
            {
                this.current = current;
                this.save = save;
                this.report = report;
                Content = current().ToString();
                Unloaded += delegate { StopRecording(); };
            }

            protected override void OnClick()
            {
                base.OnClick();
                if (Recording) { StopRecording(); return; }
                Focus();
                Recording = true;
                host = Window.GetWindow(this);
                if (host != null) host.Deactivated += LostWindow;
                Content = ReaderText.Get("请按快捷键…", "Press shortcut…");
                report(null);
            }

            protected override void OnPreviewKeyDown(KeyEventArgs e)
            {
                if (!Recording) { base.OnPreviewKeyDown(e); return; }
                e.Handled = true;
                var shortcut = ReaderShortcut.FromEvent(e);
                if (shortcut.Key == 0x1B) { StopRecording(); return; }
                if (ReaderShortcut.IsModifier(shortcut.Key) || pending.HasValue) return;
                pending = shortcut;
            }

            protected override void OnPreviewKeyUp(KeyEventArgs e)
            {
                if (!Recording) { base.OnPreviewKeyUp(e); return; }
                e.Handled = true;
                if (!pending.HasValue || ReaderShortcut.FromEvent(e).Key != pending.Value.Key) return;
                save(pending.Value);
                StopRecording();
            }

            protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
            {
                base.OnLostKeyboardFocus(e);
                StopRecording();
            }

            private void LostWindow(object sender, EventArgs e) { StopRecording(); }

            internal void Reject()
            {
                StopRecording();
                report(ReaderText.Get("这个组合已用于隐藏或唤回浮页。", "This shortcut already hides or restores FloatLeaf."));
            }

            private void StopRecording()
            {
                if (!Recording) return;
                Recording = false;
                pending = null;
                if (host != null) { host.Deactivated -= LostWindow; host = null; }
                Content = current().ToString();
            }
        }
    }
}
