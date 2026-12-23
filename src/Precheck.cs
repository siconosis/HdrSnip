using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace HdrSnip
{
    enum CheckLevel { Good, Info, Warn }

    class CheckItem
    {
        public CheckLevel Level;
        public string Title, Detail, Link;       // Link: a Windows settings page that helps
    }

    class MonitorFacts
    {
        public string Name;
        public bool Hdr, Captured = true;
        public bool? Supported;                  // null: Windows did not say
        public double WhiteNits;
        public string Problem;
    }

    /// <summary>Looks at the PC and says, in plain words, what will work.</summary>
    static class Precheck
    {
        public static CheckItem Monitor(MonitorFacts m)
        {
            string name = string.IsNullOrEmpty(m.Name) ? "Monitor" : m.Name;
            if (!m.Captured) return Item(CheckLevel.Warn, name + ": capture problem", m.Problem ?? "This monitor could not be captured.", "ms-settings:display");
            if (m.Problem != null) return Item(CheckLevel.Warn, name + ": colors may be off", m.Problem, "ms-settings:display");
            if (m.Hdr) return Item(CheckLevel.Good, name + ": HDR is on", "Color correction is active (SDR brightness " + m.WhiteNits.ToString("0") + " nits).", null);
            if (m.Supported == true) return Item(CheckLevel.Good, name + ": HDR is off", "Snips work normally. If you turn HDR on later, correction starts automatically.", null);
            if (m.Supported == false) return Item(CheckLevel.Good, name + ": standard (non-HDR) screen", "No correction is needed. Snips work normally.", null);
            return Item(CheckLevel.Warn, name + ": HDR state unknown", "Windows did not report it. Run the color test under Settings > HDR.", "ms-settings:display");
        }

        static CheckItem Item(CheckLevel level, string title, string detail, string link)
        {
            return new CheckItem { Level = level, Title = title, Detail = detail, Link = link };
        }

        public static CheckItem PrintScreen(bool opensSnippingTool, bool usedByUs)
        {
            if (!opensSnippingTool) return null;
            return Item(usedByUs ? CheckLevel.Warn : CheckLevel.Info, "Print Screen opens Snipping Tool",
                usedByUs ? "Turn that Windows option off so your Print Screen hotkey reaches HdrSnip."
                         : "Fine as it is. To use Print Screen for HdrSnip, turn that Windows option off first.", "ms-settings:easeofaccess-keyboard");
        }

        public static CheckItem Hotkey(string region, string failed)
        {
            if (failed != "") return Item(CheckLevel.Warn, "Hotkey already in use", failed + " belongs to another app. Pick another under Settings > Hotkeys.", null);
            if (region == "") return Item(CheckLevel.Info, "No region hotkey", "Click the tray icon to snip, or set one under Settings > Hotkeys.", null);
            return Item(CheckLevel.Good, "Hotkey ready", "Press " + region + " to snip a region.", null);
        }

        static CheckItem SaveFolder(Settings s)
        {
            if (!s.AutoSave) return Item(CheckLevel.Info, "Automatic saving is off", "Snips are copied to the clipboard only.", null);
            try
            {
                Directory.CreateDirectory(s.Folder);
                string probe = Path.Combine(s.Folder, Path.GetRandomFileName());
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return Item(CheckLevel.Good, "Save folder ready", s.Folder, null);
            }
            catch (Exception ex) { return Item(CheckLevel.Warn, "Cannot write to the save folder", ex.Message, null); }
        }

        static List<CheckItem> Monitors()
        {
            var list = new List<CheckItem>();
            try
            {
                var colors = DisplayInfo.Read();
                var shots = ScreenCapture.CaptureAll();
                foreach (var shot in shots)
                {
                    ColorState c;
                    colors.TryGetValue(shot.Device, out c);
                    var m = new MonitorFacts { Name = c != null && !string.IsNullOrEmpty(c.Name) ? c.Name : shot.Device.TrimStart('\\', '.'), Problem = shot.Warning };
                    if (c != null) { m.Hdr = c.Hdr; m.Supported = c.HdrSupported; }
                    m.WhiteNits = shot.WhiteNits;
                    list.Add(Monitor(m));
                    shot.Dispose();                 // only the facts are kept, never the picture
                }
            }
            catch (Exception ex) { list.Add(Monitor(new MonitorFacts { Name = "Screen", Captured = false, Problem = ex.Message })); }
            return list;
        }

        public static List<CheckItem> Run(Settings s, string failedHotkeys)
        {
            var list = Monitors();
            list.Add(Hotkey(s.Hotkeys[0].ToString(), failedHotkeys));
            bool ours = false;
            foreach (var h in s.Hotkeys) ours |= h.Key == System.Windows.Input.Key.Snapshot;
            bool opens;
            using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard"))
            {
                object v = k == null ? null : k.GetValue("PrintScreenKeyForSnippingEnabled");
                opens = v == null || Convert.ToInt32(v) != 0;          // Windows 11 turns it on by default
            }
            var print = PrintScreen(opens, ours);
            if (print != null) list.Add(print);
            list.Add(SaveFolder(s));
            return list;
        }
    }

    class CheckWindow : Window
    {
        public CheckWindow(List<CheckItem> items)
        {
            Theme.Style(this);
            Title = "HdrSnip system check";
            Width = 560; SizeToContent = SizeToContent.Height; MaxHeight = SystemParameters.WorkArea.Height * 0.9;
            ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;

            bool warn = items.Exists(i => i.Level == CheckLevel.Warn);
            var stack = new StackPanel { Margin = new Thickness(24, 18, 24, 18) };
            stack.Children.Add(new TextBlock { Text = warn ? "Almost ready" : "You're ready to snip", FontSize = 22, FontWeight = FontWeights.SemiBold });
            stack.Children.Add(new TextBlock { Text = warn ? "HdrSnip is running. Check the items marked in orange." : "HdrSnip is running in the system tray.",
                Foreground = Theme.Muted, Margin = new Thickness(0, 2, 0, 14), TextWrapping = TextWrapping.Wrap });
            foreach (var item in items) stack.Children.Add(Card(item));

            var done = new Button { Content = "Done", Background = Theme.Accent, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 90, Margin = new Thickness(0, 8, 0, 0), IsDefault = true, IsCancel = true };
            done.Click += delegate { Close(); };
            stack.Children.Add(done);
            Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        FrameworkElement Card(CheckItem item)
        {
            var color = item.Level == CheckLevel.Good ? Color.FromRgb(52, 199, 89) : item.Level == CheckLevel.Warn ? Color.FromRgb(255, 149, 0) : Color.FromRgb(47, 124, 246);
            var dock = new DockPanel();
            var mark = new TextBlock { Text = item.Level == CheckLevel.Good ? "✓" : item.Level == CheckLevel.Warn ? "!" : "i", Foreground = new SolidColorBrush(color),
                FontSize = 18, FontWeight = FontWeights.Bold, Width = 26, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(mark, Dock.Left);
            dock.Children.Add(mark);
            if (item.Link != null)
            {
                var open = new Button { Content = "Open settings", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                string link = item.Link;
                open.Click += delegate { Actions.Try(this, delegate { Process.Start(link); }); };
                DockPanel.SetDock(open, Dock.Right);
                dock.Children.Add(open);
            }
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = item.Detail, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap });
            dock.Children.Add(text);
            return new Border { Background = Theme.Panel, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8), Child = dock };
        }
    }
}
