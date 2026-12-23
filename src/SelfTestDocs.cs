using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace HdrSnip
{
    static partial class SelfTest
    {
        // Screens that cannot be switched on here (no HDR, unknown) are checked with made-up facts.
        static bool CheckStates(string folder, StringBuilder log)
        {
            bool ok = true;
            Action<string, bool> check = (name, good) => { log.AppendLine(name + ": " + (good ? "ok" : "WRONG")); ok &= good; };
            var on = Precheck.Monitor(new MonitorFacts { Name = "A", Hdr = true, Supported = true, WhiteNits = 320 });
            var off = Precheck.Monitor(new MonitorFacts { Name = "B", Supported = true });
            var sdr = Precheck.Monitor(new MonitorFacts { Name = "C", Supported = false });
            var unknown = Precheck.Monitor(new MonitorFacts { Name = "D" });
            var failed = Precheck.Monitor(new MonitorFacts { Name = "E", Captured = false, Problem = "Capture was blocked." });
            var fallback = Precheck.Monitor(new MonitorFacts { Name = "F", Hdr = true, Problem = "HDR capture was unavailable." });
            check("HDR on", on.Level == CheckLevel.Good && on.Detail.Contains("320"));
            check("HDR off and non-HDR screens are fine", off.Level == CheckLevel.Good && sdr.Level == CheckLevel.Good && off.Title != sdr.Title);
            check("Unknown, failed and fallback warn", unknown.Level == CheckLevel.Warn && failed.Level == CheckLevel.Warn && fallback.Level == CheckLevel.Warn);
            check("Print Screen advice", Precheck.PrintScreen(false, true) == null && Precheck.PrintScreen(true, true).Level == CheckLevel.Warn && Precheck.PrintScreen(true, false).Level == CheckLevel.Info);
            check("Hotkey advice", Precheck.Hotkey("Ctrl+Alt+S", "").Level == CheckLevel.Good && Precheck.Hotkey("Ctrl+Alt+S", "Ctrl+Alt+S").Level == CheckLevel.Warn);

            var real = Precheck.Run(new Settings { Folder = folder }, "");
            foreach (var i in real) log.AppendLine("  this PC: [" + i.Level + "] " + i.Title + " | " + i.Detail);
            check("Both real monitors read as HDR", real.Count(i => i.Title.Contains("HDR is on")) == System.Windows.Forms.Screen.AllScreens.Length);

            Theme.Apply("Dark");
            var all = new CheckWindow(new List<CheckItem> { on, off, sdr, unknown, failed, Precheck.PrintScreen(true, false) });
            Shoot(all, Path.Combine(folder, "check-all.png"));
            all.Close();
            return ok;
        }

        // ---------- pictures for the README, drawn from made-up content only ----------

        static void Words(DrawingContext dc, string text, double x, double y, double size, Brush brush, bool bold = false)
        {
            dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, brush, 1.0), new Point(x, y));
        }

        static BitmapSource Demo(int w, int h)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                var ink = new SolidColorBrush(Color.FromRgb(35, 38, 48));
                var soft = new SolidColorBrush(Color.FromRgb(120, 126, 140));
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(40, 62, 120), Color.FromRgb(108, 70, 140), 35), null, new Rect(0, 0, w, h));
                dc.DrawRoundedRectangle(Brushes.White, null, new Rect(140, 70, 920, 500), 14, 14);
                Words(dc, "Quarterly report  (sample)", 180, 100, 30, ink, true);
                string[] titles = { "Orders", "Revenue", "Returns" }, values = { "1,284", "$96,500", "2.1%" };
                for (int i = 0; i < 3; i++)
                {
                    double x = 180 + i * 290;
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(243, 244, 248)), null, new Rect(x, 170, 260, 100), 10, 10);
                    Words(dc, titles[i], x + 20, 184, 16, soft);
                    Words(dc, values[i], x + 20, 208, 34, ink, true);
                }
                double[] bars = { 90, 130, 110, 170, 150, 215 };
                for (int i = 0; i < bars.Length; i++)
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(88, 132, 232)), null, new Rect(200 + i * 80, 520 - bars[i], 48, bars[i]), 6, 6);
                Words(dc, "Contact: someone@example.com", 720, 340, 17, ink);
                Words(dc, "Account: 0000-1111-2222", 720, 380, 17, ink);
            }
            var t = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            t.Render(v);
            var b = new WriteableBitmap(new FormatConvertedBitmap(t, PixelFormats.Bgr32, null, 0));
            b.Freeze();
            return b;
        }

        static void Annotate(Surface s)
        {
            Stroke(s, Tool.Highlighter, 190, 121, 540, 121);
            s.SetTool(Tool.Box); s.SetColor(Surface.Colors6[0]); Stroke(s, Tool.Box, 465, 165, 735, 278);
            Stroke(s, Tool.Arrow, 760, 455, 700, 286);
            s.Doc.Add(new Mark { Kind = Tool.Text, Color = Surface.Colors6[0], Size = 4, Text = "Best month yet!", Points = { new Point(690, 460) } });
            Stroke(s, Tool.Pixelate, 790, 340, 960, 364);
            Stroke(s, Tool.Block, 790, 381, 960, 405);
            foreach (var p in new[] { new Point(180, 170), new Point(470, 170), new Point(760, 170) }) { s.SetTool(Tool.Step); s.Down(p, false, 1); s.Up(p, false); }
            s.SetTool(Tool.Arrow);
            s.Move(new Point(-200, -200), false);       // keep the brush preview out of the picture
        }

        static void Docs(string folder)
        {
            Theme.Apply("Dark");
            var desk = new Desktop { Bounds = new Drawing.Rectangle(0, 0, 1200, 700), Image = Demo(1200, 700), Monitors = { new Drawing.Rectangle(0, 0, 1200, 700) } };
            var overlay = new OverlayWindow(desk, new List<Drawing.Rectangle>(), SnipMode.Region, AfterSnip.Tools);
            var o = overlay.Surface;
            o.Down(new Point(140, 70), false, 1); o.Move(new Point(1059, 569), false); o.Up(new Point(1059, 569), false);
            Annotate(o);
            overlay.ShowToolbar();
            var content = (FrameworkElement)overlay.Content;
            overlay.Content = null;
            var host = new Window { Content = content, Width = 1200, Height = 700, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
            Theme.Style(host);
            Shoot(host, Path.Combine(folder, "snip.png"));
            host.Close();

            var check = new CheckWindow(new List<CheckItem> {
                Precheck.Monitor(new MonitorFacts { Name = "HDR monitor", Hdr = true, Supported = true, WhiteNits = 320 }),
                Precheck.Monitor(new MonitorFacts { Name = "Office monitor", Supported = false }),
                Precheck.Hotkey("Ctrl+Alt+S", ""), Precheck.PrintScreen(true, false) });
            Shoot(check, Path.Combine(folder, "system-check.png"));
            check.Close();
        }
    }
}
