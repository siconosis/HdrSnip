using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: System.Reflection.AssemblyTitle("HdrSnip")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]

namespace HdrSnip
{
    enum AfterSnip { Tools, Preview, Editor, Copy }
    enum SnipMode { Region, Window, Full, Repeat }

    struct Hotkey
    {
        public ModifierKeys Mods;
        public Key Key;
        public bool IsEmpty { get { return Key == Key.None; } }

        public override string ToString()
        {
            if (IsEmpty) return "";
            string s = "";
            if ((Mods & ModifierKeys.Control) != 0) s += "Ctrl+";
            if ((Mods & ModifierKeys.Alt) != 0) s += "Alt+";
            if ((Mods & ModifierKeys.Shift) != 0) s += "Shift+";
            if ((Mods & ModifierKeys.Windows) != 0) s += "Win+";
            return s + KeyName(Key);
        }

        static string KeyName(Key k)
        {
            if (k == Key.Snapshot) return "Print Screen";
            if (k >= Key.D0 && k <= Key.D9) return ((char)('0' + (k - Key.D0))).ToString();
            return k.ToString();
        }

        public static Hotkey Parse(string text)
        {
            var h = new Hotkey();
            if (string.IsNullOrEmpty(text)) return h;
            foreach (string raw in text.Split('+'))
            {
                string part = raw.Trim();
                if (part == "Ctrl") h.Mods |= ModifierKeys.Control;
                else if (part == "Alt") h.Mods |= ModifierKeys.Alt;
                else if (part == "Shift") h.Mods |= ModifierKeys.Shift;
                else if (part == "Win") h.Mods |= ModifierKeys.Windows;
                else if (part == "Print Screen") h.Key = Key.Snapshot;
                else if (part.Length == 1 && part[0] >= '0' && part[0] <= '9') h.Key = Key.D0 + (part[0] - '0');
                else { Key k; if (Enum.TryParse(part, out k)) h.Key = k; }
            }
            return h;
        }

        /// <summary>A plain letter as a global hotkey would swallow typing, so require a modifier.</summary>
        public bool IsAllowed
        {
            get
            {
                if (IsEmpty) return true;
                if (Key == Key.Snapshot || (Key >= Key.F1 && Key <= Key.F24)) return true;
                return (Mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0;
            }
        }
    }

    class Settings
    {
        public static readonly string[] HotkeyActions = { "Region", "Window", "Full screen", "Repeat last region" };

        public string Theme = "System";          // System, Dark, Light
        public bool Sound = false;
        public bool Animations = true;
        public Hotkey[] Hotkeys = { Hotkey.Parse("Ctrl+Alt+S"), new Hotkey(), new Hotkey(), Hotkey.Parse("Ctrl+Alt+R") };
        public string Folder = DefaultFolder;
        public string Pattern = "HdrSnip {yyyy-MM-dd HHmmss}";
        public string Format = "png";            // png, jpg
        public bool AutoSave = true;
        public AfterSnip After = AfterSnip.Tools;
        public bool ClipHighlights;
        public System.Drawing.Rectangle LastRect;
        public bool Checked;                     // the first-run system check has been shown
        public string Path;

        public static string DefaultFolder
        {
            get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots"); }
        }

        public static Settings Load(string path)
        {
            var s = new Settings { Path = path };
            if (!File.Exists(path)) return s;
            string[] lines;
            try { lines = File.ReadAllLines(path); } catch (IOException) { return s; }
            foreach (string line in lines)
            {
                int i = line.IndexOf('=');
                if (i < 0) { if (line.Trim() != "") s.Hotkeys[0] = Hotkey.Parse(line.Trim()); continue; }   // version 1 file
                string k = line.Substring(0, i), v = line.Substring(i + 1);
                if (k == "theme") s.Theme = v;
                else if (k == "sound") s.Sound = v == "1";
                else if (k == "animations") s.Animations = v == "1";
                else if (k.StartsWith("hotkey")) { int n; if (int.TryParse(k.Substring(6), out n) && n >= 0 && n < s.Hotkeys.Length) s.Hotkeys[n] = Hotkey.Parse(v); }
                else if (k == "folder" && v != "") s.Folder = v;
                else if (k == "pattern" && v != "") s.Pattern = v;
                else if (k == "format") s.Format = v == "jpg" ? "jpg" : "png";
                else if (k == "autosave") s.AutoSave = v == "1";
                else if (k == "after") { AfterSnip a; if (Enum.TryParse(v, out a)) s.After = a; }
                else if (k == "clip") s.ClipHighlights = v == "1";
                else if (k == "checked") s.Checked = v == "1";
                else if (k == "last")
                {
                    string[] p = v.Split(',');
                    int x, y, w, h;
                    if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
                        s.LastRect = new System.Drawing.Rectangle(x, y, w, h);
                }
            }
            return s;
        }

