using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace HdrSnip
{
    /// <summary>HdrSnip.exe --selftest folder: shows known colors on every monitor, captures them and compares.</summary>
    static partial class SelfTest
    {
        const int Cell = 50;
        static readonly Color[] Patches = {
            Color.White, Color.Black, Color.FromArgb(128,128,128), Color.FromArgb(32,32,32), Color.FromArgb(230,230,230), Color.FromArgb(250,250,250),
            Color.Red, Color.Lime, Color.Blue, Color.Yellow, Color.Cyan, Color.Magenta,
            Color.FromArgb(224,172,140), Color.FromArgb(0,120,215), Color.FromArgb(196,43,28), Color.FromArgb(16,124,16), Color.FromArgb(12,12,20), Color.FromArgb(255,185,0) };

        class PatchForm : Form
        {
            public PatchForm(Point at)
            {
                FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
                ShowInTaskbar = false; TopMost = true; Location = at; ClientSize = new Size(Cell * 6, Cell * 3);
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override void OnPaint(PaintEventArgs e)
            {
                for (int i = 0; i < Patches.Length; i++)
                    using (var b = new SolidBrush(Patches[i])) e.Graphics.FillRectangle(b, i % 6 * Cell, i / 6 * Cell, Cell, Cell);
            }
        }

        static void Pump(int ms)
        {
            int start = Environment.TickCount;
            while (Environment.TickCount - start < ms) { Application.DoEvents(); Thread.Sleep(10); }
        }

        static int Compare(Bitmap bmp, Point origin, StringBuilder log)
        {
            int worst = 0;
            for (int i = 0; i < Patches.Length; i++)
            {
                Color want = Patches[i], got = bmp.GetPixel(origin.X + i % 6 * Cell + Cell / 2, origin.Y + i / 6 * Cell + Cell / 2);
                int diff = Math.Max(Math.Abs(want.R - got.R), Math.Max(Math.Abs(want.G - got.G), Math.Abs(want.B - got.B)));
                if (diff > 2) log.AppendLine(string.Format("      wanted {0},{1},{2} got {3},{4},{5}", want.R, want.G, want.B, got.R, got.G, got.B));
                worst = Math.Max(worst, diff);
            }
            return worst;
        }

        /// <summary>Shows patches on every monitor, captures them and compares.</summary>
        public static bool ColorTest(StringBuilder log, int rounds)
        {
            bool pass = true;
            var bounds = new List<Rectangle>();
            foreach (var s in ScreenCapture.CaptureAll()) { bounds.Add(s.Bounds); s.Dispose(); }
            var forms = new List<PatchForm>();
            try
            {
                foreach (var b in bounds) { var f = new PatchForm(new Point(b.X + 200, b.Y + 200)); f.Show(); forms.Add(f); }
                Pump(700);
                for (int round = 1; round <= rounds; round++)
                {
                    var shots = ScreenCapture.CaptureAll();
                    foreach (var s in shots)
                    {
                        int worst = Compare(s.Image, new Point(200, 200), log);
                        log.AppendLine(string.Format("{0} hdr={1} white={2} nits: worst error {3}/255 {4}", s.Device.Replace("\\\\.\\", ""), s.Hdr, s.WhiteNits, worst, s.Warning));
                        if (worst > 2 || s.Warning != null || s.Image.Size != s.Bounds.Size) pass = false;
                        s.Dispose();
                    }
                    if (round < rounds) Pump(1000);
                }
            }
            finally { foreach (var f in forms) f.Close(); }
            return pass;
        }

        public static int Run(string folder, string part)
        {
            Directory.CreateDirectory(folder);
            var log = new StringBuilder();
            bool pass = true;
            try
            {
                if (part == "all" || part == "color") { pass &= ColorTest(log, 2); pass &= Highlights(log); }
                if (part == "all" || part == "ui") pass &= RunUi(folder, log);
                if (part == "live") pass &= Live(log);
                if (part == "check") pass &= CheckStates(folder, log);
                if (part == "docs") Docs(folder);
            }
            catch (Exception ex) { pass = false; log.AppendLine(ex.ToString()); }
            log.AppendLine(pass ? "PASS" : "FAIL");
            File.WriteAllText(Path.Combine(folder, "report-" + part + ".txt"), log.ToString());
            return pass ? 0 : 1;
        }

        // Synthetic HDR pixels with SDR white = 4.0 (320 nits): 1.0, 2.0, 4.0, 8.0 and 16.0 grey, then a bright red.
        static bool Highlights(StringBuilder log)
        {
            ushort one = 0x3C00;
            ushort[] px = { 0x3C00,0x3C00,0x3C00,one, 0x4000,0x4000,0x4000,one, 0x4400,0x4400,0x4400,one, 0x4800,0x4800,0x4800,one, 0x4C00,0x4C00,0x4C00,one, 0x4800,0x3C00,0x3C00,one };
            var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            try
            {
                using (var b = ScreenCapture.Convert(pin.AddrOfPinnedObject(), 48, 6, 1, 10, 4.0))
                {
                    Color red = b.GetPixel(5, 0);
                    bool ok = b.GetPixel(0, 0).R == 137 && b.GetPixel(1, 0).R == 188 && b.GetPixel(2, 0).R == 255
                        && b.GetPixel(3, 0).R == 255 && b.GetPixel(4, 0).R == 255 && red.R == 255 && red.G == red.B && red.G < 200;
                    log.AppendLine("HDR highlight math: " + (ok ? "ok" : "WRONG") + ", bright red -> " + red);
                    return ok;
                }
            }
            finally { pin.Free(); }
        }
    }
}
