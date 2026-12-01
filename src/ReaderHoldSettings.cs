using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace FloatLeaf
{
    internal static partial class ReaderPanels
    {
        private static void AddHoldSettings(Panel owner, FrameworkElement page, ReaderStore prefs, Action changed,
            Func<bool, int, int, string> configure, string registrationError)
        {
            int key = prefs.HoldKey, modifiers = prefs.HoldModifiers;
            bool requestedEnabled = prefs.HoldReading;
            string caption = ReaderText.Get("按住快捷键阅读", "Hold a shortcut to read");
            var toggle = new CheckBox { Content = caption, IsChecked = prefs.HoldReading, Height = 29 };
            toggle.SetResourceReference(FrameworkElement.StyleProperty, "PanelSwitch");
            AutomationProperties.SetName(toggle, caption);
            AutomationProperties.SetAutomationId(toggle, "HoldReading");
            owner.Children.Add(toggle);

            var row = new WrapPanel();
            var modifiersButton = ActionButton(page, "", "HoldModifiers");
            var keyButton = ActionButton(page, "", "HoldKey");
            var apply = ActionButton(page, ReaderText.Get("应用", "Apply"), "ApplyHoldKey");
            row.Children.Add(modifiersButton);
            row.Children.Add(keyButton);
            row.Children.Add(apply);
            owner.Children.Add(row);

            var hint = Label(ReaderText.Get("按住显示，松开隐藏。在屏幕任意位置滚轮翻页。双击托盘里的浮页图标返回设置。",
                "Hold to show, release to hide. Use the wheel anywhere to turn pages. Double-click the tray icon to return to settings."),
                11, "PanelMuted");
            hint.TextWrapping = TextWrapping.Wrap;
            owner.Children.Add(hint);
            var status = Label("", 11, "PanelInk");
            status.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(status, "HoldStatus");
            owner.Children.Add(status);

            Action refresh = delegate {
                string modifierName = modifiers == 0 ? ReaderText.Get("单键", "Single key") : HoldModifierName(modifiers);
                modifiersButton.Content = modifierName + " ▾";
                keyButton.Content = HoldKeyName(key) + " ▾";
                AutomationProperties.SetName(modifiersButton, ReaderText.Get("组合键", "Modifiers") + " · " + modifierName);
                AutomationProperties.SetName(keyButton, ReaderText.Get("主键", "Key") + " · " + HoldKeyName(key));
                bool pending = key != prefs.HoldKey || modifiers != prefs.HoldModifiers;
                apply.Visibility = pending || registrationError != null ? Visibility.Visible : Visibility.Collapsed;
                status.Text = registrationError ?? "";
                if (pending && prefs.HoldReading) {
                    if (status.Text.Length > 0) status.Text += "  ";
                    status.Text += ReaderText.Get("已设置  ", "Saved  ") + FormatHoldShortcut(prefs.HoldKey, prefs.HoldModifiers);
                }
                status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            };
            Action<bool> save = delegate(bool enable) {
                requestedEnabled = enable;
                registrationError = configure(enable, key, modifiers);
                if (registrationError == null) {
                    prefs.HoldReading = enable;
                    prefs.HoldKey = key;
                    prefs.HoldModifiers = modifiers;
                    changed();
                }
                toggle.IsChecked = prefs.HoldReading;
                refresh();
            };
            toggle.Checked += delegate { if (!prefs.HoldReading) save(true); };
            toggle.Unchecked += delegate { if (prefs.HoldReading) save(false); };
            apply.Click += delegate { save(requestedEnabled); };

            modifiersButton.Click += delegate {
                var menu = Dropdown(page, modifiersButton);
                foreach (int mask in new[] { 0, 2, 1, 4, 3, 6, 5, 7 }) {
                    int value = mask;
                    string name = value == 0 ? ReaderText.Get("单键", "Single key") : HoldModifierName(value);
                    var item = MenuEntry(page, name, "HoldMods_" + value);
                    item.IsChecked = value == modifiers;
                    item.Click += delegate { modifiers = value; refresh(); };
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
            };
            keyButton.Click += delegate {
                var menu = Dropdown(page, keyButton);
                Action<ItemsControl, int> add = delegate(ItemsControl parent, int value) {
                    var item = MenuEntry(page, HoldKeyName(value), "HoldVK_" + value);
                    item.IsChecked = value == key;
                    item.Click += delegate { key = value; refresh(); };
                    parent.Items.Add(item);
                };
                Action<string, int, int> group = delegate(string name, int start, int end) {
                    var submenu = MenuEntry(page, name, "HoldKeys_" + start);
                    for (int value = start; value <= end; value++) add(submenu, value);
                    menu.Items.Add(submenu);
                };
                add(menu, 0x20);
                group("F1 – F11", 0x70, 0x7a);
                group("F13 – F24", 0x7c, 0x87);
                group("A – M", 0x41, 0x4d);
                group("N – Z", 0x4e, 0x5a);
                group("0 – 9", 0x30, 0x39);
                menu.IsOpen = true;
            };
            refresh();
        }

        internal static string FormatHoldShortcut(int key, int modifiers)
        {
            return (modifiers == 0 ? "" : HoldModifierName(modifiers) + "+") + HoldKeyName(key);
        }

        private static string HoldModifierName(int modifiers)
        {
            var names = new List<string>(3);
            if ((modifiers & 2) != 0) names.Add("Ctrl");
            if ((modifiers & 1) != 0) names.Add("Alt");
            if ((modifiers & 4) != 0) names.Add("Shift");
            return string.Join("+", names);
        }

        private static string HoldKeyName(int key)
        {
            if (key == 0x20) return ReaderText.Get("空格", "Space");
            if (key >= 0x30 && key <= 0x39) return ((char)key).ToString();
            return KeyInterop.KeyFromVirtualKey(key).ToString();
        }
    }
}
