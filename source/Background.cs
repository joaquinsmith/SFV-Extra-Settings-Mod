// Launcher background: rotates the pictures of the launcher_art folder.
// Each one stays 12 s and fades into the next in 2 s, with a very slow zoom.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Wic = System.Windows.Media.Imaging;

namespace SfvExtraSettingsMod
{
    sealed class Background : IDisposable
    {
        public const double Hold = 12, Fade = 2;
        const double Zoom = 0.04;                    // how far it zooms in at most
        const float FaceX = 0.51f, FaceY = 0.27f;    // center of the gap between the title and the options panel
        const float FaceMin = 0.43f, FaceMax = 0.575f, Closer = 1.15f;   // the face may end up between these two; before filling, it zooms in a little
        static readonly Color Dark = Color.FromArgb(18, 16, 22);

        // A framed picture, slightly larger than the window so the zoom stays sharp.
        sealed class Picture { public string Key; public int[] Px; }

        readonly string folder, framing;
        readonly int W, H, PW, PH;
        readonly Random rnd = new Random();
        readonly HashSet<string> shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly int[] canvas;
        readonly GCHandle pin;
        readonly Bitmap screen;
        sealed class Shade { public int[] Mul, Add; }        // shade: final color = color * Mul + Add
        readonly Shade[] shades;                     // one per kind of screen
        int screenKind;
        Picture now, next;
        double nowAge, nextAge, due = Hold;        // due: age at which it is time to change
        Task<Picture> loading;

        public Background(string folder, string framing, int w, int h, params Action<Graphics>[] layers)
        {
            this.folder = folder;
            this.framing = framing;
            W = w; H = h;
            PW = (int)Math.Ceiling(w * (1 + Zoom)); PH = (int)Math.Ceiling(h * (1 + Zoom));
            canvas = new int[w * h];
            pin = GCHandle.Alloc(canvas, GCHandleType.Pinned);
            screen = new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, pin.AddrOfPinnedObject());
            // The shades never change: they are drawn once on black and once on white, which gives the sum for each pixel.
            shades = layers.Select(l => MakeShade(l)).ToArray();
            now = Pick(null) ?? Plain();
            Render();
        }

        // Screen being shown: the shade changes, not the picture.
        public int Kind { set { if (value != screenKind) { screenKind = value; Render(); } } }
        public Bitmap Image { get { return screen; } }
        public string Current { get { return now.Key; } }
        public string Next { get { return next == null ? null : next.Key; } }

        Shade MakeShade(Action<Graphics> layers)
        {
            int[] add = Layer(Color.Black, layers), mul = Layer(Color.White, layers);
            for (int i = 0; i < mul.Length; i++)
            {
                int r = (mul[i] >> 16 & 255) - (add[i] >> 16 & 255), g = (mul[i] >> 8 & 255) - (add[i] >> 8 & 255), b = (mul[i] & 255) - (add[i] & 255);
                mul[i] = Math.Max(0, (r + g + b) / 3) * 257 >> 8;
            }
            return new Shade { Mul = mul, Add = add };
        }

