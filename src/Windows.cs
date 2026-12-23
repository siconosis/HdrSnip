using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace HdrSnip
{
    /// <summary>A finished snip and the file it was saved to, if any.</summary>
    class Snip
    {
        public BitmapSource Image;
        public string Path;
    }

    static class Actions
    {
        public static bool Try(Window owner, Action action)
        {
            try { action(); return true; }
            catch (Exception ex)
            {
                if (owner != null) MessageBox.Show(owner, ex.Message, "HdrSnip", MessageBoxButton.OK, MessageBoxImage.Warning);
                else MessageBox.Show(ex.Message, "HdrSnip", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        public static void OpenFolder(string folder)
        {
            System.IO.Directory.CreateDirectory(folder);
            // Full path, so a file named explorer.exe next to HdrSnip is never started instead.
            string explorer = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            System.Diagnostics.Process.Start(explorer, "\"" + folder + "\"");
        }

        public static void SaveSnip(Snip snip, BitmapSource image, Settings settings)
        {
            if (snip.Path == null) snip.Path = Output.NewPath(settings);
            Output.Save(image, snip.Path);
        }
    }

    /// <summary>Markup window for a snip that is already taken.</summary>
    class EditorWindow : Window
    {
        public readonly Surface Surface;
        readonly Snip snip;
        readonly Settings settings;

        public EditorWindow(Snip snip, Settings settings, Action<Snip> pin)
        {
            this.snip = snip; this.settings = settings;
            Theme.Style(this);
            Title = "HdrSnip markup";
            var area = SystemParameters.WorkArea;
            Width = Math.Min(area.Width * 0.85, Math.Max(900, snip.Image.PixelWidth + 80));
            Height = Math.Min(area.Height * 0.85, Math.Max(520, snip.Image.PixelHeight + 170));
            MinWidth = 640; MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            Surface = new Surface(snip.Image) { Margin = new Thickness(16) };
            Surface.Tool = Tool.Arrow;
            var toolbar = new Toolbar(Surface, new FrameworkElement[] {
                Theme.IconButton(Toolbar.PinIcon, "Pin to screen  (Ctrl+P)", delegate { pin(new Snip { Image = Share() }); }),
                Theme.IconButton(Toolbar.CopyIcon, "Copy  (Ctrl+C)", DoCopy),
                Theme.IconButton(Toolbar.SaveIcon, "Save  (Ctrl+S)", delegate { DoSave(); }),
                Theme.IconButton(Toolbar.CheckIcon, "Copy, save and close", delegate { DoCopy(); if (DoSave()) Close(); }) })
            { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 12, 8, 4) };
            var fit = new Viewbox { Child = toolbar, StretchDirection = StretchDirection.DownOnly };
            var dock = new DockPanel();
            DockPanel.SetDock(fit, Dock.Top);
            dock.Children.Add(fit); dock.Children.Add(Surface);
            Content = dock;

            Surface.SizeChanged += delegate { Layout(); };
            Surface.Cancel += delegate { Close(); };
            Surface.Confirm += delegate { DoCopy(); };
            Loaded += delegate { Layout(); Surface.Focus(); };
            PreviewKeyDown += (s, e) =>
            {
                if (Surface.Typing) return;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                var mods = Keyboard.Modifiers;
                if ((mods & ModifierKeys.Control) != 0)
                {
                    if (key == Key.C) { DoCopy(); e.Handled = true; return; }
                    if (key == Key.S) { DoSave(); e.Handled = true; return; }
                    if (key == Key.P) { pin(new Snip { Image = Share() }); e.Handled = true; return; }
                }
                e.Handled = Surface.HandleKey(key, mods);
            };
        }

        /// <summary>Centered; shrunk to fit, never enlarged.</summary>
        void Layout()
        {
            double w = Surface.ActualWidth, h = Surface.ActualHeight, iw = snip.Image.PixelWidth, ih = snip.Image.PixelHeight;
            if (w <= 0 || h <= 0) return;
            var source = PresentationSource.FromVisual(this);
            double pixel = source == null ? 1 : 1 / source.CompositionTarget.TransformToDevice.M11;   // unit size of 100% zoom
            Surface.Zoom = Math.Min(pixel, Math.Min(w / iw, h / ih));
            Surface.Offset = new Vector(Math.Round((w - iw * Surface.Zoom) / 2), Math.Round((h - ih * Surface.Zoom) / 2));
            RenderOptions.SetBitmapScalingMode(Surface, Surface.Zoom < pixel - 0.001 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
            Surface.InvalidateVisual();
        }

        BitmapSource Result() { Surface.EndText(true); return Surface.Doc.Render(Surface.Image, Surface.Crop); }
        void DoCopy() { Actions.Try(this, delegate { Output.Copy(Share()); }); }

        /// <summary>
        /// The marked-up picture, for copying or pinning. A file already saved for this snip is updated first,
        /// so something blacked out here does not stay readable on disk.
        /// </summary>
        internal BitmapSource Share()
        {
            var result = Result();
            if (Surface.Doc.Dirty && snip.Path != null) Actions.Try(this, delegate { Output.Save(result, snip.Path); Surface.Doc.Dirty = false; });
            return result;
        }
        bool DoSave()
        {
            if (!Actions.Try(this, delegate { Actions.SaveSnip(snip, Result(), settings); })) return false;
            Surface.Doc.Dirty = false;
            return true;
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            Surface.EndText(true);
            if (Surface.Doc.Dirty && Surface.Doc.Marks.Count > 0)
            {
                var r = MessageBox.Show(this, "Save your markup to this snip?", "HdrSnip", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel || (r == MessageBoxResult.Yes && !DoSave())) e.Cancel = true;
            }
            base.OnClosing(e);
        }
    }

    /// <summary>Thumbnail in the corner after a snip. It never takes keyboard focus.</summary>
    class PreviewWindow : Window
    {
        readonly System.Windows.Threading.DispatcherTimer timer = new System.Windows.Threading.DispatcherTimer();

        public PreviewWindow(Snip snip, System.Drawing.Rectangle screenArea, string note, bool animate, Action edit, Action pin)
        {
            Theme.Style(this);
            Title = "HdrSnip preview";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = -20000;
            SizeToContent = SizeToContent.Height; Width = 340;

            var image = new Image { Source = snip.Image, MaxHeight = 180, MaxWidth = 300, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Cursor = Cursors.Hand };
            image.MouseLeftButtonUp += delegate { Close(); edit(); };
            var text = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Theme.Muted, Margin = new Thickness(0, 8, 0, 8) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(Theme.IconButton("M4,20 L5,15 L16,4 L20,8 L9,19 Z M14,6 L18,10", "Mark up", delegate { Close(); edit(); }));
            buttons.Children.Add(Theme.IconButton(Toolbar.PinIcon, "Pin to screen", delegate { Close(); pin(); }));
            buttons.Children.Add(Theme.IconButton(Toolbar.CloseIcon, "Dismiss", Close));
            var stack = new StackPanel { Margin = new Thickness(16, 16, 16, 10) };
            stack.Children.Add(image); stack.Children.Add(text); stack.Children.Add(buttons);
            Content = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(1), Child = stack };

            timer.Interval = TimeSpan.FromSeconds(6);
            timer.Tick += delegate { Close(); };
            MouseEnter += delegate { timer.Stop(); };
            MouseLeave += delegate { timer.Start(); };
            Closed += delegate { timer.Stop(); };

            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x08000080);    // no-activate tool window
            };
            ContentRendered += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                var wa = System.Windows.Forms.Screen.FromRectangle(screenArea).WorkingArea;
                double scale = Native.ScaleAt(wa.Right - 10, wa.Bottom - 10);
                int w = (int)(ActualWidth * scale), hh = (int)(ActualHeight * scale), margin = (int)(16 * scale);
                Native.SetWindowPos(h, new IntPtr(-1), wa.Right - w - margin, wa.Bottom - hh - margin, 0, 0, 0x11);
                if (animate) ((FrameworkElement)Content).BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
                timer.Start();
            };
        }
    }

    /// <summary>A snip floating on top of other windows.</summary>
    class PinWindow : Window
    {
        double zoom = 1;
        readonly BitmapSource image;

        public PinWindow(Snip snip, System.Drawing.Point at, Settings settings)
        {
            image = snip.Image;
            Theme.Style(this);
            Title = "HdrSnip pin";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = -20000;
            var view = new Image { Source = image, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
            Content = new Border { BorderBrush = Theme.Accent, BorderThickness = new Thickness(1), Child = view };
            ToolTip = "Drag to move  ·  Scroll to resize  ·  Double-click or Esc to close";

            var menu = new ContextMenu();
            Add(menu, "Copy", delegate { Actions.Try(this, delegate { Output.Copy(image); }); });
            Add(menu, "Save", delegate { Actions.Try(this, delegate { Actions.SaveSnip(snip, image, settings); }); });
            Add(menu, "Actual size", delegate { zoom = 1; Resize(); });
            Add(menu, "Close", Close);
            ContextMenu = menu;

            MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) Close(); else DragMove(); };
            MouseWheel += (s, e) => { zoom = Math.Max(0.1, Math.Min(5, zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1))); Resize(); };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            Loaded += delegate
            {
                Resize();
                Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), at.X - 1, at.Y - 1, 0, 0, 0x1);
                Resize();
            };
            DpiChanged += delegate { Dispatcher.BeginInvoke(new Action(Resize)); };
        }

        static void Add(ContextMenu menu, string text, Action run)
        {
            var item = new MenuItem { Header = text, Foreground = Brushes.Black };
            item.Click += delegate { run(); };
            menu.Items.Add(item);
        }

        /// <summary>100% means one image pixel per screen pixel.</summary>
        void Resize()
        {
            var source = PresentationSource.FromVisual(this);
            double dpi = source == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
            Width = Math.Max(24, image.PixelWidth * zoom / dpi + 2);
            Height = Math.Max(24, image.PixelHeight * zoom / dpi + 2);
        }
    }
}
