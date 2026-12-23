using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HdrSnip
{
    enum Tool { Select, Pen, Highlighter, Line, Arrow, Box, Text, Step, Pixelate, Block }

    /// <summary>One annotation, in image pixel coordinates.</summary>
    class Mark
    {
        public Tool Kind;
        public Color Color;
        public double Size = 4;
        public string Text = "";
        public int Number;
        public List<Point> Points = new List<Point>();
        BitmapSource mosaic;
        Int32Rect mosaicArea;

        public bool Freehand { get { return Kind == Tool.Pen || Kind == Tool.Highlighter; } }
        public bool Segment { get { return Kind == Tool.Line || Kind == Tool.Arrow; } }
        public bool Area { get { return Kind == Tool.Box || Kind == Tool.Pixelate || Kind == Tool.Block; } }
        public bool Resizable { get { return Freehand || Area || Segment; } }
        public double StrokeWidth { get { return Kind == Tool.Highlighter ? Size * 5 : Size; } }
        public double FontSize { get { return 12 + Size * 4; } }
        public double StepRadius { get { return 10 + Size * 2.5; } }

        public Mark Clone()
        {
            var m = (Mark)MemberwiseClone();
            m.Points = new List<Point>(Points);
            return m;
        }

        FormattedText Format(string s, double size, Brush brush)
        {
            return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, brush, 1.0);
        }

        /// <summary>Extent of the geometry (stroke width not included).</summary>
        public Rect Bounds
        {
            get
            {
                if (Kind == Tool.Text)
                {
                    var f = Format(Text, FontSize, Brushes.Black);
                    return new Rect(Points[0], new Size(Math.Max(1, f.WidthIncludingTrailingWhitespace), f.Height));
                }
                if (Kind == Tool.Step) { double r = StepRadius; return new Rect(Points[0].X - r, Points[0].Y - r, r * 2, r * 2); }
                if (Area || Segment) return new Rect(Points[0], Points[Points.Count - 1]);
                Rect b = new Rect(Points[0], Points[0]);
                foreach (var p in Points) b.Union(p);
                return b;
            }
        }

        public void Move(Vector v)
        {
            for (int i = 0; i < Points.Count; i++) Points[i] += v;
        }

        /// <summary>Stretches a freehand or area mark from one bounding box to another.</summary>
        public void Fit(Rect from, Rect to)
        {
            for (int i = 0; i < Points.Count; i++)
            {
                double x = from.Width < 0.5 ? to.X : to.X + (Points[i].X - from.X) / from.Width * to.Width;
                double y = from.Height < 0.5 ? to.Y : to.Y + (Points[i].Y - from.Y) / from.Height * to.Height;
                Points[i] = new Point(x, y);
            }
        }

        static double Distance(Point p, Point a, Point b)
        {
            Vector ab = b - a;
            double t = ab.LengthSquared == 0 ? 0 : Math.Max(0, Math.Min(1, (p - a) * ab / ab.LengthSquared));
            return (p - (a + ab * t)).Length;
        }

        public bool Hit(Point p, double tolerance)
        {
            double near = StrokeWidth / 2 + tolerance;
            if (Freehand || Segment)
            {
                if (Points.Count == 1) return (p - Points[0]).Length <= near;
                for (int i = 1; i < Points.Count; i++) if (Distance(p, Points[i - 1], Points[i]) <= near) return true;
                return false;
            }
            var r = Bounds;
            if (Kind == Tool.Box)
            {
                var outer = Rect.Inflate(r, near, near);
                if (!outer.Contains(p)) return false;
                if (r.Width <= near * 2 || r.Height <= near * 2) return true;
                return !Rect.Inflate(r, -near, -near).Contains(p);
            }
            return Rect.Inflate(r, tolerance, tolerance).Contains(p);
        }

        static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        /// <summary>Smooths hand jitter: average neighbours, then curve through the midpoints.</summary>
        public static Geometry Smooth(List<Point> pts)
        {
            var p = new List<Point>(pts);
            for (int pass = 0; pass < 2; pass++)
            {
                var q = new List<Point>(p);
                for (int i = 1; i < p.Count - 1; i++)
                    q[i] = new Point((p[i - 1].X + 2 * p[i].X + p[i + 1].X) / 4, (p[i - 1].Y + 2 * p[i].Y + p[i + 1].Y) / 4);
                p = q;
            }
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(p[0], false, false);
                if (p.Count < 3) c.LineTo(p[p.Count - 1], true, true);
                else
                {
                    for (int i = 1; i < p.Count - 1; i++)
                        c.QuadraticBezierTo(p[i], new Point((p[i].X + p[i + 1].X) / 2, (p[i].Y + p[i + 1].Y) / 2), true, true);
                    c.LineTo(p[p.Count - 1], true, true);
                }
            }
            g.Freeze();
            return g;
        }

        public void Draw(DrawingContext dc, BitmapSource source)
        {
            Point a = Points[0], b = Points[Points.Count - 1];
            switch (Kind)
            {
                case Tool.Pen:
                case Tool.Highlighter:
                {
                    var c = Kind == Tool.Highlighter ? Color.FromArgb(100, Color.R, Color.G, Color.B) : Color;
                    if (Points.Count == 1 || Bounds.Width + Bounds.Height < 0.5)
                        dc.DrawEllipse(Solid(c), null, a, StrokeWidth / 2, StrokeWidth / 2);
                    else
                        dc.DrawGeometry(null, new Pen(Solid(c), StrokeWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Smooth(Points));
                    break;
                }
                case Tool.Line:
                    dc.DrawLine(new Pen(Solid(Color), Size) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, a, b);
                    break;
                case Tool.Arrow:
                {
                    Vector dir = b - a;
                    if (dir.Length < 1) break;
                    double length = dir.Length;
                    dir.Normalize();
                    var side = new Vector(-dir.Y, dir.X);
                    double head = Math.Min(length, Math.Max(12, Size * 4));
                    Point back = b - dir * head;
                    dc.DrawLine(new Pen(Solid(Color), Size) { StartLineCap = PenLineCap.Round }, a, b - dir * head * 0.8);
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(b, true, true);
                        c.LineTo(back + side * head * 0.55, true, true);
                        c.LineTo(back - side * head * 0.55, true, true);
                    }
                    dc.DrawGeometry(Solid(Color), null, g);
                    break;
                }
                case Tool.Box:
                    dc.DrawRoundedRectangle(null, new Pen(Solid(Color), Size) { LineJoin = PenLineJoin.Round }, Bounds, Size / 2, Size / 2);
                    break;
                case Tool.Block:
                    dc.DrawRectangle(Brushes.Black, null, Snap(Bounds));
                    break;
                case Tool.Pixelate:
                    DrawMosaic(dc, source);
                    break;
                case Tool.Text:
                    dc.DrawText(Format(Text, FontSize, Solid(Color)), a);
                    break;
                case Tool.Step:
                {
                    double r = StepRadius;
                    bool light = Color.R * 0.299 + Color.G * 0.587 + Color.B * 0.114 > 160;
                    var ink = light ? Brushes.Black : Brushes.White;
                    dc.DrawEllipse(Solid(Color), new Pen(ink, Math.Max(1.5, r / 9)), a, r, r);
                    var t = Format(Number.ToString(CultureInfo.InvariantCulture), r * (Number > 9 ? 1.0 : 1.2), ink);
                    dc.DrawText(t, new Point(a.X - t.Width / 2, a.Y - t.Height / 2));
                    break;
                }
            }
        }

        /// <summary>Redactions cover whole pixels, so no soft edge lets content show through.</summary>
        static Rect Snap(Rect r)
        {
            return new Rect(new Point(Math.Floor(r.Left), Math.Floor(r.Top)), new Point(Math.Ceiling(r.Right), Math.Ceiling(r.Bottom)));
        }

        void DrawMosaic(DrawingContext dc, BitmapSource source)
        {
            var r = Snap(Bounds);
            r.Intersect(new Rect(0, 0, source.PixelWidth, source.PixelHeight));
            if (r.IsEmpty || r.Width < 1 || r.Height < 1) return;
            var area = new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            int cell = Math.Max(12, Math.Min(area.Width, area.Height) / 6);
            int w = (area.Width + cell - 1) / cell, h = (area.Height + cell - 1) / cell;
            if (mosaic == null || !mosaicArea.Equals(area))
            {
                var px = new byte[area.Width * area.Height * 4];
                source.CopyPixels(area, px, area.Width * 4, 0);
                var small = new byte[w * h * 4];
                for (int cy = 0; cy < h; cy++)
                    for (int cx = 0; cx < w; cx++)
                    {
                        long b0 = 0, g0 = 0, r0 = 0; int n = 0;
                        for (int y = cy * cell; y < Math.Min(area.Height, (cy + 1) * cell); y++)
                            for (int x = cx * cell; x < Math.Min(area.Width, (cx + 1) * cell); x++, n++)
                            {
                                int i = (y * area.Width + x) * 4;
                                b0 += px[i]; g0 += px[i + 1]; r0 += px[i + 2];
                            }
                        int o = (cy * w + cx) * 4;
                        small[o] = (byte)(b0 / n); small[o + 1] = (byte)(g0 / n); small[o + 2] = (byte)(r0 / n); small[o + 3] = 255;
                    }
                // Build at full size so no viewer can smooth the cells back together.
                var full = new byte[area.Width * area.Height * 4];
                for (int y = 0; y < area.Height; y++)
                    for (int x = 0; x < area.Width; x++)
                        Buffer.BlockCopy(small, ((y / cell) * w + x / cell) * 4, full, (y * area.Width + x) * 4, 4);
                mosaic = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, full, area.Width * 4);
                mosaic.Freeze();
                mosaicArea = area;
            }
            dc.DrawImage(mosaic, new Rect(area.X, area.Y, area.Width, area.Height));
        }
    }

    /// <summary>The marks on one snip, with undo and redo.</summary>
    class Document
    {
        public List<Mark> Marks = new List<Mark>();
        readonly Stack<List<Mark>> undo = new Stack<List<Mark>>(), redo = new Stack<List<Mark>>();
        public bool Dirty;

        public bool CanUndo { get { return undo.Count > 0; } }
        public bool CanRedo { get { return redo.Count > 0; } }

        static List<Mark> Copy(List<Mark> list) { return list.Select(m => m.Clone()).ToList(); }

        /// <summary>Call before any change.</summary>
        public void Checkpoint() { undo.Push(Copy(Marks)); redo.Clear(); Dirty = true; }

        public void Add(Mark m) { Checkpoint(); Marks.Add(m); Renumber(); }
        public void Remove(Mark m) { Checkpoint(); Marks.Remove(m); Renumber(); }

        public void Undo() { if (CanUndo) { redo.Push(Marks); Marks = undo.Pop(); Renumber(); Dirty = true; } }
        public void Redo() { if (CanRedo) { undo.Push(Marks); Marks = redo.Pop(); Renumber(); Dirty = true; } }

        public void Renumber()
        {
            int n = 1;
            foreach (var m in Marks) if (m.Kind == Tool.Step) m.Number = n++;
        }

        /// <summary>The finished picture: the chosen area of the source with the marks on top.</summary>
        public BitmapSource Render(BitmapSource source, Int32Rect crop)
        {
            var cut = new CroppedBitmap(source, crop);
            BitmapSource result;
            if (Marks.Count == 0) result = new WriteableBitmap(cut);      // untouched pixels, detached from the big source
            else
            {
                var visual = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
                using (var dc = visual.RenderOpen())
                {
                    dc.PushTransform(new TranslateTransform(-crop.X, -crop.Y));
                    dc.DrawImage(cut, new Rect(crop.X, crop.Y, crop.Width, crop.Height));
                    foreach (var m in Marks) m.Draw(dc, source);
                    dc.Pop();
                }
                var target = new RenderTargetBitmap(crop.Width, crop.Height, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                result = new WriteableBitmap(new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0));
            }
            result.Freeze();
            return result;
        }
    }
}