        public void Save()
        {
            if (Path == null) return;
            var l = new List<string>
            {
                "theme=" + Theme, "sound=" + (Sound ? 1 : 0), "animations=" + (Animations ? 1 : 0),
                "folder=" + Folder, "pattern=" + Pattern, "format=" + Format, "autosave=" + (AutoSave ? 1 : 0),
                "after=" + After, "clip=" + (ClipHighlights ? 1 : 0), "checked=" + (Checked ? 1 : 0),
                string.Format("last={0},{1},{2},{3}", LastRect.X, LastRect.Y, LastRect.Width, LastRect.Height)
            };
            for (int i = 0; i < Hotkeys.Length; i++) l.Add("hotkey" + i + "=" + Hotkeys[i]);
            File.WriteAllLines(Path, l.ToArray());
        }
    }

    static class Output
    {
        /// <summary>Text in {braces} is a date/time format; characters Windows forbids are replaced.</summary>
        public static string FileName(string pattern, DateTime now)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < pattern.Length; i++)
            {
                int end = pattern[i] == '{' ? pattern.IndexOf('}', i + 1) : -1;
                if (end > i + 1)
                {
                    string f = pattern.Substring(i + 1, end - i - 1);
                    try { sb.Append(now.ToString(f.Length == 1 ? "%" + f : f, CultureInfo.InvariantCulture)); }
                    catch (FormatException) { sb.Append(f); }
                    i = end;
                }
                else sb.Append(pattern[i]);
            }
            string name = sb.ToString();
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            name = name.Trim(' ', '.');
            return name == "" ? "HdrSnip" : name;
        }

        public static string NewPath(Settings s)
        {
            Directory.CreateDirectory(s.Folder);
            string stem = System.IO.Path.Combine(s.Folder, FileName(s.Pattern, DateTime.Now)), ext = "." + s.Format, path = stem + ext;
            for (int i = 2; File.Exists(path); i++) path = stem + " (" + i + ")" + ext;
            return path;
        }

        static byte[] Encode(BitmapSource b, bool jpg)
        {
            BitmapEncoder enc = jpg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 93 } : new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(b));
            using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
        }

        public static void Save(BitmapSource b, string path)
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            // Encode first, so a failure never damages an existing file.
            File.WriteAllBytes(path, Encode(b, ext == ".jpg" || ext == ".jpeg"));
        }

        public static void Copy(BitmapSource b)
        {
            var d = new DataObject();
            d.SetImage(b);
            d.SetData("PNG", new MemoryStream(Encode(b, false)), false);
            for (int attempt = 1; ; attempt++)
            {
                try { Clipboard.SetDataObject(d, true); return; }
                catch (COMException) { if (attempt == 8) throw; System.Threading.Thread.Sleep(80); }
            }
        }

        public static BitmapSource FromBitmap(System.Drawing.Bitmap bmp)
        {
            var bits = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                var s = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgr32, null, bits.Scan0, bits.Stride * bmp.Height, bits.Stride);
                s.Freeze();
                return s;
            }
            finally { bmp.UnlockBits(bits); }
        }
    }

    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool Enabled
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("HdrSnip") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("HdrSnip", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
                    else k.DeleteValue("HdrSnip", false);
            }
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        public static double ScaleAt(int x, int y)
        {
            uint dx, dy;
            var mon = MonitorFromPoint(new POINT { X = x, Y = y }, 2);
            return GetDpiForMonitor(mon, 0, out dx, out dy) == 0 && dx > 0 ? dx / 96.0 : 1;
        }

        public static System.Drawing.Point Cursor { get { POINT p; GetCursorPos(out p); return new System.Drawing.Point(p.X, p.Y); } }
    }
}
