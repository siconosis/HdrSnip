using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace HdrSnip
{
    // Opens the real overlay for a moment and checks it on screen. Nothing is saved, copied or written out.
    static partial class SelfTest
    {
        [StructLayout(LayoutKind.Sequential)] struct WinRect { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out WinRect r);

        static bool Live(StringBuilder log)
        {
            bool ok = true;
            Action<string, bool> check = (name, good) => { log.AppendLine(name + ": " + (good ? "ok" : "WRONG")); ok &= good; };
            for (int round = 1; round <= 2; round++)
            {
                int t0 = Environment.TickCount;
                var desk = Desktop.Capture();
                int captured = Environment.TickCount - t0;
                var overlay = new OverlayWindow(desk, WindowFinder.List(), SnipMode.Region, AfterSnip.Tools);
                overlay.Show();
                Pump(1);
                log.AppendLine("Open " + round + ": capture " + captured + " ms, overlay ready " + (Environment.TickCount - t0) + " ms");
                Pump(900);
                try
                {
                    WinRect r;
                    GetWindowRect(new WindowInteropHelper(overlay).Handle, out r);
                    check("Overlay covers all monitors", r.L == desk.Bounds.Left && r.T == desk.Bounds.Top && r.R == desk.Bounds.Right && r.B == desk.Bounds.Bottom);
                    var s = overlay.Surface;
                    Point a = s.PointToScreen(new Point(0, 0)), b = s.PointToScreen(new Point(desk.Image.PixelWidth, desk.Image.PixelHeight));
                    log.AppendLine("  picture spans " + a + " to " + b);
                    check("One picture pixel is one screen pixel", Math.Abs(a.X - desk.Bounds.Left) < 1 && Math.Abs(a.Y - desk.Bounds.Top) < 1
                        && Math.Abs(b.X - desk.Bounds.Right) < 1 && Math.Abs(b.Y - desk.Bounds.Bottom) < 1);

                    // Select a block on each monitor and compare what is on screen with the frozen picture.
                    int n = 0;
                    foreach (var m in s.Monitors)
                    {
                        var block = new Rect(m.X + 300, m.Y + 400, 600, 400);
                        s.Select(block);
                        s.Move(new Point(0, 0), false);
                        Pump(400);
                        var now = Desktop.Capture();
                        var shown = new Int32Rect((int)block.X + 20, (int)block.Y + 20, 560, 360);
                        var want = new byte[560 * 360 * 4]; var got = new byte[560 * 360 * 4];
                        desk.Image.CopyPixels(shown, want, 560 * 4, 0);
                        now.Image.CopyPixels(shown, got, 560 * 4, 0);
                        int same = 0;
                        for (int i = 0; i < want.Length; i += 4)
                            if (Math.Abs(want[i] - got[i]) <= 2 && Math.Abs(want[i + 1] - got[i + 1]) <= 2 && Math.Abs(want[i + 2] - got[i + 2]) <= 2) same++;
                        double percent = 100.0 * same / (560 * 360);
                        check("Monitor " + (++n) + " selection shows true colors and position (" + percent.ToString("0.0") + "% match)", percent > 99);
                    }
                    check("Toolbar state: not picking after select", !s.Picking);
                }
                finally { overlay.Close(); }
                Pump(300);
            }
            return ok;
        }
    }
}
