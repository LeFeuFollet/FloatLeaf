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
            var exitHint = Label(ReaderText.Get("按住显示键时按 Esc，回到普通阅读。也可以右键托盘里的浮页图标，选「退出按住阅读」。",
                "Press Esc while holding the book open to return to normal reading. You can also right-click the tray icon and choose Exit hold-to-read."), 11, "PanelMuted");
            exitHint.TextWrapping = TextWrapping.Wrap;
            owner.Children.Add(exitHint);

            var status = Label("", 11, "PanelInk");
            status.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(status, "HoldStatus");
            Action<string> report = delegate(string message) {
                status.Text = message ?? "";
                status.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
            };
            report(registrationError);

            Func<bool, ReaderShortcut, ReaderShortcut, ReaderShortcut, bool> valid = delegate(bool enabled,
                ReaderShortcut hold, ReaderShortcut previous, ReaderShortcut next) {
                string error = configure(enabled, hold, previous, next);
                report(error);
                return error == null;
            };
            RoutedEventHandler toggleReading = delegate {
                bool enabled = toggle.IsChecked == true;
                if (enabled == prefs.HoldReading) return;
                if (valid(enabled, prefs.HoldShortcut, prefs.PreviousShortcut, prefs.NextShortcut)) {
                    prefs.HoldReading = enabled;
                    changed();
                } else toggle.IsChecked = prefs.HoldReading;
            };
            toggle.Checked += toggleReading;
            toggle.Unchecked += toggleReading;

            var comboMode = HoldModeChoice(false, !prefs.SingleHold);
            var singleMode = HoldModeChoice(true, prefs.SingleHold);
            Action<bool> selectMode = delegate(bool single) {
                if (single == prefs.SingleHold) return;
                var hold = single ? prefs.SingleShortcut : prefs.ComboShortcut;
                if (valid(prefs.HoldReading, hold, prefs.PreviousShortcut, prefs.NextShortcut)) {
                    prefs.SingleHold = single;
                    changed();
                } else {
                    (prefs.SingleHold ? singleMode : comboMode).IsChecked = true;
                }
            };
            comboMode.Checked += delegate { selectMode(false); };
            singleMode.Checked += delegate { selectMode(true); };

            Action<bool, ReaderShortcut> setHold = delegate(bool single, ReaderShortcut value) {
                if (single && value.Modifiers != 0) {
                    report(ReaderText.Get("单键只需按一个键。", "Press one key without modifiers for single-key mode."));
                    return;
                }
                if (!single && value.Modifiers == 0) {
                    report(ReaderText.Get("组合键需搭配 Ctrl、Alt 或 Shift。", "Include Ctrl, Alt or Shift in the key combination."));
                    return;
                }
                if (!valid(prefs.HoldReading && prefs.SingleHold == single, value, prefs.PreviousShortcut, prefs.NextShortcut)) return;
                if (single) prefs.SingleShortcut = value;
                else prefs.ComboShortcut = value;
                changed();
            };
            AddShortcutRow(owner, page, "HoldKey", ReaderText.Get("按住显示（组合键）", "Hold to show (key combination)"),
                () => prefs.ComboShortcut, value => setHold(false, value), report, comboMode);
            AddShortcutRow(owner, page, "SingleHoldKey", ReaderText.Get("按住显示（单键）", "Hold to show (single key)"),
                () => prefs.SingleShortcut, value => setHold(true, value), report, singleMode);

            Action<bool, ReaderShortcut> setPage = delegate(bool previous, ReaderShortcut value) {
                var prev = previous ? value : prefs.PreviousShortcut;
                var next = previous ? prefs.NextShortcut : value;
                if (!valid(prefs.HoldReading, prefs.HoldShortcut, prev, next)) return;
                prefs.PreviousShortcut = prev;
                prefs.NextShortcut = next;
                changed();
            };
            AddShortcutRow(owner, page, "PreviousPageKey", ReaderText.Get("上一页", "Previous page"),
                () => prefs.PreviousShortcut, value => setPage(true, value), report);
            AddShortcutRow(owner, page, "NextPageKey", ReaderText.Get("下一页", "Next page"),
                () => prefs.NextShortcut, value => setPage(false, value), report);

            var hint = Label(ReaderText.Get("点击键位后按下新键，Esc 取消录入。按住阅读时，鼠标停在屏幕任意位置都能翻页。",
                "Click a binding and press the new shortcut. Esc cancels recording. While holding the book open, you can turn pages with the pointer anywhere."),
                11, "PanelMuted");
            hint.Margin = new Thickness(0, 4, 0, 2);
            hint.TextWrapping = TextWrapping.Wrap;
            owner.Children.Add(hint);
            owner.Children.Add(status);
        }

        private static RadioButton HoldModeChoice(bool single, bool selected)
        {
            string caption = single ? ReaderText.Get("单键", "Single key") : ReaderText.Get("组合键", "Key combo");
            var choice = new RadioButton { Content = caption, IsChecked = selected, GroupName = "HoldKeyMode", Margin = new Thickness(0) };
            choice.SetResourceReference(FrameworkElement.StyleProperty, "PanelChoice");
            AutomationProperties.SetName(choice, caption);
            AutomationProperties.SetAutomationId(choice, single ? "HoldModeSingle" : "HoldModeCombo");
            return choice;
        }

        private static void AddShortcutRow(Panel owner, FrameworkElement page, string id, string name,
            Func<ReaderShortcut> current, Action<ReaderShortcut> save, Action<string> report, FrameworkElement choice = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            var label = choice ?? Label(name, 12, "PanelInk");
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
