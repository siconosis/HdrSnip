using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HdrSnip
{
    /// <summary>Changes apply and are saved at once; there is no OK button.</summary>
    class SettingsWindow : Window
    {
        public static readonly string[] Pages = { "General", "Hotkeys", "Saving", "After a snip", "HDR" };
        readonly Settings settings;
        readonly Action applied;                       // re-register hotkeys, update the tray
        readonly Func<bool, string> hotkeys;           // suspend or resume; returns the names that failed
        readonly ContentControl body = new ContentControl();
        StackPanel page;
        int current;

        public SettingsWindow(Settings settings, Action applied, Func<bool, string> hotkeys)
        {
            this.settings = settings; this.applied = applied; this.hotkeys = hotkeys;
            Title = "HdrSnip settings";
            Width = 720; Height = 520; MinWidth = 640; MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Closed += delegate { hotkeys(false); };
            Build();
        }

        internal void Build()
        {
            Theme.Style(this);
            var nav = new StackPanel { Margin = new Thickness(12, 16, 12, 12), Width = 150 };
            for (int i = 0; i < Pages.Length; i++)
            {
                int n = i;
                var item = new RadioButton { Content = Pages[i], IsChecked = i == current, GroupName = "nav", Margin = new Thickness(0, 0, 0, 4) };
                item.Checked += delegate { ShowPage(n); };
                nav.Children.Add(item);
            }
            var dock = new DockPanel();
            var side = new Border { Background = Theme.Panel, Child = nav };
            DockPanel.SetDock(side, Dock.Left);
            dock.Children.Add(side);
            var old = body.Parent as ScrollViewer;
            if (old != null) old.Content = null;
            dock.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(24, 16, 24, 16) });
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero) { int dark = Theme.Dark ? 1 : 0; Native.DwmSetWindowAttribute(handle, 20, ref dark, 4); }
            Content = dock;
            ShowPage(current);
        }

        void Changed() { Actions.Try(this, settings.Save); applied(); }

        internal void ShowPage(int n)
        {
            current = n;
            page = new StackPanel();
            body.Content = page;
            Heading(Pages[n]);
            if (n == 0) General();
            else if (n == 1) Hotkeys();
            else if (n == 2) Saving();
            else if (n == 3) After();
            else Hdr();
        }

        // ---------- building blocks ----------

        void Heading(string text) { page.Children.Add(new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) }); }

        TextBlock Note(string text)
        {
            var t = new TextBlock { Text = text, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 12) };
            page.Children.Add(t);
            return t;
        }

        void Label(string text) { page.Children.Add(new TextBlock { Text = text, Margin = new Thickness(0, 6, 0, 6) }); }

        void Switch(string text, bool value, Action<bool> set)
        {
            var c = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 6, 0, 8) };
            c.Click += delegate { set(c.IsChecked == true); Changed(); };
            page.Children.Add(c);
        }

        void Choice(string group, string[] names, int selected, Action<int> set, bool vertical = false)
        {
            var row = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            for (int i = 0; i < names.Length; i++)
            {
                int n = i;
                var r = new RadioButton { Content = names[i], IsChecked = i == selected, GroupName = group, Margin = new Thickness(0, 0, 6, 4) };
                r.Checked += delegate { set(n); };
                row.Children.Add(r);
            }
            page.Children.Add(row);
        }

        Button Command(string text, Action run)
        {
            var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 8, 10) };
            b.Click += delegate { run(); };
            return b;
        }

        // ---------- pages ----------

        void General()
        {
            Switch("Start with Windows", Startup.Enabled, v => Actions.Try(this, delegate { Startup.Enabled = v; }));
            Switch("Play a sound when a snip is taken", settings.Sound, v => settings.Sound = v);
            Switch("Animations", settings.Animations, v => settings.Animations = v);
            Label("Theme");
            string[] themes = { "System", "Dark", "Light" };
            Choice("theme", themes, Array.IndexOf(themes, settings.Theme), n =>
            {
                settings.Theme = themes[n];
                Theme.Apply(settings.Theme);
                Changed();
                Dispatcher.BeginInvoke(new Action(Build));
            });
        }

        void Hotkeys()
        {
            Note("Click a box, then press the keys. Backspace clears it, Esc keeps the old one. Letters need Ctrl, Alt or Win.");
            var status = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(255, 140, 60)), TextWrapping = TextWrapping.Wrap };
            for (int i = 0; i < Settings.HotkeyActions.Length; i++)
            {
                int n = i;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var box = new TextBox { Width = 220, IsReadOnly = true, Text = Shown(settings.Hotkeys[n]), Cursor = Cursors.Hand };
                DockPanel.SetDock(box, Dock.Right);
                row.Children.Add(box);
                row.Children.Add(new TextBlock { Text = Settings.HotkeyActions[n], VerticalAlignment = VerticalAlignment.Center });
                box.GotKeyboardFocus += delegate { hotkeys(true); box.Text = "Press keys…"; };
                box.LostKeyboardFocus += delegate { box.Text = Shown(settings.Hotkeys[n]); status.Text = Failed(hotkeys(false)); };
                KeyEventHandler take = (s, e) =>
                {
                    e.Handled = true;
                    var key = e.Key == Key.System ? e.SystemKey : e.Key;
                    // Print Screen only reports when released.
                    if (e.IsUp != (key == Key.Snapshot)) return;
                    if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return;
                    var h = new Hotkey { Mods = Keyboard.Modifiers, Key = key };
                    if (key == Key.Escape && h.Mods == 0) { Keyboard.ClearFocus(); return; }
                    if (key == Key.Back && h.Mods == 0) h = new Hotkey();
                    if (!h.IsAllowed) { status.Text = "Add Ctrl, Alt or Win to that key."; return; }
                    for (int j = 0; j < settings.Hotkeys.Length; j++) if (j != n && !h.IsEmpty && settings.Hotkeys[j].ToString() == h.ToString()) settings.Hotkeys[j] = new Hotkey();
                    settings.Hotkeys[n] = h;
                    Actions.Try(this, settings.Save);
                    Keyboard.ClearFocus();
                    ShowPage(1);
                };
                box.PreviewKeyDown += take;
                box.PreviewKeyUp += take;
                page.Children.Add(row);
            }
            page.Children.Add(status);
            status.Text = Failed(hotkeys(false));
            applied();
        }

        static string Shown(Hotkey h) { return h.IsEmpty ? "Not set" : h.ToString(); }
        static string Failed(string names) { return names == "" ? "" : "Already used by another app: " + names; }

        void Saving()
        {
            Switch("Save every snip to a file automatically", settings.AutoSave, v => settings.AutoSave = v);
            Label("Folder");
            var folder = new TextBox { Text = settings.Folder, IsReadOnly = true, Margin = new Thickness(0, 0, 0, 8) };
            page.Children.Add(folder);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(Command("Choose folder…", delegate
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = settings.Folder })
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) { settings.Folder = d.SelectedPath; folder.Text = settings.Folder; Changed(); }
            }));
            buttons.Children.Add(Command("Open folder", delegate { Actions.Try(this, delegate { Directory.CreateDirectory(settings.Folder); Process.Start("explorer.exe", "\"" + settings.Folder + "\""); }); }));
            page.Children.Add(buttons);
            Label("File name (text in {braces} is the date and time)");
            var pattern = new TextBox { Text = settings.Pattern };
            page.Children.Add(pattern);
            var example = Note("");
            Action show = delegate { example.Text = "Example: " + Output.FileName(pattern.Text, DateTime.Now) + "." + settings.Format; };
            pattern.TextChanged += delegate { if (pattern.Text.Trim() != "") { settings.Pattern = pattern.Text; Changed(); } show(); };
            show();
            Label("Format");
            Choice("format", new[] { "PNG (exact)", "JPG (smaller)" }, settings.Format == "jpg" ? 1 : 0, n => { settings.Format = n == 1 ? "jpg" : "png"; Changed(); show(); });
        }

        void After()
        {
            Label("When you select an area");
            Choice("after", new[] { "Show the tools on screen", "Capture at once and show a preview", "Capture at once and open the markup window", "Capture at once and only copy" },
                (int)settings.After, n => { settings.After = (AfterSnip)n; Changed(); }, true);
            Note("Full screen and repeat-last hotkeys always capture at once. With \"Show the tools\" selected, they show the preview.");
        }

        void Hdr()
        {
            Label("Very bright HDR highlights");
            Choice("clip", new[] { "Keep color, ease toward white", "Cut off at white" }, settings.ClipHighlights ? 1 : 0,
                n => { settings.ClipHighlights = n == 1; ToneMapper.ClipHighlights = settings.ClipHighlights; Changed(); }, true);
            Note("Normal (non-HDR) content is converted exactly with either choice.");
            var result = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 6, 0, 0) };
            var test = Command("Run color test", delegate { });
            test.Click += delegate
            {
                result.Text = "Testing…";
                Actions.Try(this, delegate
                {
                    var log = new StringBuilder();
                    bool ok = SelfTest.ColorTest(log, 1);
                    result.Text = (ok ? "Passed: captured colors match.\n\n" : "Failed: some colors differ.\n\n") + log;
                });
            };
            Note("The color test shows patches on every monitor for about two seconds, captures them and compares.");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(test);
            row.Children.Add(Command("System check…", delegate
            {
                Actions.Try(this, delegate { new CheckWindow(Precheck.Run(settings, hotkeys(false))) { Owner = this }.Show(); });
            }));
            page.Children.Add(row);
            page.Children.Add(result);
        }
    }
}
