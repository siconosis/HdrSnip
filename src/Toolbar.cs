using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace HdrSnip
{
    /// <summary>Floating toolbar: tools, colors, size, undo and the caller's own commands.</summary>
    class Toolbar : Border
    {
        static readonly Dictionary<Tool, string> Icons = new Dictionary<Tool, string> {
            { Tool.Select, "M6,3 L6,18 L10,14.5 L12.5,20.5 L15.5,19.2 L13,13.5 L18.5,13.5 Z" },
            { Tool.Pen, "M4,20 L5,15 L16,4 L20,8 L9,19 Z M14,6 L18,10" },
            { Tool.Highlighter, "M9,15 L6,12 L15,3 L21,9 L12,18 Z M6,12 L5,17 L7,19 L12,18 M3,22 H21" },
            { Tool.Line, "M5,19 L19,5" },
            { Tool.Arrow, "M5,19 L19,5 M9,5 H19 V15" },
            { Tool.Box, "M4,6 H20 V18 H4 Z" },
            { Tool.Text, "M5,7 V4 H19 V7 M12,4 V20 M9,20 H15" },
            { Tool.Step, "M12,3 A9,9 0 1 1 11.9,3 Z M10,9.5 L12.5,7.5 V16.5" },
            { Tool.Pixelate, "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z" },
            { Tool.Block, "M4,7 H20 V17 H4 Z M7,7 L4,10 M12,7 L4,15 M17,7 L7,17 M20,9 L12,17 M20,14 L17,17" } };

        public const string UndoIcon = "M9,5 L4,10 L9,15 M4,10 H14 C22,10 22,20 14,20 H10";
        public const string RedoIcon = "M15,5 L20,10 L15,15 M20,10 H10 C2,10 2,20 10,20 H14";
        public const string PinIcon = "M9,3 H15 L14,10 L18,14 H6 L10,10 Z M12,14 V21";
        public const string SaveIcon = "M4,4 H16 L20,8 V20 H4 Z M8,4 V9 H15 V4 M8,20 V13 H16 V20";
        public const string CopyIcon = "M9,9 H20 V20 H9 Z M15,9 V4 H4 V15 H9";
        public const string CheckIcon = "M4,13 L9,18 L20,6";
        public const string CloseIcon = "M6,6 L18,18 M18,6 L6,18";

        public Toolbar(Surface surface, IEnumerable<FrameworkElement> commands)
        {
            Background = Theme.Panel; BorderBrush = Theme.Line; BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(12); Padding = new Thickness(6, 4, 6, 4);
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.4, Color = Colors.Black };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            Child = row;

            var tools = new Dictionary<Tool, Button>();
            foreach (var pair in Icons)
            {
                Tool t = pair.Key;
                string name = t == Tool.Block ? "Black out" : t == Tool.Step ? "Numbered step" : t.ToString();
                var b = Theme.IconButton(pair.Value, name + "  (" + Surface.KeyFor(t) + ")", delegate { surface.SetTool(t); });
                tools[t] = b;
                row.Children.Add(b);
            }
            row.Children.Add(Divider());

            var dots = new List<KeyValuePair<Color, Ellipse>>();
            foreach (var c in Surface.Colors6)
            {
                Color color = c;
                var dot = new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(color) };
                var b = new Button { Content = dot, Style = (Style)Theme.Resources["Icon"], Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
                b.Click += delegate { surface.SetColor(color); };
                dots.Add(new KeyValuePair<Color, Ellipse>(color, dot));
                row.Children.Add(b);
            }

            var size = new TextBlock
            {
                Width = 30, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = Theme.Muted, ToolTip = "Size: scroll the mouse wheel to change it", Background = Brushes.Transparent
            };
            size.MouseWheel += (s, e) => { surface.Wheel(e.Delta > 0 ? 1 : -1); e.Handled = true; };
            row.Children.Add(size);
            row.Children.Add(Divider());

            var undo = Theme.IconButton(UndoIcon, "Undo  (Ctrl+Z)", surface.Undo);
            var redo = Theme.IconButton(RedoIcon, "Redo  (Ctrl+Y)", surface.Redo);
            row.Children.Add(undo); row.Children.Add(redo);
            row.Children.Add(Divider());
            foreach (var c in commands) row.Children.Add(c);

            Action refresh = delegate
            {
                foreach (var p in tools) p.Value.Background = p.Key == surface.Tool ? (Brush)Theme.Accent : Brushes.Transparent;
                foreach (var p in tools) p.Value.Content = Theme.Icon(Icons[p.Key], p.Key == surface.Tool ? Brushes.White : (Brush)Theme.Text, false);
                Color current = surface.Selected != null ? surface.Selected.Color : surface.Color;
                foreach (var d in dots)
                {
                    bool on = d.Key == current;
                    d.Value.Stroke = on ? Theme.Accent : Theme.Line;
                    d.Value.StrokeThickness = on ? 3 : 1;
                }
                size.Text = surface.Size.ToString("0");
                undo.IsEnabled = surface.Doc.CanUndo; redo.IsEnabled = surface.Doc.CanRedo;
            };
            surface.Changed += refresh;
            refresh();
        }

        static FrameworkElement Divider()
        {
            return new Rectangle { Width = 1, Height = 22, Fill = Theme.Line, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        }
    }
}
