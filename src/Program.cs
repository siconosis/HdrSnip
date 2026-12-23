using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Threading;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using Drawing = System.Drawing;

// Load Windows libraries only from System32, never from the folder the app was started in.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace HdrSnip
{
    class HotkeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        readonly Action<int> pressed;
        public HotkeyWindow(Action<int> pressed) { this.pressed = pressed; CreateHandle(new CreateParams()); }

        public bool Set(int id, Hotkey k)
        {
            UnregisterHotKey(Handle, id + 1);
            if (k.IsEmpty) return true;
            // ModifierKeys has the same bit values as the Win32 MOD_ flags; 0x4000 stops auto-repeat.
            return RegisterHotKey(Handle, id + 1, (uint)k.Mods | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(k.Key));
        }
        public void Clear() { for (int i = 0; i < Settings.HotkeyActions.Length; i++) UnregisterHotKey(Handle, i + 1); }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x0312) pressed((int)m.WParam - 1); else base.WndProc(ref m); }
        public void Dispose() { Clear(); DestroyHandle(); }
    }

    class TrayApp : IDisposable
    {
        readonly Settings settings;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly HotkeyWindow hotkeys;
        readonly DispatcherTimer delay = new DispatcherTimer();
        readonly ToolStripMenuItem[] items = new ToolStripMenuItem[Settings.HotkeyActions.Length];
        PreviewWindow preview;
        SettingsWindow settingsWindow;
        CheckWindow checkWindow;
        SnipMode pending;
        bool busy;

        public TrayApp()
        {
            settings = Settings.Load(Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location), "settings.ini"));
            Theme.Apply(settings.Theme);
            ToneMapper.ClipHighlights = settings.ClipHighlights;
            hotkeys = new HotkeyWindow(id => { delay.Stop(); Take((SnipMode)id); });
            delay.Tick += delegate { delay.Stop(); Take(pending); };

            var menu = new ContextMenuStrip();
            string[] names = { "Snip region", "Snip window", "Snip full screen", "Repeat last region" };
            for (int i = 0; i < names.Length; i++)
            {
                SnipMode mode = (SnipMode)i;
                // The short wait lets this menu close before the screen is captured.
                items[i] = new ToolStripMenuItem(names[i], null, delegate { After(300, mode); });
                menu.Items.Add(items[i]);
            }
            var delays = new ToolStripMenuItem("Snip after");
            foreach (int s in new[] { 3, 5, 10 }) { int sec = s; delays.DropDownItems.Add(s + " seconds", null, delegate { After(sec * 1000, SnipMode.Region); }); }
            menu.Items.Add(delays);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Open screenshots folder", null, delegate { Actions.Try(null, delegate { Actions.OpenFolder(settings.Folder); }); });
            menu.Items.Add("Settings…", null, delegate { OpenSettings(); });
            menu.Items.Add("System check…", null, delegate { OpenCheck(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Exit(); });

            tray.Icon = MakeIcon();
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) After(150, SnipMode.Region); };
            tray.MouseDoubleClick += (s, e) => { delay.Stop(); };
            tray.Visible = true;

            string failed = Register();
            // On first run the system check reports hotkey clashes; afterwards a balloon does.
            if (!settings.Checked) Dispatcher.CurrentDispatcher.BeginInvoke(new Action(OpenCheck), DispatcherPriority.ApplicationIdle);
            else if (failed != "") Tell(failed + " is already used by another app. Change it in Settings.");
        }

        void OpenCheck()
        {
            try
            {
                if (checkWindow == null)
                {
                    checkWindow = new CheckWindow(Precheck.Run(settings, Register()));
                    checkWindow.Closed += delegate { checkWindow = null; };
                    checkWindow.Show();
                    settings.Checked = true;
                    settings.Save();
                }
                checkWindow.Activate();
            }
            catch (Exception ex) { Tell("System check failed: " + ex.Message); }     // never stop the tray app
        }

        static Drawing.Icon MakeIcon()
        {
            using (var b = new Drawing.Bitmap(32, 32))
            {
                using (var g = Drawing.Graphics.FromImage(b))
                using (var p = new Drawing.Pen(Drawing.Color.White, 3))
                using (var round = new Drawing.Drawing2D.GraphicsPath())
                {
                    g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    round.AddArc(0, 0, 14, 14, 180, 90); round.AddArc(17, 0, 14, 14, 270, 90); round.AddArc(17, 17, 14, 14, 0, 90); round.AddArc(0, 17, 14, 14, 90, 90);
                    round.CloseFigure();
                    using (var fill = new Drawing.SolidBrush(Drawing.Color.FromArgb(47, 124, 246))) g.FillPath(fill, round);
                    g.DrawLines(p, new[] { new Drawing.Point(7, 13), new Drawing.Point(7, 7), new Drawing.Point(13, 7) });
                    g.DrawLines(p, new[] { new Drawing.Point(24, 18), new Drawing.Point(24, 24), new Drawing.Point(18, 24) });
                    g.FillEllipse(Drawing.Brushes.Gold, 11, 11, 9, 9);
                }
                return Drawing.Icon.FromHandle(b.GetHicon());
            }
        }

        /// <summary>Registers all hotkeys; returns the ones that another app holds.</summary>
        string Register()
        {
            var failed = new List<string>();
            for (int i = 0; i < settings.Hotkeys.Length; i++)
            {
                bool ok = hotkeys.Set(i, settings.Hotkeys[i]);
                if (!ok) failed.Add(settings.Hotkeys[i].ToString());
                items[i].ShortcutKeyDisplayString = ok ? settings.Hotkeys[i].ToString() : "";
            }
            tray.Text = settings.Hotkeys[0].IsEmpty ? "HdrSnip" : "HdrSnip (" + settings.Hotkeys[0] + ")";
            return string.Join(", ", failed.ToArray());
        }

        void Tell(string text) { tray.ShowBalloonTip(6000, "HdrSnip", text, ToolTipIcon.Warning); }
        void After(int ms, SnipMode mode) { delay.Stop(); pending = mode; delay.Interval = TimeSpan.FromMilliseconds(ms); delay.Start(); }

        public void OpenSettings()
        {
            if (settingsWindow == null)
            {
                settingsWindow = new SettingsWindow(settings, delegate { Register(); }, suspend => { if (suspend) { hotkeys.Clear(); return ""; } return Register(); });
                settingsWindow.Closed += delegate { settingsWindow = null; };
                settingsWindow.Show();
            }
            settingsWindow.Activate();
        }

        void Take(SnipMode mode)
        {
            if (busy) return;
            busy = true;
            try
            {
                if (preview != null) { preview.Close(); preview = null; Wait(80); }
                var desk = Desktop.Capture();
                var after = settings.After;
                Drawing.Rectangle area = Drawing.Rectangle.Empty;
                if (mode == SnipMode.Full)
                {
                    var at = Native.Cursor;
                    foreach (var m in desk.Monitors) if (m.Contains(at)) area = m;
                }
                else if (mode == SnipMode.Repeat) area = Drawing.Rectangle.Intersect(settings.LastRect, desk.Bounds);

                if (area.Width > 0 && area.Height > 0)
                {
                    var r = desk.Local(area);
                    var image = new Document().Render(desk.Image, new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height));
                    Finish(image, area, SnipAction.Instant, after == AfterSnip.Tools ? AfterSnip.Preview : after, desk.Warning);
                    return;
                }
                var overlay = new OverlayWindow(desk, WindowFinder.List(), mode, after);
                overlay.ShowDialog();
                if (overlay.Result == SnipAction.Cancel) return;
                var crop = overlay.Surface.Crop;
                var picked = overlay.Surface.Doc.Render(desk.Image, crop);
                var screen = new Drawing.Rectangle(crop.X + desk.Bounds.X, crop.Y + desk.Bounds.Y, crop.Width, crop.Height);
                Finish(picked, screen, overlay.Result, after, desk.Warning);
            }
            catch (Exception ex) { Tell("Snip failed: " + ex.Message); }
            finally { busy = false; }
        }

        static void Wait(int ms)
        {
            var frame = new DispatcherFrame();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += delegate { t.Stop(); frame.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(frame);
        }

        void Finish(System.Windows.Media.Imaging.BitmapSource image, Drawing.Rectangle area, SnipAction action, AfterSnip after, string warning)
        {
            settings.LastRect = area;
            try { settings.Save(); } catch (Exception) { }
            if (warning != null) Tell(warning);
            if (settings.Sound) Click();

            var snip = new Snip { Image = image };
            string problem = null;
            if (settings.AutoSave || action == SnipAction.Save)
                try { Actions.SaveSnip(snip, image, settings); } catch (Exception ex) { snip.Path = null; problem = "Not saved to a file: " + ex.Message; }
            bool copied = true;
            try { Output.Copy(image); } catch (Exception) { copied = false; }
            if (!copied) problem = "The clipboard was busy, so nothing was copied. " + (problem ?? "");
            if (problem != null) Tell(problem);

            if (action == SnipAction.Pin) { Pin(snip, area.Location); return; }
            if (action == SnipAction.Instant && after == AfterSnip.Editor) { Edit(snip); return; }
            if (action == SnipAction.Instant && after == AfterSnip.Copy) return;
            string note = problem ?? (snip.Path != null ? "Copied and saved. Click to mark up." : "Copied. Click to mark up.");
            preview = new PreviewWindow(snip, area, note, settings.Animations, delegate { Edit(snip); }, delegate { Pin(snip, area.Location); });
            preview.Show();
        }

        void Edit(Snip snip)
        {
            var editor = new EditorWindow(snip, settings, p => Pin(p, Drawing.Point.Add(Native.Cursor, new Drawing.Size(20, 20))));
            editor.Show();
            editor.Activate();
        }

        void Pin(Snip snip, Drawing.Point at)
        {
            var pin = new PinWindow(snip, at, settings);
            pin.Show();
            pin.Activate();
        }

        /// <summary>A short soft tick, generated here so no sound file is needed.</summary>
        static void Click()
        {
            const int rate = 22050, count = 900;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write("RIFF".ToCharArray()); w.Write(36 + count * 2); w.Write("WAVEfmt ".ToCharArray());
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(count * 2);
            for (int i = 0; i < count; i++) w.Write((short)(6000 * Math.Sin(i * 0.55) * Math.Exp(-i / 130.0)));
            ms.Position = 0;
            new System.Media.SoundPlayer(ms).Play();
        }

        void Exit()
        {
            // Editors may ask to save, and the user may say "cancel".
            foreach (var w in Application.Current.Windows.OfType<EditorWindow>().ToList())
            {
                w.Close();
                if (Application.Current.Windows.OfType<EditorWindow>().Contains(w)) return;
            }
            Application.Current.Shutdown();
        }

        public void Dispose() { tray.Visible = false; tray.Dispose(); hotkeys.Dispose(); delay.Stop(); }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length >= 2 && args[0] == "--selftest") return SelfTest.Run(args[1], args.Length > 2 ? args[2] : "all");
            bool first;
            using (var one = new Mutex(true, "HdrSnip.SingleInstance", out first))
            {
                if (!first) return 0;
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { MessageBox.Show(e.Exception.Message, "HdrSnip"); e.Handled = true; };
                using (var trayApp = new TrayApp()) app.Run();
            }
            return 0;
        }
    }
}
