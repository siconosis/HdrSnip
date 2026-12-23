using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace HdrSnip
{
    // Drives the tools on a made-up picture and draws the windows off screen; never reads the real screen.
    static partial class SelfTest
    {
        static BitmapSource Sample(int w, int h)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, w, 60));
                for (int y = 90; y < h - 30; y += 45)
                    dc.DrawText(new FormattedText("Sample line " + y + "  secret-" + y * 37, System.Globalization.CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 24, Brushes.Black, 1.0), new Point(30, y));
            }
            var t = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            t.Render(v);
            var b = new WriteableBitmap(new FormatConvertedBitmap(t, PixelFormats.Bgr32, null, 0));
            b.Freeze();
            return b;
        }

        static byte[] Pixels(BitmapSource b)
        {
            var px = new byte[b.PixelWidth * b.PixelHeight * 4];
            new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0).CopyPixels(px, b.PixelWidth * 4, 0);
            for (int i = 3; i < px.Length; i += 4) px[i] = 255;
            return px;
        }

        static Color At(BitmapSource b, int x, int y)
        {
            var px = Pixels(new CroppedBitmap(b, new Int32Rect(x, y, 1, 1)));
            return Color.FromRgb(px[2], px[1], px[0]);
        }

        static bool Same(BitmapSource a, BitmapSource b) { return a.PixelWidth == b.PixelWidth && a.PixelHeight == b.PixelHeight && Pixels(a).SequenceEqual(Pixels(b)); }

        static void Stroke(Surface s, Tool t, params double[] xy)
        {
            s.SetTool(t);
            s.Down(new Point(xy[0], xy[1]), false, 1);
            for (int i = 2; i < xy.Length; i += 2) s.Move(new Point(xy[i], xy[i + 1]), false);
            s.Up(new Point(xy[xy.Length - 2], xy[xy.Length - 1]), false);
        }

        static void Snapshot(FrameworkElement e, double w, double h, string path)
        {
            e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout();
            var t = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
            t.Render(e);
            Output.Save(t, path);
        }

        static void Shoot(Window w, string path)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -20000; w.Top = -20000; w.ShowActivated = false;
            w.Show(); Pump(400);
            Draw(w, path);
        }

        static void Draw(Window w, string path)
        {
            var root = (FrameworkElement)w.Content;
            var t = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                var r = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
                dc.DrawRectangle(w.Background, null, r);
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, r);
            }
            t.Render(v);
            Output.Save(t, path);
        }

        static bool RunUi(string folder, StringBuilder log)
        {
            bool ok = true;
            Action<string, bool> check = (name, good) => { log.AppendLine(name + ": " + (good ? "ok" : "WRONG")); ok &= good; };
            Theme.Apply("Dark");
            var source = Sample(1200, 700);

            var s = new Surface(source);
            var full = s.Crop;
            check("Unmarked snip keeps every pixel", Same(s.Doc.Render(source, full), source));
            check("Crop keeps every pixel", Same(s.Doc.Render(source, new Int32Rect(10, 20, 300, 200)), new CroppedBitmap(source, new Int32Rect(10, 20, 300, 200))));

            Stroke(s, Tool.Block, 700, 600, 900, 650);
            var one = s.Doc.Render(source, full);
            check("Black out is solid to its edges", At(one, 700, 600) == Colors.Black && At(one, 899, 649) == Colors.Black);
            var px0 = Pixels(source); var px1 = Pixels(one); int outside = 0;
            for (int y = 0; y < 700; y++) for (int x = 0; x < 1200; x++)
                if (!(x >= 699 && x <= 900 && y >= 599 && y <= 650)) { int i = (y * 1200 + x) * 4; if (px0[i] != px1[i] || px0[i + 1] != px1[i + 1] || px0[i + 2] != px1[i + 2]) outside++; }
            check("Pixels outside a mark are untouched", outside == 0);

            Stroke(s, Tool.Pen, 600, 100, 620, 120, 640, 140, 670, 115, 700, 90, 730, 120, 760, 150);
            Stroke(s, Tool.Highlighter, 30, 107, 200, 108, 400, 107);
            Stroke(s, Tool.Line, 600, 240, 900, 240);
            Stroke(s, Tool.Arrow, 800, 400, 560, 290);
            Stroke(s, Tool.Box, 25, 270, 520, 310);
            Stroke(s, Tool.Pixelate, 130, 180, 420, 215);
            for (int i = 0; i < 3; i++) { s.SetTool(Tool.Step); s.Down(new Point(980 + i * 60, 160), false, 1); s.Up(new Point(980 + i * 60, 160), false); }
            s.Doc.Add(new Mark { Kind = Tool.Text, Color = Surface.Colors6[0], Text = "Hello สวัสดี", Points = { new Point(900, 260) } });
            check("Every tool adds a mark", s.Doc.Marks.Count == 11);

            var line = s.Doc.Marks.First(m => m.Kind == Tool.Line);
            s.SetTool(Tool.Line); s.Down(new Point(600, 500), false, 1); s.Move(new Point(700, 508), true); s.Up(new Point(700, 508), true);
            var snapped = s.Doc.Marks.Last();
            check("Shift makes the line straight", Math.Abs(snapped.Points[1].Y - 500) < 0.001);
            s.Undo();

            s.SetTool(Tool.Select);
            s.Down(new Point(750, 240), false, 1); s.Move(new Point(750, 270), false); s.Up(new Point(750, 270), false);
            line = s.Selected;
            check("Select and drag moves a mark", line != null && line.Points[0] == new Point(600, 270));
            s.Down(new Point(900, 270), false, 1); s.Move(new Point(950, 300), false); s.Up(new Point(950, 300), false);
            check("Dragging an end resizes a line", s.Selected != null && s.Selected.Points[1] == new Point(950, 300));
            double before = s.Size;
            s.Wheel(1); s.Wheel(1);
            check("Scroll resizes the selected mark", s.Selected.Size == before + 2);
            s.SetColor(Surface.Colors6[2]);
            check("Recolor the selected mark", s.Selected.Color == Surface.Colors6[2]);
            s.Undo();
            var again = s.Doc.Marks.First(m => m.Kind == Tool.Line);
            check("Undo takes back the color only", again.Color == Surface.Colors6[0] && again.Size == before + 2);
            s.Redo();
            check("Redo brings it back", s.Doc.Marks.First(m => m.Kind == Tool.Line).Color == Surface.Colors6[2]);

            s.SetTool(Tool.Select);
            s.Down(new Point(1040, 160), false, 1); s.Up(new Point(1040, 160), false);
            s.Delete();
            check("Delete renumbers the steps", string.Join(",", s.Doc.Marks.Where(m => m.Kind == Tool.Step).Select(m => m.Number.ToString()).ToArray()) == "1,2");
            s.Undo();
            s.SetTool(Tool.Pen); s.Wheel(3);
            check("Scroll sets the pen size", s.Size == 7);
            check("Tool keys work", s.HandleKey(Key.L, ModifierKeys.None) && s.Tool == Tool.Line);

            var marked = s.Doc.Render(source, full);
            Output.Save(marked, Path.Combine(folder, "marked.png"));
            using (var file = File.OpenRead(Path.Combine(folder, "marked.png")))
                check("PNG saves without changing pixels", Same(BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], marked));
            int undone = 0;
            while (s.Doc.CanUndo) { s.Undo(); undone++; }
            check("Undo all returns to the original", Same(s.Doc.Render(source, full), source));
            while (undone-- > 0) s.Redo();
            check("Redo all restores the markup", Same(s.Doc.Render(source, full), marked));

            // The frozen screen: two monitors, pick, adjust, mark up.
            var desk = new Desktop { Bounds = new Drawing.Rectangle(-400, 0, 1400, 700), Image = Sample(1400, 700),
                Monitors = { new Drawing.Rectangle(0, 0, 1000, 700), new Drawing.Rectangle(-400, 0, 400, 700) } };
            var overlay = new OverlayWindow(desk, new List<Drawing.Rectangle> { new Drawing.Rectangle(-300, 100, 200, 150) }, SnipMode.Region, AfterSnip.Tools);
            var o = overlay.Surface;
            o.Move(new Point(150, 150), false); o.Down(new Point(150, 150), false, 1); o.Up(new Point(150, 150), false);
            check("Click picks the window under the pointer", !o.Picking && o.Selection == new Rect(100, 100, 200, 150));
            o.Down(new Point(500, 200), false, 1); o.Move(new Point(899, 449), false); o.Up(new Point(899, 449), false);
            check("Drag picks a region", o.Selection == new Rect(500, 200, 400, 250));
            o.HandleKey(Key.Right, ModifierKeys.None); o.HandleKey(Key.Down, ModifierKeys.Shift);
            check("Arrows nudge, Shift+arrows resize", o.Selection == new Rect(501, 200, 400, 251));
            o.Down(new Point(901, 451), false, 1); o.Move(new Point(950, 500), false); o.Up(new Point(950, 500), false);
            check("Corner handle resizes the selection", o.Selection == new Rect(501, 200, 449, 300));
            o.Down(new Point(700, 300), false, 1); o.Move(new Point(710, 290), false); o.Up(new Point(710, 290), false);
            check("Dragging inside moves the selection", o.Selection == new Rect(511, 190, 449, 300));
            Stroke(o, Tool.Arrow, 900, 450, 700, 300);
            overlay.ShowToolbar();
            var content = (FrameworkElement)overlay.Content;
            overlay.Content = null;
            var host = new Window { Content = content, Width = 1400, Height = 700, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
            Theme.Style(host);
            Shoot(host, Path.Combine(folder, "overlay.png"));
            host.Close();

            var settings = new Settings { Path = Path.Combine(folder, "settings.ini"), Folder = folder, Theme = "Dark", Pattern = "Snip {yyyy}:{MM}" };
            settings.Hotkeys[2] = Hotkey.Parse("Ctrl+Shift+F9"); settings.Hotkeys[1] = Hotkey.Parse("Print Screen");
            settings.LastRect = new Drawing.Rectangle(-5, 6, 7, 8); settings.After = AfterSnip.Copy; settings.Save();
            var loaded = Settings.Load(settings.Path);
            check("Settings survive a restart", loaded.Hotkeys[0].ToString() == "Ctrl+Alt+S" && loaded.Hotkeys[1].ToString() == "Print Screen" && loaded.Hotkeys[2].ToString() == "Ctrl+Shift+F9"
                && loaded.LastRect == settings.LastRect && loaded.After == AfterSnip.Copy && loaded.Folder == folder);
            File.WriteAllText(Path.Combine(folder, "old.ini"), "Print Screen");
            check("Version 1 hotkey choice is kept", Settings.Load(Path.Combine(folder, "old.ini")).Hotkeys[0].ToString() == "Print Screen");
            check("Bare letters are refused as hotkeys", !Hotkey.Parse("S").IsAllowed && Hotkey.Parse("Ctrl+1").IsAllowed && Hotkey.Parse("Ctrl+1").ToString() == "Ctrl+1");
            string p1 = Output.NewPath(settings); File.WriteAllText(p1, ""); string p2 = Output.NewPath(settings);
            check("File names are safe and never clash", p1 != p2 && Path.GetFileName(p1) == "Snip " + DateTime.Now.Year + "-" + DateTime.Now.ToString("MM") + ".png");

            foreach (string theme in new[] { "Dark", "Light" })
            {
                Theme.Apply(theme);
                var window = new SettingsWindow(settings, delegate { }, x => "");
                Shoot(window, Path.Combine(folder, "settings-" + theme + ".png"));
                for (int i = 1; i < SettingsWindow.Pages.Length; i++)
                {
                    window.ShowPage(i); Pump(150);
                    if (theme == "Dark") Draw(window, Path.Combine(folder, "settings-page" + i + ".png"));
                }
                window.Build(); Pump(150);      // what a theme change does
                window.Close();
            }
            Theme.Apply("Dark");
            var editor = new EditorWindow(new Snip { Image = marked }, settings, x => { });
            Shoot(editor, Path.Combine(folder, "editor.png"));
            editor.Close();

            // A snip that was saved automatically, then redacted in the markup window.
            var saved = new Snip { Image = source, Path = Path.Combine(folder, "redact.png") };
            Output.Save(source, saved.Path);
            var redact = new EditorWindow(saved, settings, x => { });
            redact.Surface.Doc.Checkpoint();
            redact.Surface.Doc.Marks.Add(new Mark { Kind = Tool.Block, Points = { new Point(10, 10), new Point(200, 100) } });
            var shared = redact.Share();
            using (var file = File.OpenRead(saved.Path))
                check("Copy or pin updates the saved file with the redaction",
                    !Same(shared, source) && Same(BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], shared));
            redact.Close();
            var preview = new PreviewWindow(new Snip { Image = marked }, new Drawing.Rectangle(0, 0, 100, 100), "Copied and saved. Click to mark up.", false, delegate { }, delegate { });
            var pin = new PinWindow(new Snip { Image = source }, new Drawing.Point(-20000, -20000), settings);
            pin.ShowActivated = false; pin.Show(); Pump(200);
            var dpi = PresentationSource.FromVisual(pin).CompositionTarget.TransformToDevice.M11;
            check("Pin shows the snip at actual size", Math.Abs((pin.Width - 2) * dpi - 1200) < 1);
            pin.Close();
            return ok;
        }
    }
}