        int[] Layer(Color c, Action<Graphics> layers)
        {
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bmp)) { g.Clear(c); g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; layers(g); }
                return Pixels(bmp);
            }
        }

        // Moves on dt seconds. If it is not called (minimized or game open), the background stays as it is.
        public void Advance(double dt)
        {
            nowAge += dt;
            if (next != null)
            {
                nextAge += dt;
                if (nextAge >= Fade) { now = next; nowAge = nextAge; next = null; due = Hold + Fade; }
            }
            else
            {
                // The next one is prepared in the background, halfway through the current one, so nothing stutters.
                if (loading == null && nowAge >= due - Hold / 2) { string key = now.Key; loading = Task.Run(() => Pick(key)); }
                if (loading != null && loading.IsCompleted && nowAge >= due)
                {
                    var p = loading.Status == TaskStatus.RanToCompletion ? loading.Result : null;
                    loading = null;
                    if (p == null && now.Key != null && Files().Count == 0) p = Plain();   // the folder was emptied
                    if (p != null) { next = p; nextAge = 0; }
                    else due = nowAge + Hold;           // there is only one: look again later
                }
            }
            Render();
        }

        // ---------- Choosing a picture ----------
        // Every picture in the folder except logos and icons.
        // The same artwork in several sizes ("..._16x9_1080P", "..._21x9_UltrawideQHD") counts once.
        internal Dictionary<string, string> Files()
        {
            var best = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string f in Directory.GetFiles(folder).OrderBy(Rank).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileNameWithoutExtension(f), ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".webp") continue;
                    if (Regex.IsMatch(name, @"^(logo|icon)$", RegexOptions.IgnoreCase)) continue;
                    string key = Regex.Replace(name, @"_(16x9|21x9)_\w+$", "", RegexOptions.IgnoreCase);
                    if (key == name) key = Path.GetFileName(f);
                    if (!best.ContainsKey(key)) best[key] = f;
                }
            }
            catch { }
            return best;
        }

        static int Rank(string f) { return Regex.IsMatch(f, @"_16x9_1080P\.", RegexOptions.IgnoreCase) ? 0 : Regex.IsMatch(f, @"_16x9_", RegexOptions.IgnoreCase) ? 1 : 2; }

        // Random, without repeating until all have been shown. Pictures that cannot be opened are skipped.
        Picture Pick(string current)
        {
            var files = Files();
            for (int pass = 0; pass < 2; pass++)
            {
                var left = files.Keys.Where(k => !shown.Contains(k) && k != current).ToList();
                while (left.Count > 0)
                {
                    string key = left[rnd.Next(left.Count)];
                    left.Remove(key);
                    shown.Add(key);
                    try { return Open(key, files[key]); } catch (Exception) { }
                }
                shown.Clear();
            }
            return null;
        }

        Picture Plain()
        {
            var px = new int[PW * PH];
            int c = Dark.ToArgb();
            for (int i = 0; i < px.Length; i++) px[i] = c;
            return new Picture { Px = px };
        }

        // ---------- Opening and framing ----------
        static Bitmap Decode(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            if (Path.GetExtension(path).ToLowerInvariant() != ".webp")
                try { using (var ms = new MemoryStream(data)) using (var i = System.Drawing.Image.FromStream(ms)) return new Bitmap(i); } catch (Exception) { }
            // WEBP: opened by Windows (WebP Image Extensions, included in Windows 11).
            using (var ms = new MemoryStream(data))
            {
                var frame = Wic.BitmapDecoder.Create(ms, Wic.BitmapCreateOptions.None, Wic.BitmapCacheOption.OnLoad).Frames[0];
                var src = new Wic.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
                var bmp = new Bitmap(src.PixelWidth, src.PixelHeight, PixelFormat.Format32bppPArgb);
                var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, bmp.PixelFormat);
                src.CopyPixels(System.Windows.Int32Rect.Empty, d.Scan0, d.Stride * d.Height, d.Stride);
                bmp.UnlockBits(d);
                return bmp;
            }
        }

        // framing.txt: "file = x y", the position of the face in % of the picture. Without a line, the picture is centered.
        PointF? Face(string key)
        {
            try
            {
                foreach (string l in File.ReadAllLines(framing))
                {
                    var m = Regex.Match(l, @"^\s*([^#].*?)\s*=\s*(\d+)\s+(\d+)\s*$");
                    if (m.Success && m.Groups[1].Value.Equals(key, StringComparison.OrdinalIgnoreCase))
                        return new PointF(int.Parse(m.Groups[2].Value) / 100f, int.Parse(m.Groups[3].Value) / 100f);
                }
            }
            catch { }
            return null;
        }

        Picture Open(string key, string path)
        {
            using (var img = Decode(path))
            using (var bmp = new Bitmap(PW, PH, PixelFormat.Format32bppRgb))
            {
                float s = Math.Max((float)PW / img.Width, (float)PH / img.Height), w = img.Width * s, h = img.Height * s, x = (PW - w) / 2;
                var face = Face(key);
                if (face != null)
                {
                    float fx = face.Value.X, k = 1;
                    // Zooms in only as much as needed to bring the face into the gap without leaving the picture.
                    while (k < Closer && (PW - w * k + w * k * fx > PW * FaceMax || w * k * fx < PW * FaceMin)) k += 0.01f;
                    w *= k; h *= k;
                    x = Math.Min(0, Math.Max(PW - w, PW * FaceX - w * fx));
                    x += Math.Max(0, PW * FaceMin - (x + w * fx)) - Math.Max(0, x + w * fx - PW * FaceMax);   // whatever is still missing is filled below
                }
                float y = Math.Min(0, Math.Max(PH - h, PH * FaceY - h * (face == null ? 0.3f : face.Value.Y)));
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Dark);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    if (x > 0.5f || x + w < PW - 0.5f) Extend(g, img, x, y, w, h);
                    else g.DrawImage(img, x, y, w, h);
                }
                return new Picture { Key = key, Px = Pixels(bmp) };
            }
        }

        // Moving the picture so the character is visible leaves one side empty:
        // it is filled with a blurred reflection, so the edge does not show.
        void Extend(Graphics g, Bitmap img, float x, float y, float w, float h)
        {
            using (var wide = new Bitmap(PW, PH, PixelFormat.Format32bppRgb))
            {
                using (var gw = Graphics.FromImage(wide))
                {
                    gw.Clear(Dark);
                    gw.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    gw.PixelOffsetMode = PixelOffsetMode.Half;
                    if (x > 0) gw.DrawImage(img, new[] { new PointF(x + 1, y), new PointF(x + 1 - w, y), new PointF(x + 1, y + h) });
                    if (x + w < PW) gw.DrawImage(img, new[] { new PointF(x + w - 1 + w, y), new PointF(x + w - 1, y), new PointF(x + w * 2 - 1, y + h) });
                    gw.DrawImage(img, x, y, w, h);
                }
                int[] sharp = Pixels(wide), soft = (int[])sharp.Clone();
                for (int k = 0; k < 3; k++) { Blur(soft, PW, PH, 1, PW, 30); Blur(soft, PH, PW, PW, 1, 30); }
                float left = x, right = x + w;
                for (int j = 0; j < PH; j++)
                    for (int i = 0; i < PW; i++)
                    {
                        float t = Math.Max(left - i, i - right) / 130f + 1;       // fully blurred by the time it reaches the edge
                        if (t <= 0) continue;
                        int k = j * PW + i;
                        sharp[k] = Mix(sharp[k], soft[k], (int)(256 * Math.Min(1, t)));
                    }
                var d = wide.LockBits(new Rectangle(0, 0, PW, PH), ImageLockMode.WriteOnly, wide.PixelFormat);
                Marshal.Copy(sharp, 0, d.Scan0, sharp.Length);
                wide.UnlockBits(d);
                g.DrawImageUnscaled(wide, 0, 0);
            }
        }

        // Moving average of radius r along "lines" lines of "n" pixels.
        static void Blur(int[] px, int n, int lines, int step, int lineStep, int r)
        {
            Parallel.For(0, lines, l =>
            {
                var src = new int[n];
                int o = l * lineStep, R = 0, G = 0, B = 0, size = 2 * r + 1;
                for (int i = 0; i < n; i++) src[i] = px[o + i * step];
                for (int i = -r; i <= r; i++) { int c = src[Math.Max(0, Math.Min(n - 1, i))]; R += c >> 16 & 255; G += c >> 8 & 255; B += c & 255; }
                for (int i = 0; i < n; i++)
                {
                    px[o + i * step] = R / size << 16 | G / size << 8 | B / size;
                    int a = src[Math.Min(n - 1, i + r + 1)], z = src[Math.Max(0, i - r)];
                    R += (a >> 16 & 255) - (z >> 16 & 255); G += (a >> 8 & 255) - (z >> 8 & 255); B += (a & 255) - (z & 255);
                }
            });
        }

        static int[] Pixels(Bitmap bmp)
        {
            var px = new int[bmp.Width * bmp.Height];
            var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            Marshal.Copy(d.Scan0, px, 0, px.Length);
            bmp.UnlockBits(d);
            return px;
        }

        // From a (t = 0) to b (t = 256).
        static int Mix(int a, int b, int t)
        {
            int rb = (int)(((uint)(a & 0xFF00FF) * (uint)(256 - t) + (uint)(b & 0xFF00FF) * (uint)t) >> 8) & 0xFF00FF;
            int g = ((a & 0xFF00) * (256 - t) + (b & 0xFF00) * t) >> 8 & 0xFF00;
            return rb | g;
        }

        // ---------- Drawing ----------
        void Render()
        {
            var a = now; var b = next;
            int[] mul = shades[screenKind].Mul, add = shades[screenKind].Add;
            int[] ax, ay, bx = null, by = null;
            Steps(nowAge, out ax, out ay);
            int t = 0;
            if (b != null)
            {
                double k = Math.Min(1, nextAge / Fade);
                t = (int)(256 * k * k * (3 - 2 * k));
                Steps(nextAge, out bx, out by);
            }
            Parallel.For(0, H, y =>
            {
                for (int x = 0, i = y * W; x < W; x++, i++)
                {
                    int c = t == 256 ? 0 : Sample(a.Px, ax[x], ay[y]);
                    if (t > 0) c = Mix(c, Sample(b.Px, bx[x], by[y]), t);
                    int m = mul[i], d = add[i];
                    canvas[i] = (((c >> 16 & 255) * m >> 8) + (d >> 16 & 255)) << 16 | (((c >> 8 & 255) * m >> 8) + (d >> 8 & 255)) << 8 | (((c & 255) * m >> 8) + (d & 255));
                }
            });
        }

        // Which point of the picture (in 1/256 of a pixel) goes in each column and row; the face stays in place.
        void Steps(double age, out int[] xs, out int[] ys)
        {
            double z = 1 + Zoom * (0.5 - 0.5 * Math.Cos(Math.PI * age / (Hold + 2 * Fade)));   // smooth back and forth if there is only one
            xs = new int[W]; ys = new int[H];
            double k = (PW - 1.0) / W / z, ox = (PW - 1) * FaceX - W * FaceX * k, oy = (PH - 1) * FaceY - H * FaceY * k;
            for (int i = 0; i < W; i++) xs[i] = Math.Max(0, Math.Min((PW - 1) * 256 - 1, (int)((ox + i * k) * 256)));
            for (int i = 0; i < H; i++) ys[i] = Math.Max(0, Math.Min((PH - 1) * 256 - 1, (int)((oy + i * k) * 256)));
        }

        int Sample(int[] px, int x, int y)
        {
            int i = (y >> 8) * PW + (x >> 8), fx = x & 255;
            return Mix(Mix(px[i], px[i + 1], fx), Mix(px[i + PW], px[i + PW + 1], fx), y & 255);
        }

        public void Dispose() { screen.Dispose(); if (pin.IsAllocated) pin.Free(); }
    }
}
