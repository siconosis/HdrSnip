using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace HdrSnip
{
    /// <summary>All monitors joined into one frozen picture.</summary>
    class Desktop
    {
        public Drawing.Rectangle Bounds;                 // physical pixels on the virtual desktop
        public BitmapSource Image;
        public List<Drawing.Rectangle> Monitors = new List<Drawing.Rectangle>();   // same coordinates as Bounds
        public string Warning;

        public static Desktop Capture()
        {
            var shots = ScreenCapture.CaptureAll();
            try
            {
                var d = new Desktop { Bounds = shots[0].Bounds };
                foreach (var s in shots) { d.Bounds = Drawing.Rectangle.Union(d.Bounds, s.Bounds); d.Monitors.Add(s.Bounds); if (s.Warning != null) d.Warning = s.Warning; }
                using (var all = new Drawing.Bitmap(d.Bounds.Width, d.Bounds.Height, Drawing.Imaging.PixelFormat.Format32bppPArgb))
                {
                    using (var g = Drawing.Graphics.FromImage(all))
                    {
                        g.Clear(Drawing.Color.Black);
                        g.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceCopy;
                        g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;
                        foreach (var s in shots)
                            g.DrawImage(s.Image, new Drawing.Rectangle(s.Bounds.X - d.Bounds.X, s.Bounds.Y - d.Bounds.Y, s.Bounds.Width, s.Bounds.Height),
                                new Drawing.Rectangle(0, 0, s.Image.Width, s.Image.Height), Drawing.GraphicsUnit.Pixel);
                    }
                    d.Image = Output.FromBitmap(all);
                }
                return d;
            }
            finally { foreach (var s in shots) s.Dispose(); }
        }

        public Rect Local(Drawing.Rectangle r)
        {
            r.Offset(-Bounds.X, -Bounds.Y);
            r.Intersect(new Drawing.Rectangle(0, 0, Bounds.Width, Bounds.Height));
            return r.Width < 1 || r.Height < 1 ? Rect.Empty : new Rect(r.X, r.Y, r.Width, r.Height);
        }
    }

    static class WindowFinder
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);

        /// <summary>Visible window rectangles, front to back.</summary>
        public static List<Drawing.Rectangle> List()
        {
            var list = new List<Drawing.Rectangle>();
            EnumWindows((h, l) =>
            {
                int cloaked; RECT r;
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                if ((Native.GetWindowLong(h, -20) & 0x20) != 0) return true;                       // click-through overlays
                if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                if (DwmGetWindowAttribute(h, 9, out r, 16) != 0 || r.R - r.L < 20 || r.B - r.T < 20) return true;
                var name = new StringBuilder(64);
                GetClassName(h, name, 64);
                if (name.ToString() == "Progman" || name.ToString() == "WorkerW") return true;      // desktop
                list.Add(Drawing.Rectangle.FromLTRB(r.L, r.T, r.R, r.B));
                return true;
            }, IntPtr.Zero);
            return list;
        }
    }

    enum SnipAction { Cancel, Instant, Copy, Save, Pin }

    /// <summary>The frozen screen: pick an area, adjust it and mark it up in place.</summary>
    class OverlayWindow : Window
    {
        readonly Desktop desk;
        public readonly Surface Surface;
        readonly System.Windows.Controls.Canvas layer = new System.Windows.Controls.Canvas();
        readonly Grid root = new Grid();
        Toolbar toolbar;
        double windowScale = 1;
        public SnipAction Result = SnipAction.Cancel;

        public OverlayWindow(Desktop desktop, List<Drawing.Rectangle> windows, SnipMode mode, AfterSnip after)
        {
            desk = desktop;
            Title = "HdrSnip selection";
            Theme.Style(this);
            Background = Brushes.Black;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            UseLayoutRounding = false;

            Surface = new Surface(desk.Image) { SelectionMode = true, Picking = true, AllowDrag = mode != SnipMode.Window };
            foreach (var m in desk.Monitors) Surface.Monitors.Add(desk.Local(m));
            foreach (var w in windows) { var r = desk.Local(w); if (!r.IsEmpty) Surface.Windows.Add(r); }
            root.Children.Add(Surface);
            root.Children.Add(layer);
            Content = root;

            Surface.Cancel += delegate { Finish(SnipAction.Cancel); };
            Surface.Confirm += delegate { Finish(SnipAction.Copy); };
            Surface.Picked += delegate
            {
                if (after != AfterSnip.Tools) Finish(SnipAction.Instant);
                else ShowToolbar();
            };
            Surface.Changed += PlaceToolbar;
            Surface.MouseMove += delegate { PlaceToolbar(); };
            PreviewKeyDown += OnKey;

            SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(this);
                source.AddHook(Hook);
                var h = source.Handle;
                Native.SetWindowPos(h, new IntPtr(-1), desk.Bounds.X, desk.Bounds.Y, desk.Bounds.Width, desk.Bounds.Height, 0x10);
            };
            Loaded += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(this);
                Native.SetWindowPos(source.Handle, new IntPtr(-1), desk.Bounds.X, desk.Bounds.Y, desk.Bounds.Width, desk.Bounds.Height, 0);
                Normalize(source.CompositionTarget.TransformToDevice.M11);
                Native.SetForegroundWindow(source.Handle);
                Activate();
                Surface.Focus();
                var c = Native.Cursor;
                Surface.Move(new Point(c.X - desk.Bounds.X, c.Y - desk.Bounds.Y), false);
            };
        }

        /// <summary>Makes one layout unit equal one physical pixel, whatever scaling Windows applies.</summary>
        internal void Normalize(double scale)
        {
            windowScale = scale;
            root.LayoutTransform = new ScaleTransform(1 / scale, 1 / scale);
            var c = Native.Cursor;
            Surface.Ui = Native.ScaleAt(c.X, c.Y);
            Surface.InvalidateVisual();
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x02E0) handled = true;                    // spans monitors with different scaling: never rescale
            if (msg == 0x0024)                                     // allow a window as large as all monitors together
            {
                Marshal.WriteInt32(l, 8, desk.Bounds.Width + 100); Marshal.WriteInt32(l, 12, desk.Bounds.Height + 100);
                Marshal.WriteInt32(l, 32, desk.Bounds.Width + 100); Marshal.WriteInt32(l, 36, desk.Bounds.Height + 100);
                handled = true;
            }
            return IntPtr.Zero;
        }

        internal void ShowToolbar()
        {
            if (toolbar != null) { PlaceToolbar(); return; }
            var commands = new FrameworkElement[] {
                Theme.IconButton(Toolbar.PinIcon, "Pin to screen  (Ctrl+P)", delegate { Finish(SnipAction.Pin); }),
                Theme.IconButton(Toolbar.SaveIcon, "Save to file and copy  (Ctrl+S)", delegate { Finish(SnipAction.Save); }),
                Theme.IconButton(Toolbar.CopyIcon, "Copy and finish  (Enter)", delegate { Finish(SnipAction.Copy); }),
                Theme.IconButton(Toolbar.CloseIcon, "Cancel  (Esc)", delegate { Finish(SnipAction.Cancel); }) };
            toolbar = new Toolbar(Surface, commands) { Cursor = Cursors.Arrow };
            layer.Children.Add(toolbar);
            PlaceToolbar();
        }

        /// <summary>Below the selection if there is room, else above it, else inside; always on one monitor.</summary>
        void PlaceToolbar()
        {
            if (toolbar == null || !Surface.HasSelection) return;
            var sel = Surface.Selection;
            var corner = new Point(sel.Right - 1, sel.Bottom - 1);
            Rect monitor = Surface.Monitors[0];
            foreach (var m in Surface.Monitors) if (m.Contains(corner)) monitor = m;
            double scale = Native.ScaleAt(desk.Bounds.X + (int)corner.X, desk.Bounds.Y + (int)corner.Y);
            toolbar.LayoutTransform = Transform.Identity;
            toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = toolbar.DesiredSize.Width;
            if (width * scale > monitor.Width - 12) scale = (monitor.Width - 12) / width;
            toolbar.LayoutTransform = new ScaleTransform(scale, scale);
            double w = width * scale, h = toolbar.DesiredSize.Height * scale, gap = 10 * scale;
            double x = Math.Max(monitor.Left + 6, Math.Min(monitor.Right - w - 6, sel.Right - w));
            double y = sel.Bottom + gap;
            if (y + h > monitor.Bottom - 6) y = sel.Top - gap - h;
            if (y < monitor.Top + 6) y = Math.Min(sel.Bottom, monitor.Bottom) - h - gap;
            System.Windows.Controls.Canvas.SetLeft(toolbar, x);
            System.Windows.Controls.Canvas.SetTop(toolbar, y);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            if (Surface.Typing) return;
            if (!Surface.Picking && (mods & ModifierKeys.Control) != 0)
            {
                if (key == Key.C) { Finish(SnipAction.Copy); e.Handled = true; return; }
                if (key == Key.S) { Finish(SnipAction.Save); e.Handled = true; return; }
                if (key == Key.P) { Finish(SnipAction.Pin); e.Handled = true; return; }
            }
            e.Handled = Surface.HandleKey(key, mods);
        }

        bool done;
        void Finish(SnipAction action)
        {
            if (done) return;
            done = true;
            Surface.EndText(action != SnipAction.Cancel);
            Result = Surface.HasSelection ? action : SnipAction.Cancel;
            Close();
        }
    }
}
