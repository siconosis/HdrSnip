using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace HdrSnip
{
    /// <summary>One monitor's captured image, already converted to normal sRGB colors.</summary>
    class MonitorShot : IDisposable
    {
        public string Device;
        public Rectangle Bounds;     // physical pixels, virtual-desktop coordinates
        public Bitmap Image;
        public bool Hdr;
        public double WhiteNits;     // SDR white level in use on this monitor
        public string Source;        // which capture path produced the image
        public string Warning;       // set when colors cannot be guaranteed
        public void Dispose() { if (Image != null) Image.Dispose(); }
    }

    class ColorState { public bool Hdr; public bool? HdrSupported; public uint WhiteRaw; public string Name; }   // WhiteRaw: 1000 = 80 nits; null = unknown

    /// <summary>Reads HDR mode and SDR white level for each display.</summary>
    static class DisplayInfo
    {
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] pathArray, ref uint modes, byte[] modeArray, IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(byte[] packet);

        static byte[] Query(int type, int size, byte[] paths, int adapterOffset, int idOffset, out bool ok)
        {
            byte[] b = new byte[size];
            BitConverter.GetBytes(type).CopyTo(b, 0);
            BitConverter.GetBytes(size).CopyTo(b, 4);
            Array.Copy(paths, adapterOffset, b, 8, 8);
            Array.Copy(paths, idOffset, b, 16, 4);
            ok = DisplayConfigGetDeviceInfo(b) == 0;
            return b;
        }

        public static Dictionary<string, ColorState> Read()
        {
            var result = new Dictionary<string, ColorState>(StringComparer.OrdinalIgnoreCase);
            uint p, m;
            if (GetDisplayConfigBufferSizes(2, out p, out m) != 0) return result;
            byte[] paths = new byte[p * 72], modes = new byte[m * 64];
            if (QueryDisplayConfig(2, ref p, paths, ref m, modes, IntPtr.Zero) != 0) return result;
            for (int i = 0; i < p; i++)
            {
                int s = i * 72, t = s + 20;
                bool ok;
                byte[] name = Query(1, 84, paths, s, s + 8, out ok);
                if (!ok) continue;
                string device = Encoding.Unicode.GetString(name, 20, 64);
                int end = device.IndexOf('\0');
                if (end >= 0) device = device.Substring(0, end);

                var state = new ColorState();
                byte[] c2 = Query(15, 36, paths, t, t + 8, out ok);     // Windows 11 24H2 and later
                if (ok)
                {
                    state.Hdr = BitConverter.ToUInt32(c2, 32) == 2;                    // active color mode is HDR
                    state.HdrSupported = (BitConverter.ToUInt32(c2, 20) & 16) != 0;     // highDynamicRangeSupported
                }
                else
                {
                    byte[] c1 = Query(9, 32, paths, t, t + 8, out ok);
                    uint v = BitConverter.ToUInt32(c1, 20);
                    state.Hdr = ok && (v & 2) != 0 && (v & 4) == 0;
                    if (ok) state.HdrSupported = (v & 1) != 0 && (v & 4) == 0;
                }
                byte[] w = Query(11, 24, paths, t, t + 8, out ok);
                state.WhiteRaw = ok ? BitConverter.ToUInt32(w, 20) : 0;
                byte[] target = Query(2, 420, paths, t, t + 8, out ok);
                if (ok) state.Name = Encoding.Unicode.GetString(target, 36, 128).Split('\0')[0];
                result[device] = state;
            }
            return result;
        }
    }

    /// <summary>Converts linear scRGB half-floats to 8-bit sRGB.</summary>
    class ToneMapper
    {
        readonly float[] linear = new float[65536];  // half bits -> value where 1.0 = SDR white
        readonly byte[] direct = new byte[65536];    // half bits -> final sRGB byte
        static readonly byte[] encode = BuildEncode();

        static double ToSrgb(double v)
        {
            return v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
        }

        static byte[] BuildEncode()
        {
            var t = new byte[65536];
            for (int i = 0; i < t.Length; i++) t[i] = (byte)(ToSrgb(i / 65535.0) * 255 + 0.5);
            return t;
        }

        static double HalfToDouble(int h)
        {
            int e = (h >> 10) & 31, f = h & 1023;
            double v = e == 0 ? f * Math.Pow(2, -24)
                     : e == 31 ? (f == 0 ? 65504 : 0)
                     : (1 + f / 1024.0) * Math.Pow(2, e - 15);
            return (h & 0x8000) != 0 ? -v : v;
        }

        /// <summary>When set, HDR highlights are cut off at SDR white instead of easing to white.</summary>
        public static bool ClipHighlights;

        /// <param name="white">SDR white in scRGB units (1.0 = 80 nits)</param>
        public ToneMapper(double white)
        {
            for (int i = 0; i < 65536; i++)
            {
                double v = Math.Max(0, HalfToDouble(i) / white);
                linear[i] = (float)v;
                direct[i] = (byte)(ToSrgb(Math.Min(1, v)) * 255 + 0.5);
            }
        }

        public unsafe void Row(ushort* src, byte* dst, int width)
        {
            for (int x = 0; x < width; x++, src += 4, dst += 4)
            {
                float r = linear[src[0]], g = linear[src[1]], b = linear[src[2]];
                float max = Math.Max(r, Math.Max(g, b));
                dst[3] = 255;
                if (max <= 1.004f || ClipHighlights)
                {
                    // Normal content: exact, no tone curve.
                    dst[0] = direct[src[2]]; dst[1] = direct[src[1]]; dst[2] = direct[src[0]];
                }
                else
                {
                    // HDR highlight: keep the hue, then ease toward white as it gets brighter.
                    float t = (float)Math.Min(0.6, Math.Log(max, 2) * 0.2);
                    dst[0] = Highlight(b / max, t); dst[1] = Highlight(g / max, t); dst[2] = Highlight(r / max, t);
                }
            }
        }

        static byte Highlight(float v, float t) { return encode[(int)((v + (1 - v) * t) * 65535)]; }
    }

    static class ScreenCapture
    {
        const int FormatFp16 = 10, FormatBgra8 = 87;

        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
            IntPtr levels, uint levelCount, uint sdk, out IntPtr device, out int level, out IntPtr context);

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OutputDesc
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public RECT Rect; public int Attached; public int Rotation; public IntPtr Monitor;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct FrameInfo
        {
            public long LastPresentTime, LastMouseUpdateTime;
            public uint AccumulatedFrames; public int Coalesced, Masked, PointerX, PointerY, PointerVisible;
            public uint MetadataSize, PointerShapeSize;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct TextureDesc
        {
            public uint Width, Height, MipLevels, ArraySize; public int Format;
            public uint SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc;
        }
        [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public int RowPitch, DepthPitch; }

        delegate int EnumFn(IntPtr self, uint index, out IntPtr item);
        delegate int OutputDescFn(IntPtr self, out OutputDesc desc);
        delegate int DuplicateFn(IntPtr self, IntPtr device, uint flags, uint count, int[] formats, out IntPtr duplication);
        delegate int AcquireFn(IntPtr self, uint timeout, out FrameInfo info, out IntPtr resource);
        delegate int ReleaseFrameFn(IntPtr self);
        delegate void TextureDescFn(IntPtr self, out TextureDesc desc);
        delegate int CreateTextureFn(IntPtr self, ref TextureDesc desc, IntPtr initial, out IntPtr texture);
        delegate void CopyFn(IntPtr self, IntPtr dst, IntPtr src);
        delegate int MapFn(IntPtr self, IntPtr resource, uint sub, int type, uint flags, out Mapped mapped);
        delegate void UnmapFn(IntPtr self, IntPtr resource, uint sub);

        // Calls a COM method by its position in the interface's method table.
        static T Fn<T>(IntPtr obj, int slot)
        {
            IntPtr table = Marshal.ReadIntPtr(obj);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), typeof(T));
        }
        static void Free(ref IntPtr p) { if (p != IntPtr.Zero) { Marshal.Release(p); p = IntPtr.Zero; } }
        static void Check(int hr, string what)
        {
            if (hr < 0) throw new InvalidOperationException(what + " failed (0x" + hr.ToString("X8") + ")");
        }

        public static List<MonitorShot> CaptureAll()
        {
            var shots = new List<MonitorShot>();
            var colors = DisplayInfo.Read();
            Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            IntPtr factory;
            Check(CreateDXGIFactory1(ref iid, out factory), "CreateDXGIFactory1");
            try
            {
                IntPtr adapter;
                for (uint a = 0; Fn<EnumFn>(factory, 12)(factory, a, out adapter) >= 0; a++)
                {
                    IntPtr device = IntPtr.Zero, context = IntPtr.Zero;
                    try
                    {
                        IntPtr output;
                        for (uint o = 0; Fn<EnumFn>(adapter, 7)(adapter, o, out output) >= 0; o++)
                        {
                            try
                            {
                                OutputDesc d;
                                Check(Fn<OutputDescFn>(output, 7)(output, out d), "Output GetDesc");
                                if (d.Attached == 0) continue;
                                var shot = new MonitorShot();
                                shot.Device = d.Name;
                                shot.Bounds = Rectangle.FromLTRB(d.Rect.L, d.Rect.T, d.Rect.R, d.Rect.B);
                                ColorState cs;
                                bool known = colors.TryGetValue(d.Name, out cs);
                                shot.Hdr = known && cs.Hdr;
                                double white = 1;
                                if (shot.Hdr && cs.WhiteRaw > 0) white = cs.WhiteRaw / 1000.0;
                                else if (shot.Hdr) shot.Warning = "Windows did not report this monitor's SDR brightness.";
                                shot.WhiteNits = white * 80;
                                try
                                {
                                    if (device == IntPtr.Zero)
                                    {
                                        int level;
                                        Check(D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out device, out level, out context), "D3D11CreateDevice");
                                    }
                                    Duplicate(output, device, context, shot, white, d.Rotation);
                                }
                                catch (Exception ex)
                                {
                                    if (shot.Image != null) shot.Image.Dispose();
                                    shot.Image = GdiCapture(shot.Bounds);
                                    shot.Source = "GDI fallback";
                                    shot.Warning = "HDR capture was unavailable, so colors may be off. " + ex.Message;
                                }
                                shots.Add(shot);
                            }
                            finally { Free(ref output); }
                        }
                    }
                    finally { Free(ref context); Free(ref device); Free(ref adapter); }
                }
            }
            finally { Free(ref factory); }
            if (shots.Count == 0) throw new InvalidOperationException("No monitors could be captured.");
            return shots;
        }

        static void Duplicate(IntPtr output, IntPtr device, IntPtr context, MonitorShot shot, double white, int rotation)
        {
            Guid iid5 = new Guid("80A07424-AB52-42EB-833C-0C42FD282D98"), iidTexture = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            IntPtr output5 = IntPtr.Zero, dup = IntPtr.Zero, staging = IntPtr.Zero;
            try
            {
                Check(Marshal.QueryInterface(output, ref iid5, out output5), "IDXGIOutput5");
                int[] formats = shot.Hdr ? new[] { FormatFp16 } : new[] { FormatBgra8 };
                Check(Fn<DuplicateFn>(output5, 26)(output5, device, 0, 1, formats, out dup), "DuplicateOutput1");

                var td = new TextureDesc();
                bool got = false;
                int start = Environment.TickCount, lastError = 0;
                // The first frame can be empty (present time 0), so wait briefly for a real one.
                while (Environment.TickCount - start < 700)
                {
                    FrameInfo info; IntPtr resource;
                    int hr = Fn<AcquireFn>(dup, 8)(dup, 100, out info, out resource);
                    if (hr == unchecked((int)0x887A0027)) { if (got) break; continue; }   // timeout: nothing changed
                    if (hr < 0) { lastError = hr; break; }
                    IntPtr texture = IntPtr.Zero;
                    try
                    {
                        Check(Marshal.QueryInterface(resource, ref iidTexture, out texture), "Frame texture");
                        if (staging == IntPtr.Zero)
                        {
                            Fn<TextureDescFn>(texture, 10)(texture, out td);
                            td.MipLevels = 1; td.ArraySize = 1; td.SampleCount = 1; td.SampleQuality = 0;
                            td.Usage = 3; td.BindFlags = 0; td.CpuAccess = 0x20000; td.Misc = 0;
                            Check(Fn<CreateTextureFn>(device, 5)(device, ref td, IntPtr.Zero, out staging), "Staging texture");
                        }
                        Fn<CopyFn>(context, 47)(context, staging, texture);
                        got = true;
                    }
                    finally
                    {
                        Free(ref texture); Free(ref resource);
                        Fn<ReleaseFrameFn>(dup, 14)(dup);
                    }
                    if (info.LastPresentTime != 0) break;
                }
                if (!got) throw new InvalidOperationException("No frame received (0x" + lastError.ToString("X8") + ")");

                Mapped map;
                Check(Fn<MapFn>(context, 14)(context, staging, 0, 1, 0, out map), "Map");
                try { shot.Image = Convert(map.Data, map.RowPitch, (int)td.Width, (int)td.Height, td.Format, white); }
                finally { Fn<UnmapFn>(context, 15)(context, staging, 0); }
                shot.Source = td.Format == FormatFp16 ? "Desktop Duplication FP16" : "Desktop Duplication 8-bit";
                if (rotation == 2) shot.Image.RotateFlip(RotateFlipType.Rotate90FlipNone);
                else if (rotation == 3) shot.Image.RotateFlip(RotateFlipType.Rotate180FlipNone);
                else if (rotation == 4) shot.Image.RotateFlip(RotateFlipType.Rotate270FlipNone);
            }
            finally { Free(ref staging); Free(ref dup); Free(ref output5); }
        }

        internal static unsafe Bitmap Convert(IntPtr data, int pitch, int w, int h, int format, double white)
        {
            if (format != FormatFp16 && format != FormatBgra8) throw new InvalidOperationException("Unexpected pixel format " + format);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            var bits = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                long src = data.ToInt64(), dst = bits.Scan0.ToInt64();
                int stride = bits.Stride;
                var mapper = format == FormatFp16 ? new ToneMapper(white) : null;
                Parallel.For(0, h, y =>
                {
                    byte* s = (byte*)(src + (long)y * pitch), d = (byte*)(dst + (long)y * stride);
                    if (mapper != null) mapper.Row((ushort*)s, d, w);
                    else for (int x = 0; x < w; x++) ((uint*)d)[x] = ((uint*)s)[x] | 0xFF000000;
                });
            }
            finally { bmp.UnlockBits(bits); }
            return bmp;
        }

        public static Bitmap GdiCapture(Rectangle r)
        {
            var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            return bmp;
        }
    }
}
