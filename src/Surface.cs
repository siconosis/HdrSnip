using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HdrSnip
{
    /// <summary>Shows the picture and handles all selecting and drawing. Used by the overlay and the editor.</summary>
    class Surface : System.Windows.Controls.Canvas
    {
        enum Drag { None, NewSelection, MoveSelection, SizeSelection, Draw, MoveMark, SizeMark }

        public static readonly Color[] Colors6 = {
            Color.FromRgb(255, 59, 48), Color.FromRgb(255, 204, 0), Color.FromRgb(52, 199, 89),
            Color.FromRgb(47, 124, 246), Colors.White, Colors.Black };

        public readonly BitmapSource Image;
        public readonly Document Doc = new Document();

        // view: image pixel -> surface unit
        public double Zoom = 1;
        public Vector Offset;
        public double Ui = 1;                 // size factor for handles and labels
        public bool SelectionMode;            // true on the frozen screen
        public bool Picking;                  // choosing the area, before tools are available
        public bool AllowDrag = true;         // false for window-only snips
        public List<Rect> Windows = new List<Rect>(), Monitors = new List<Rect>();
        public Rect Selection = Rect.Empty;

        public Tool Tool = Tool.Select;
        Color ink = Colors6[0], marker = Colors6[1];     // the highlighter keeps its own color
        public Color Color { get { return Tool == Tool.Highlighter ? marker : ink; } }
        readonly Dictionary<Tool, double> sizes = new Dictionary<Tool, double>();
        public Mark Selected;

        public event Action Changed;          // tool, color, size, selection or undo state
        public event Action Picked;           // an area was chosen
        public event Action Confirm, Cancel;

        Drag drag;
        int handle;
        Point start, cursor;
        bool moved, cursorInside;
        Rect startRect, hover = Rect.Empty;
        Mark active, original;
        List<Point> originalPoints;
        TextBox input;
        Mark typing;
        int lastWheel;
        Mark lastWheelMark;

        public Surface(BitmapSource image)
        {
            Image = image;
            Focusable = true;
            FocusVisualStyle = null;
            ClipToBounds = true;
            foreach (Tool t in Enum.GetValues(typeof(Tool))) sizes[t] = 4;
        }

        Rect Full { get { return new Rect(0, 0, Image.PixelWidth, Image.PixelHeight); } }
        public bool Typing { get { return input != null; } }
        public double Size { get { return Selected != null ? Selected.Size : sizes[Tool]; } }
        public bool HasSelection { get { return !Selection.IsEmpty && Selection.Width >= 1 && Selection.Height >= 1; } }
        public Int32Rect Crop
        {
            get
            {
                var r = HasSelection ? Selection : Full;
                return new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            }
        }

        public Point ToView(Point p) { return new Point(p.X * Zoom + Offset.X, p.Y * Zoom + Offset.Y); }
        public Point ToImage(Point p) { return new Point((p.X - Offset.X) / Zoom, (p.Y - Offset.Y) / Zoom); }
        Rect ToView(Rect r) { return new Rect(ToView(r.TopLeft), ToView(r.BottomRight)); }

        void Notify() { InvalidateVisual(); if (Changed != null) Changed(); }

        // ---------- commands ----------

        public void SetTool(Tool t)
        {
            EndText(true);
            Tool = t;
            if (t != Tool.Select) Selected = null;
            UpdateCursor(cursor);
            Notify();
        }

        public void SetColor(Color c)
        {
            if (Tool == Tool.Highlighter) marker = c; else ink = c;
            if (typing != null) { typing.Color = c; input.Foreground = new SolidColorBrush(c); }
            if (Selected != null && Selected.Color != c)
            {
                Doc.Checkpoint();
                Selected.Color = c;
            }
            Notify();
        }

        /// <summary>Scroll wheel: resize the selected mark, or set the size of the current tool.</summary>
        public void Wheel(int steps)
        {
            double value = Math.Max(1, Math.Min(60, Size + steps * Math.Max(1, Math.Round(Size / 12))));
            if (Selected != null)
            {
                if (value == Selected.Size) return;
                // One undo step for a run of scrolling.
                if (lastWheelMark != Selected || Environment.TickCount - lastWheel > 800) Doc.Checkpoint();
                lastWheelMark = Selected; lastWheel = Environment.TickCount;
                Selected.Size = value;
            }
            else sizes[Tool] = value;
            if (typing != null) { typing.Size = value; input.FontSize = Math.Max(11, typing.FontSize * Zoom); }
            Notify();
        }

        public void Undo() { EndText(true); Selected = null; Doc.Undo(); Notify(); }
        public void Redo() { EndText(true); Selected = null; Doc.Redo(); Notify(); }

        public void Delete()
        {
            if (Selected == null) return;
            Doc.Remove(Selected);
            Selected = null;
            Notify();
        }

        public void Select(Rect area)
        {
            area.Intersect(Full);
            Selection = area;
            Picking = false;
            Notify();
        }

        // ---------- pointer ----------

        Point[] Handles(Rect r)
        {
            double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            return new[] { r.TopLeft, new Point(cx, r.Top), r.TopRight, new Point(r.Right, cy), r.BottomRight, new Point(cx, r.Bottom), r.BottomLeft, new Point(r.Left, cy) };
        }

        Point[] MarkHandles(Mark m)
        {
            if (m.Segment) return new[] { m.Points[0], m.Points[m.Points.Count - 1] };
            return m.Resizable ? Handles(m.Bounds) : new Point[0];
        }

        int HandleAt(Point[] points, Point p)
        {
            double reach = 9 * Ui / Zoom;
            for (int i = 0; i < points.Length; i++) if ((points[i] - p).Length <= reach) return i;
            return -1;
        }

        static Rect Stretch(Rect r, int h, Point p)
        {
            double l = r.Left, t = r.Top, rr = r.Right, b = r.Bottom;
            if (h == 0 || h == 6 || h == 7) l = p.X;
            if (h == 2 || h == 3 || h == 4) rr = p.X;
            if (h == 0 || h == 1 || h == 2) t = p.Y;
            if (h == 4 || h == 5 || h == 6) b = p.Y;
            return new Rect(new Point(l, t), new Point(rr, b));
        }

        static Point Snap45(Point from, Point to)
        {
            Vector v = to - from;
            double angle = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 4)) * (Math.PI / 4);
            var dir = new Vector(Math.Cos(angle), Math.Sin(angle));
            return from + dir * (v * dir);
        }

        static Point Pixel(Point p) { return new Point(Math.Floor(p.X), Math.Floor(p.Y)); }

        Rect MonitorAt(Point p)
        {
            foreach (var m in Monitors) if (m.Contains(p)) return m;
            return Monitors.Count > 0 ? Monitors[0] : Full;
        }

        Rect HoverAt(Point p)
        {
            foreach (var w in Windows) if (w.Contains(p)) { var r = w; r.Intersect(Full); return r; }
            return MonitorAt(p);
        }

        Mark MarkAt(Point p)
        {
            for (int i = Doc.Marks.Count - 1; i >= 0; i--) if (Doc.Marks[i].Hit(p, 6 * Ui / Zoom)) return Doc.Marks[i];
            return null;
        }

        public void Down(Point p, bool shift, int clicks)
        {
            if (input != null) { EndText(true); return; }
            start = p; moved = false; drag = Drag.None;
            if (Picking) { drag = Drag.NewSelection; return; }

            // handles of the selected mark, then of the selection
            if (Selected != null)
            {
                int h = HandleAt(MarkHandles(Selected), p);
                if (h >= 0) { BeginMarkDrag(Drag.SizeMark, Selected); handle = h; return; }
            }
            if (SelectionMode && HasSelection)
            {
                int h = HandleAt(Handles(Selection), p);
                if (h >= 0) { drag = Drag.SizeSelection; handle = h; startRect = Selection; return; }
            }

            if (Tool == Tool.Select)
            {
                var m = MarkAt(p);
                if (m != null) { Selected = m; BeginMarkDrag(Drag.MoveMark, m); Notify(); return; }
                Selected = null;
                if (SelectionMode && HasSelection && Selection.Contains(p))
                {
                    if (clicks == 2) { Raise(Confirm); return; }
                    drag = Drag.MoveSelection; startRect = Selection; Notify(); return;
                }
            }
            if (SelectionMode && (!HasSelection || !Selection.Contains(p))) { if (AllowDrag) { drag = Drag.NewSelection; Selected = null; Notify(); } return; }
            if (Tool == Tool.Select) { Notify(); return; }

            if (Tool == Tool.Text) { BeginText(p); return; }
            if (Tool == Tool.Step)
            {
                var step = NewMark(p);
                Doc.Add(step);
                Notify();
                return;
            }
            active = NewMark(p);
            drag = Drag.Draw;
            InvalidateVisual();
        }

        Mark NewMark(Point p)
        {
            var m = new Mark { Kind = Tool, Color = Color, Size = sizes[Tool] };
            m.Points.Add(p);
            return m;
        }

        void BeginMarkDrag(Drag kind, Mark m)
        {
            drag = kind;
            original = m.Clone();
            originalPoints = original.Points;
        }

        public void Move(Point p, bool shift)
        {
            cursor = p; cursorInside = true;
            if (Picking && drag == Drag.None) hover = HoverAt(p);
            if (drag == Drag.None) { UpdateCursor(p); InvalidateVisual(); return; }
            if (!moved && (p - start).Length * Zoom < 3 && drag != Drag.Draw) return;
            bool first = !moved;
            moved = true;
            switch (drag)
            {
                case Drag.NewSelection:
                    if (!AllowDrag) break;
                    var r = new Rect(Pixel(start), Pixel(p));
                    r.Width += 1; r.Height += 1;
                    r.Intersect(Full);
                    Selection = r;
                    break;
                case Drag.MoveSelection:
                    double x = Math.Max(0, Math.Min(Image.PixelWidth - startRect.Width, startRect.X + Math.Round(p.X - start.X)));
                    double y = Math.Max(0, Math.Min(Image.PixelHeight - startRect.Height, startRect.Y + Math.Round(p.Y - start.Y)));
                    Selection = new Rect(x, y, startRect.Width, startRect.Height);
                    break;
                case Drag.SizeSelection:
                    var s = Stretch(startRect, handle, Pixel(p));
                    s.Intersect(Full);
                    if (s.Width >= 1 && s.Height >= 1) Selection = s;
                    break;
                case Drag.Draw:
                    if (active.Freehand && !(shift && active.Points.Count > 0)) active.Points.Add(p);
                    else
                    {
                        Point end = p;
                        if (shift && (active.Segment || active.Freehand)) end = Snap45(active.Points[0], p);
                        if (shift && active.Area)
                        {
                            Vector v = p - active.Points[0];
                            double side = Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
                            end = active.Points[0] + new Vector(v.X < 0 ? -side : side, v.Y < 0 ? -side : side);
                        }
                        // Shift with the pen draws a straight stroke.
                        if (active.Points.Count > 1) active.Points.RemoveRange(1, active.Points.Count - 1);
                        active.Points.Add(end);
                    }
                    break;
                case Drag.MoveMark:
                    if (first) Doc.Checkpoint();
                    Selected.Points = new List<Point>(originalPoints);
                    Selected.Move(p - start);
                    break;
                case Drag.SizeMark:
                    if (first) Doc.Checkpoint();
                    Selected.Points = new List<Point>(originalPoints);
                    if (Selected.Segment)
                    {
                        int i = handle == 0 ? 0 : Selected.Points.Count - 1;
                        Selected.Points[i] = shift ? Snap45(Selected.Points[handle == 0 ? Selected.Points.Count - 1 : 0], p) : p;
                    }
                    else
                    {
                        var to = Stretch(original.Bounds, handle, p);
                        Selected.Fit(original.Bounds, to);
                    }
                    break;
            }
            InvalidateVisual();
        }

        public void Up(Point p, bool shift)
        {
            if (drag == Drag.None) return;
            var kind = drag;
            drag = Drag.None;
            if (kind == Drag.NewSelection)
            {
                if (!moved || !HasSelection)
                {
                    if (!Picking) { InvalidateVisual(); return; }     // a stray click keeps the current area
                    Selection = HoverAt(p);
                }
                Picking = false;
                Notify();
                Raise(Picked);
                return;
            }
            if (kind == Drag.Draw)
            {
                var m = active; active = null;
                if (m.Freehand || (m.Points[0] - m.Points[m.Points.Count - 1]).Length * Zoom > 3) Doc.Add(m);
            }
            Notify();
        }

        static void Raise(Action a) { if (a != null) a(); }

        void UpdateCursor(Point p)
        {
            Cursor c = Picking || Tool != Tool.Select ? Cursors.Cross : Cursors.Arrow;
            if (!Picking)
            {
                var marks = Selected != null ? MarkHandles(Selected) : new Point[0];
                int h = HandleAt(marks, p);
                if (h >= 0) c = Selected.Segment ? Cursors.Cross : ResizeCursor(h);
                else if (SelectionMode && HasSelection && (h = HandleAt(Handles(Selection), p)) >= 0) c = ResizeCursor(h);
                else if (Tool == Tool.Select && (MarkAt(p) != null || (SelectionMode && HasSelection && Selection.Contains(p)))) c = Cursors.SizeAll;
                else if (Tool == Tool.Text) c = Cursors.IBeam;
            }
            Cursor = c;
        }

        static Cursor ResizeCursor(int h)
        {
            if (h == 0 || h == 4) return Cursors.SizeNWSE;
            if (h == 2 || h == 6) return Cursors.SizeNESW;
            return h == 1 || h == 5 ? Cursors.SizeNS : Cursors.SizeWE;
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (e.OriginalSource != this) return;                        // clicks inside the text box
            Focus();
            if (e.ChangedButton == MouseButton.Right) { if (SelectionMode) Raise(Cancel); return; }
            if (e.ChangedButton != MouseButton.Left) return;
            Down(ToImage(e.GetPosition(this)), (Keyboard.Modifiers & ModifierKeys.Shift) != 0, e.ClickCount);
            if (drag != Drag.None) CaptureMouse();
        }
        protected override void OnMouseMove(MouseEventArgs e) { Move(ToImage(e.GetPosition(this)), (Keyboard.Modifiers & ModifierKeys.Shift) != 0); }
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            ReleaseMouseCapture();
            Up(ToImage(e.GetPosition(this)), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        }
        protected override void OnMouseLeave(MouseEventArgs e) { cursorInside = false; InvalidateVisual(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            Wheel(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
        }

        // ---------- keyboard ----------

        static readonly Dictionary<Key, Tool> ToolKeys = new Dictionary<Key, Tool> {
            { Key.V, Tool.Select }, { Key.P, Tool.Pen }, { Key.H, Tool.Highlighter }, { Key.L, Tool.Line }, { Key.A, Tool.Arrow },
            { Key.B, Tool.Box }, { Key.T, Tool.Text }, { Key.N, Tool.Step }, { Key.X, Tool.Pixelate }, { Key.K, Tool.Block } };

        public static string KeyFor(Tool t) { return ToolKeys.First(p => p.Value == t).Key.ToString(); }

        /// <summary>Returns true when the key was used.</summary>
        public bool HandleKey(Key key, ModifierKeys mods)
        {
            if (input != null) return false;
            bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
            if (key == Key.Escape)
            {
                if (Selected != null) { Selected = null; Notify(); } else Raise(Cancel);
                return true;
            }
            if (Picking)
            {
                if (key == Key.F) { Selection = MonitorAt(cursor); Picking = false; Notify(); Raise(Picked); return true; }
                return Arrows(key, shift);
            }
            if (ctrl)
            {
                if (key == Key.Z && shift || key == Key.Y) { Redo(); return true; }
                if (key == Key.Z) { Undo(); return true; }
                return false;
            }
            if (key == Key.Delete || key == Key.Back) { Delete(); return true; }
            if (key == Key.Enter) { Raise(Confirm); return true; }
            Tool t;
            if (ToolKeys.TryGetValue(key, out t)) { SetTool(t); return true; }
            return Arrows(key, shift);
        }

        /// <summary>Arrows nudge the selected mark or the selection; Shift resizes the selection.</summary>
        bool Arrows(Key key, bool shift)
        {
            var v = new Vector(key == Key.Left ? -1 : key == Key.Right ? 1 : 0, key == Key.Up ? -1 : key == Key.Down ? 1 : 0);
            if (v.Length == 0) return false;
            if (Picking) return true;
            if (Selected != null) { Doc.Checkpoint(); Selected.Move(v); }
            else if (SelectionMode && HasSelection)
            {
                var r = Selection;
                if (shift) { r.Width = Math.Max(1, r.Width + v.X); r.Height = Math.Max(1, r.Height + v.Y); r.Intersect(Full); }
                else
                {
                    r.X = Math.Max(0, Math.Min(Image.PixelWidth - r.Width, r.X + v.X));
                    r.Y = Math.Max(0, Math.Min(Image.PixelHeight - r.Height, r.Y + v.Y));
                }
                Selection = r;
            }
            Notify();
            return true;
        }

        // ---------- text ----------

        void BeginText(Point p)
        {
            typing = NewMark(p);
            input = new TextBox
            {
                MinWidth = 40, FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.Bold,
                FontSize = Math.Max(11, typing.FontSize * Zoom), Foreground = new SolidColorBrush(Color), CaretBrush = new SolidColorBrush(Color),
                Background = new SolidColorBrush(Color.FromArgb(Color == Colors.Black ? (byte)180 : (byte)90, (byte)(Color == Colors.Black ? 255 : 0), (byte)(Color == Colors.Black ? 255 : 0), (byte)(Color == Colors.Black ? 255 : 0))),
                BorderThickness = new Thickness(0)
            };
            var v = ToView(p);
            SetLeft(input, v.X - 9); SetTop(input, v.Y - 7);
            input.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; EndText(true); Focus(); }
                else if (e.Key == Key.Escape) { e.Handled = true; EndText(false); Focus(); }
            };
            Children.Add(input);
            var box = input;
            Dispatcher.BeginInvoke(new Action(delegate { box.Focus(); }), System.Windows.Threading.DispatcherPriority.Input);
        }

        public void EndText(bool keep)
        {
            if (input == null) return;
            var box = input; var m = typing;
            input = null; typing = null;
            Children.Remove(box);
            m.Text = box.Text;
            if (keep && m.Text.Trim() != "") Doc.Add(m);
            Notify();
        }

        // ---------- painting ----------

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(SelectionMode ? Brushes.Black : Brushes.Transparent, null, new Rect(RenderSize));
            var view = new MatrixTransform(Zoom, 0, 0, Zoom, Offset.X, Offset.Y);
            dc.PushTransform(view);
            dc.DrawImage(Image, Full);
            if (!SelectionMode) dc.PushClip(new RectangleGeometry(Full));
            foreach (var m in Doc.Marks) m.Draw(dc, Image);
            if (active != null) active.Draw(dc, Image);
            if (!SelectionMode) dc.Pop();
            dc.Pop();

            var accent = new SolidColorBrush(Color.FromRgb(47, 124, 246));
            if (SelectionMode)
            {
                var shown = Picking && drag == Drag.None ? hover : (Picking && !moved ? hover : Selection);
                Geometry dim = new RectangleGeometry(new Rect(RenderSize));
                if (!shown.IsEmpty) dim = new CombinedGeometry(GeometryCombineMode.Exclude, dim, new RectangleGeometry(ToView(shown)));
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)), null, dim);
                if (!shown.IsEmpty)
                {
                    var r = ToView(shown);
                    dc.DrawRectangle(null, new Pen(accent, 2), Rect.Inflate(r, 1, 1));
                    if (!Picking) foreach (var h in Handles(r)) Dot(dc, h, accent);
                    Label(dc, shown.Width + " × " + shown.Height, new Point(r.X, r.Y >= 34 * Ui ? r.Y - 32 * Ui : r.Y + 8 * Ui));
                }
                if (Picking)
                    foreach (var m in Monitors)
                    {
                        var r = ToView(m);
                        Label(dc, (AllowDrag ? "Drag a region  ·  Click a window  ·  F full screen" : "Click a window  ·  F full screen") + "  ·  Esc cancel",
                            new Point(r.X + r.Width / 2, r.Y + 36 * Ui), true);
                    }
            }
            if (Selected != null)
            {
                var b = ToView(Selected.Bounds);
                if (!Selected.Segment) dc.DrawRectangle(null, new Pen(accent, 1) { DashStyle = DashStyles.Dash }, Rect.Inflate(b, 4, 4));
                foreach (var h in MarkHandles(Selected)) Dot(dc, ToView(h), accent);
            }
            DrawBrushPreview(dc);
            if (SelectionMode && cursorInside && (Picking || drag == Drag.SizeSelection)) DrawMagnifier(dc);
        }

        void Dot(DrawingContext dc, Point at, Brush accent) { dc.DrawEllipse(Brushes.White, new Pen(accent, 2), at, 5 * Ui, 5 * Ui); }

        /// <summary>A circle showing the exact stroke thickness at the pointer.</summary>
        void DrawBrushPreview(DrawingContext dc)
        {
            if (Picking || !cursorInside || Selected != null) return;
            if (Tool != Tool.Pen && Tool != Tool.Highlighter && Tool != Tool.Line && Tool != Tool.Arrow && Tool != Tool.Box) return;
            double radius = Math.Max(1, sizes[Tool] * (Tool == Tool.Highlighter ? 5 : 1) * Zoom / 2);
            var at = ToView(cursor);
            var fill = new SolidColorBrush(Color.FromArgb(70, Color.R, Color.G, Color.B));
            dc.DrawEllipse(fill, new Pen(Brushes.White, 1), at, radius, radius);
            dc.DrawEllipse(null, new Pen(Brushes.Black, 1), at, radius + 1, radius + 1);
        }

        void DrawMagnifier(DrawingContext dc)
        {
            const int Pixels = 15;
            int px = (int)Math.Max(0, Math.Min(Image.PixelWidth - 1, cursor.X)), py = (int)Math.Max(0, Math.Min(Image.PixelHeight - 1, cursor.Y));
            int left = Math.Max(0, Math.Min(Image.PixelWidth - Pixels, px - Pixels / 2)), top = Math.Max(0, Math.Min(Image.PixelHeight - Pixels, py - Pixels / 2));
            var color = new byte[4];
            Image.CopyPixels(new Int32Rect(px, py, 1, 1), color, 4, 0);
            double cell = 10 * Ui, side = cell * Pixels;
            var at = ToView(cursor);
            var monitor = ToView(MonitorAt(cursor));
            double x = at.X + 24 * Ui, y = at.Y + 24 * Ui;
            if (x + side > monitor.Right) x = at.X - 24 * Ui - side;
            if (y + side + 30 * Ui > monitor.Bottom) y = at.Y - 54 * Ui - side;
            var box = new Rect(x, y, side, side);
            var zoomed = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(zoomed, BitmapScalingMode.NearestNeighbor);
            using (var g = zoomed.Open()) g.DrawImage(new CroppedBitmap(Image, new Int32Rect(left, top, Pixels, Pixels)), box);
            dc.DrawDrawing(zoomed);
            dc.DrawRectangle(null, new Pen(Brushes.White, 2), box);
            var mark = new Rect(x + (px - left) * cell, y + (py - top) * cell, cell, cell);
            dc.DrawRectangle(null, new Pen(Brushes.Black, 1), Rect.Inflate(mark, 1, 1));
            dc.DrawRectangle(null, new Pen(Brushes.White, 1), mark);
            Label(dc, string.Format("#{0:X2}{1:X2}{2:X2}   {3}, {4}", color[2], color[1], color[0], px, py), new Point(x, y + side + 4 * Ui));
        }

        void Label(DrawingContext dc, string text, Point at, bool center = false)
        {
            var f = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 13 * Ui, Brushes.White, 1.0);
            var r = new Rect(center ? at.X - f.Width / 2 - 10 * Ui : at.X, at.Y, f.Width + 20 * Ui, f.Height + 8 * Ui);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(225, 28, 28, 32)), null, r, 7 * Ui, 7 * Ui);
            dc.DrawText(f, new Point(r.X + 10 * Ui, r.Y + 4 * Ui));
        }
    }
}
