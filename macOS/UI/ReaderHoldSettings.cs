using System.Runtime.InteropServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace FloatLeaf;

public sealed partial class ReaderWindow
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void ShortcutCaptured(int key, int modifiers);
    [DllImport("FloatLeafReader")] static extern int fl_begin_shortcut_capture(nint window, ShortcutCaptured callback);
    [DllImport("FloatLeafReader")] static extern void fl_end_shortcut_capture();

    ShortcutCaptured? shortcutCapture;
    Action? restoreShortcutButton;

    void ResetShortcutRecorder()
    {
        if (shortcutCapture == null) return;
        fl_end_shortcut_capture();
        shortcutCapture = null;
        restoreShortcutButton?.Invoke();
        restoreShortcutButton = null;
    }

    void AddHoldSettings(StackPanel rows)
    {
        var enabled = new CheckBox {
            Content = L("按住快捷键阅读", "Hold a shortcut to read"),
            Foreground = ink, IsChecked = prefs.Shortcuts.Enabled, Margin = new(0, 5, 0, 0)
        };
        AutomationProperties.SetAutomationId(enabled, "HoldReading");
        rows.Children.Add(enabled);
        rows.Children.Add(Label(L("按住显示键时按 Esc 可退出。书窗隐藏时，右键点程序坞里的浮页图标，选「退出按住阅读」。",
            "Press Esc while holding the show shortcut to return to normal reading. When the book is hidden, right-click FloatLeaf in the Dock and choose Exit hold-to-read."), 12));
        var status = Label("", 12);
        AutomationProperties.SetAutomationId(status, "HoldStatus");
        status.IsVisible = false;
        void Report(string? message) { status.Text = message; status.IsVisible = !string.IsNullOrEmpty(message); }

        RadioButton Mode(string title, bool single)
        {
            var radio = new RadioButton {
                Content = title, GroupName = "HoldMode", Foreground = ink,
                IsChecked = prefs.Shortcuts.SingleMode == single, VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetAutomationId(radio, single ? "HoldModeSingle" : "HoldModeCombo");
            return radio;
        }
        var combo = Mode(L("组合键", "Combination"), false);
        var single = Mode(L("单键", "Single key"), true);
        bool restoring = false;
        bool Apply(MacReaderShortcuts candidate, bool? editedMode = null)
        {
            var checkedMode = editedMode is bool mode ? candidate with { SingleMode = mode } : candidate;
            string? error = checkedMode.Validate(prefs.Page.English);
            if (error == null && candidate.Enabled && checkedMode.SingleMode == candidate.SingleMode)
                error = CheckHoldShortcut(candidate);
            Report(error);
            if (error != null) return false;
            bool enabledChanged = prefs.Shortcuts.Enabled != candidate.Enabled;
            prefs.Shortcuts = candidate;
            if (enabledChanged) SetMenus();
            PreferencesChanged();
            return true;
        }
        void RestoreMode()
        {
            restoring = true;
            enabled.IsChecked = prefs.Shortcuts.Enabled;
            combo.IsChecked = !prefs.Shortcuts.SingleMode;
            single.IsChecked = prefs.Shortcuts.SingleMode;
            restoring = false;
        }
        enabled.IsCheckedChanged += (_, _) => {
            if (!restoring && !Apply(prefs.Shortcuts with { Enabled = enabled.IsChecked == true })) RestoreMode();
        };
        void Select(bool selected) {
            if (!restoring && prefs.Shortcuts.SingleMode != selected &&
                !Apply(prefs.Shortcuts with { SingleMode = selected })) RestoreMode();
        }
        combo.IsCheckedChanged += (_, _) => { if (combo.IsChecked == true) Select(false); };
        single.IsCheckedChanged += (_, _) => { if (single.IsChecked == true) Select(true); };

        void Binding(Control caption, string name, string id, Func<MacShortcut> current, Action<MacShortcut> assign)
        {
            var button = Row(current().ToString(), null, true);
            button.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetName(button, name);
            AutomationProperties.SetAutomationId(button, id);
            var text = (TextBlock)button.Content!;
            var row = new DockPanel();
            DockPanel.SetDock(button, Dock.Right);
            caption.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(button); row.Children.Add(caption);
            rows.Children.Add(row);

            ShortcutCaptured? ownCapture = null;
            void Cancel() {
                if (ownCapture != null && shortcutCapture == ownCapture) ResetShortcutRecorder();
            }
            button.LostFocus += (_, _) => Cancel();
            button.DetachedFromVisualTree += (_, _) => Cancel();
            button.Click += (_, _) => {
                bool wasRecording = ownCapture != null && shortcutCapture == ownCapture;
                ResetShortcutRecorder();
                if (wasRecording) return;
                button.Focus();
                Report(null);
                text.Text = L("请按快捷键…", "Press shortcut…");
                EventHandler deactivate = (_, _) => Cancel();
                Deactivated += deactivate;
                restoreShortcutButton = () => { Deactivated -= deactivate; ownCapture = null; text.Text = current().ToString(); };
                shortcutCapture = ownCapture = (key, modifiers) => {
                    if (ownCapture == null || shortcutCapture != ownCapture) return;
                    ResetShortcutRecorder();
                    if (key == -2) Report(L("⌘⌥R 用于唤回浮页。", "⌘⌥R restores FloatLeaf."));
                    if (key < 0) return;
                    assign(new(key, modifiers));
                    text.Text = current().ToString();
                };
                if (nativeWindow == 0 || fl_begin_shortcut_capture(nativeWindow, shortcutCapture) != 0) {
                    ResetShortcutRecorder();
                    Report(L("未能录入快捷键，请再点一次。", "Click the binding to try recording again."));
                }
            };
        }

        Binding(combo, L("按住显示（组合键）", "Hold to show (combination)"), "HoldKey",
            () => prefs.Shortcuts.Combo, value => Apply(prefs.Shortcuts with { Combo = value }, false));
        Binding(single, L("按住显示（单键）", "Hold to show (single key)"), "SingleHoldKey",
            () => prefs.Shortcuts.Single, value => Apply(prefs.Shortcuts with { Single = value }, true));
        string previous = L("上一页", "Previous page"), next = L("下一页", "Next page");
        Binding(Label(previous), previous, "PreviousPageKey", () => prefs.Shortcuts.Previous,
            value => Apply(prefs.Shortcuts with { Previous = value }));
        Binding(Label(next), next, "NextPageKey", () => prefs.Shortcuts.Next,
            value => Apply(prefs.Shortcuts with { Next = value }));
        rows.Children.Add(Label(L("点击键位后按下新键，Esc 取消。", "Click a binding and press the new shortcut. Esc cancels."), 12));
        rows.Children.Add(status);
    }
}
