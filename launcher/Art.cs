// The launcher's pictures, made on this PC from the player's own game: five moments of its opening, cut out and put together.
// They belong to the game, so they are never passed on with the launcher.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Un3
{
    static class ArtMaker
    {
        public static readonly string[] Files = { "title.jpg", "gate.jpg", "logo.png", "busy.png", "icon.ico" };
        public static bool Complete(string art) { return Files.All(f => File.Exists(Path.Combine(art, f))); }

        class Pic { public int W, H; public byte[] P; }   // BGRA

        // null when it worked, otherwise what went wrong
        public static string Make(string root, string iso)
        {
            string shots = Path.Combine(root, @"games\un3\shots\art"), art = Path.Combine(root, @"launcher\art");
            try
            {
                Directory.CreateDirectory(shots); foreach (string f in Directory.GetFiles(shots)) File.Delete(f);
                string ini = Path.Combine(shots, "settings.ini"); File.WriteAllText(ini, "[recomp]\r\nresolution = 1920x1080\r\nscreen_mode = Windowed\r\naspect = 16:9\r\nfps = 30\r\nretime = Off\r\ngsdx_api = " + Api(root) + "\r\n");
                // the game always runs the same way from an empty memory card, so these steps are the same moments on every PC
                ProcessStartInfo i = new ProcessStartInfo(Path.Combine(root, @"build\native-un3\ps2run.exe"), @"games\un3\disc\SLUS_217.27 --disc """ + iso + @""" --ntsc --memcard games\un3\shots\art\card.ps2 --frames 2141 --frames-dir games\un3\shots\art --frame-every 20" +
                    " --press 300:start --press 600:cross --press 750:start --press 900:cross --press 1050:start --press 1500:cross --press 1950:cross") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root };
                foreach (string k in i.EnvironmentVariables.Keys.Cast<string>().Where(k => k.StartsWith("PS2_", StringComparison.OrdinalIgnoreCase)).ToList()) i.EnvironmentVariables.Remove(k);
                i.EnvironmentVariables["PS2_FRAME_RANGE"] = "1807,1807"; i.EnvironmentVariables["PS2_GS"] = "off"; i.EnvironmentVariables["PS2_NO_RETIME"] = "1"; i.EnvironmentVariables["PS2_SETTINGS"] = ini;
                i.EnvironmentVariables["PS2_GS_BACKEND"] = "gsdx"; i.EnvironmentVariables["PS2_GS_BACKEND_BIN"] = Path.Combine(root, @"build\native-un3\gsdx\pcsx2-gsrunner.exe");
                using (Process p = Process.Start(i))
                    if (!p.WaitForExit(180000)) { try { Process.Start(new ProcessStartInfo("taskkill.exe", "/t /f /pid " + p.Id) { UseShellExecute = false, CreateNoWindow = true }).WaitForExit(); } catch { } return "the game took too long"; }
                foreach (int n in new[] { 1700, 1807, 1980, 2140 }) if (!File.Exists(Shot(shots, n))) return "the game made no pictures";

                Directory.CreateDirectory(art);
                Pic early = Size(Read(Shot(shots, 1807)), 0, 0, 0, 0, 1024, 768), late = Size(Read(Shot(shots, 1980)), 0, 0, 0, 0, 1024, 768);
                // the title without its menu: the parts the logo and the buttons cover come from just before they appear
                float[] m = Blur(Mask(), 1024, 768, 5);
                Pic key = new Pic { W = 1024, H = 768, P = new byte[late.P.Length] };
                for (int k = 0; k < m.Length; ++k) for (int c = 0; c < 4; ++c) key.P[k * 4 + c] = c == 3 ? (byte)255 : (byte)(early.P[k * 4 + c] * m[k] + late.P[k * 4 + c] * (1 - m[k]) + .5f);
                Jpeg(Size(key, 0, 0, 1024, 600, 1536, 900), Path.Combine(art, "title.jpg"), 93);
                Pic gate = Size(Read(Shot(shots, 1700)), 0, 0, 0, 0, 1024, 768); Jpeg(Size(gate, 0, 0, 1024, 600, 1536, 900), Path.Combine(art, "gate.jpg"), 90);
                Pic load = Size(Read(Shot(shots, 2140)), 0, 0, 0, 0, 2048, 1536);
                Pic logo = Cut(load, 573, 552, 1474, 1006); Png(Fit(Part(logo, 0, 0, logo.W, Math.Min(logo.H, 366))), Path.Combine(art, "logo.png"));
                Png(Cut(load, 1474, 1044, 1925, 1474), Path.Combine(art, "busy.png"));
                Icon(Size(key, 640, 62, 260, 260, 256, 256), Path.Combine(art, "icon.ico"));
                return Complete(art) ? null : "a picture is missing";
            }
            catch (Exception e) { return e.Message; }
            finally { try { foreach (string f in Directory.GetFiles(shots, "*.ppm")) File.Delete(f); File.Delete(Path.Combine(shots, "card.ps2")); } catch { } }
        }

        static string Shot(string d, int n) { return Path.Combine(d, "frame_" + n.ToString("00000") + ".ppm"); }
        static string Api(string root) { try { foreach (string l in File.ReadAllLines(Native.Ini)) if (l.Trim().StartsWith("gsdx_api")) return l.Substring(l.IndexOf('=') + 1).Trim(); } catch { } return "Auto"; }

        static Pic Read(string f)
        {
            byte[] d = File.ReadAllBytes(f); int at = 2; int[] v = new int[3];
            for (int k = 0; k < 3; ++k) { while (d[at] <= 32) ++at; while (d[at] > 32) v[k] = v[k] * 10 + d[at++] - 48; }
            ++at; Pic p = new Pic { W = v[0], H = v[1], P = new byte[v[0] * v[1] * 4] };
            for (int k = 0; k < v[0] * v[1]; ++k) { p.P[k * 4] = d[at + 2]; p.P[k * 4 + 1] = d[at + 1]; p.P[k * 4 + 2] = d[at]; p.P[k * 4 + 3] = 255; at += 3; }
            return p;
        }
        static BitmapSource Bitmap(Pic p) { BitmapSource b = BitmapSource.Create(p.W, p.H, 96, 96, PixelFormats.Bgra32, null, p.P, p.W * 4); b.Freeze(); return b; }
        static Pic Part(Pic p, int x, int y, int w, int h) { Pic r = new Pic { W = w, H = h, P = new byte[w * h * 4] }; for (int k = 0; k < h; ++k) Buffer.BlockCopy(p.P, ((y + k) * p.W + x) * 4, r.P, k * w * 4, w * 4); return r; }
        static Pic Draw(DrawingVisual v, int w, int h)
        {
            RenderTargetBitmap b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v);
            FormatConvertedBitmap c = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); Pic r = new Pic { W = w, H = h, P = new byte[w * h * 4] }; c.CopyPixels(r.P, w * 4, 0); return r;
        }
        static Pic Size(Pic p, int x, int y, int w, int h, int W, int H)
        {
            if (w == 0) { w = p.W; h = p.H; }
            DrawingVisual v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            using (DrawingContext d = v.RenderOpen()) d.DrawImage(Bitmap(Part(p, x, y, w, h)), new Rect(0, 0, W, H));
            Pic r = Draw(v, W, H); for (int k = 3; k < r.P.Length; k += 4) r.P[k] = 255; return r;
        }
        static float[] Mask()
        {
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext d = v.RenderOpen())
            {
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open()) { c.BeginFigure(new Point(0, 0), true, true); c.PolyLineTo(new[] { new Point(668, 0), new Point(650, 70), new Point(645, 130), new Point(628, 215), new Point(600, 300), new Point(560, 400), new Point(330, 408), new Point(0, 330) }, true, false); }
                d.DrawGeometry(Brushes.White, null, g); d.DrawRectangle(Brushes.White, null, new Rect(640, 372, 326, 219));
            }
            Pic p = Draw(v, 1024, 768); float[] m = new float[1024 * 768]; for (int k = 0; k < m.Length; ++k) m[k] = p.P[k * 4 + 3] / 255f; return m;
        }
        static float[] Blur(float[] a, int w, int h, double sigma)
        {
            int r = (int)Math.Ceiling(sigma * 3); float[] g = new float[2 * r + 1]; float sum = 0;
            for (int k = -r; k <= r; ++k) sum += g[k + r] = (float)Math.Exp(-k * k / (2 * sigma * sigma));
            for (int turn = 0; turn < 2; ++turn)
            {
                float[] o = new float[a.Length];
                for (int y = 0; y < h; ++y) for (int x = 0; x < w; ++x)
                {
                    float s = 0;
                    for (int k = -r; k <= r; ++k) s += g[k + r] * (turn == 0 ? a[y * w + Math.Max(0, Math.Min(w - 1, x + k))] : a[Math.Max(0, Math.Min(h - 1, y + k)) * w + x]);
                    o[y * w + x] = s / sum;
                }
                a = o;
            }
            return a;
        }
        // Takes the white around it away: everything white that hangs together with the border.
        static Pic Cut(Pic src, int x0, int y0, int x1, int y1)
        {
            Pic p = Part(src, x0, y0, x1 - x0, y1 - y0); int w = p.W, h = p.H; bool[] gone = new bool[w * h]; Stack<int> todo = new Stack<int>();
            Action<int, int> look = (x, y) => { if (x < 0 || y < 0 || x >= w || y >= h || gone[y * w + x]) return; int k = (y * w + x) * 4; if (765 - p.P[k] - p.P[k + 1] - p.P[k + 2] <= 36) { gone[y * w + x] = true; todo.Push(y * w + x); } };
            for (int x = 0; x < w; ++x) { look(x, 0); look(x, h - 1); } for (int y = 0; y < h; ++y) { look(0, y); look(w - 1, y); }
            while (todo.Count > 0) { int k = todo.Pop(), x = k % w, y = k / w; look(x - 1, y); look(x + 1, y); look(x, y - 1); look(x, y + 1); }
            float[] a = new float[w * h];
            for (int y = 0; y < h; ++y) for (int x = 0; x < w; ++x)
            {
                bool keep = true;   // one pixel less all around, then a soft edge
                for (int dy = -1; dy <= 1 && keep; ++dy) for (int dx = -1; dx <= 1 && keep; ++dx) { int xx = x + dx, yy = y + dy; if (xx >= 0 && yy >= 0 && xx < w && yy < h && gone[yy * w + xx]) keep = false; }
                a[y * w + x] = keep ? 1 : 0;
            }
            a = Blur(a, w, h, .7); for (int k = 0; k < a.Length; ++k) p.P[k * 4 + 3] = (byte)(a[k] * 255 + .5f); return Fit(p);
        }
        static Pic Fit(Pic p)
        {
            int l = p.W, t = p.H, r = -1, b = -1;
            for (int y = 0; y < p.H; ++y) for (int x = 0; x < p.W; ++x) if (p.P[(y * p.W + x) * 4 + 3] > 0) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
            if (r < 0) throw new Exception("a picture is empty"); return Part(p, l, t, r - l + 1, b - t + 1);
        }
        static void Jpeg(Pic p, string f, int quality) { JpegBitmapEncoder e = new JpegBitmapEncoder { QualityLevel = quality }; e.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(Bitmap(p), PixelFormats.Bgr24, null, 0))); using (FileStream s = File.Create(f)) e.Save(s); }
        static byte[] PngBytes(BitmapSource b) { PngBitmapEncoder e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (MemoryStream s = new MemoryStream()) { e.Save(s); return s.ToArray(); } }
        static void Png(Pic p, string f) { File.WriteAllBytes(f, PngBytes(Bitmap(p))); }
        static void Icon(Pic p, string f)
        {
            int[] sizes = { 256, 64, 48, 32, 16 }; List<byte[]> all = new List<byte[]>();
            foreach (int n in sizes)
            {
                DrawingVisual v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
                using (DrawingContext d = v.RenderOpen()) { d.PushClip(new RectangleGeometry(new Rect(n / 128.0, n / 128.0, n - n / 64.0, n - n / 64.0), n * .2, n * .2)); d.DrawImage(Bitmap(p), new Rect(0, 0, n, n)); }
                all.Add(PngBytes(Bitmap(Draw(v, n, n))));
            }
            using (BinaryWriter w = new BinaryWriter(File.Create(f)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length); int at = 6 + 16 * sizes.Length;
                for (int k = 0; k < sizes.Length; ++k) { w.Write((byte)sizes[k]); w.Write((byte)sizes[k]); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(all[k].Length); w.Write(at); at += all[k].Length; }
                foreach (byte[] b in all) w.Write(b);
            }
        }
    }
}
