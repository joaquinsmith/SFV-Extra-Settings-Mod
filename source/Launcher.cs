// SFV Extra Settings Mod - launcher: opens the game with the extras you choose.
// It modifies no game file.
// Build with build_launcher.cmd (uses the .NET Framework included in Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("SFV Extra Settings Mod")]
[assembly: System.Reflection.AssemblyProduct("SFV Extra Settings Mod")]
[assembly: System.Reflection.AssemblyDescription("Unofficial offline mod launcher for Street Fighter V")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace SfvExtraSettingsMod
{
    sealed class LauncherForm : Form
    {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, int w, int l);

        const string ModName = "SFV Extra Settings Mod";
        readonly string root;
        readonly Background background;
        readonly Stopwatch clock = Stopwatch.StartNew();
        bool gameOn, dirty = true;                   // with the game open nothing moves: it is only redrawn if something changes
        double sinceCheck = 99, waiting;             // waiting: time not yet passed on to the background
        string lastStatus;
        static readonly Color Accent = Color.FromArgb(255, 70, 45), Accent2 = Color.FromArgb(150, 10, 10);
        Rectangle playBtn, movesBtn;
        float lift;
        bool hover;
        string status = "";
        bool busy;
        Rectangle closeBtn, minBtn, toggleRect, padRect, chargeRect, mineRect, stageRect;
        bool varied = true, pad = true, charge = true, mine = false, stages = false;
        float knob = 1f, knob4 = 0f, knob5 = 0f, knob6 = 0f, knob7 = 0f;
        static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ModName);
        static readonly string ConfigFile = Path.Combine(DataDir, "config.txt");
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 15 };
        float pulse;
        Language chosen;                              // null = the Windows one
        bool langOpen;
        Rectangle langBtn;
        readonly Rectangle[] langRects = new Rectangle[Language.All.Length];

        public LauncherForm(string gameRoot)
        {
            root = gameRoot;
            Text = ModName;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1120, 640);
            DoubleBuffered = true;
            BackColor = Color.Black;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            try
            {
                var m = Regex.Match(File.Exists(ConfigFile) ? File.ReadAllText(ConfigFile) : "", @"language=([\w-]+)");
                if (m.Success) chosen = Language.Find(m.Groups[1].Value);
            }
            catch { }
            Language.Use(chosen ?? Language.FromWindows(CultureInfo.CurrentUICulture), root);
            status = Language.T("help");

            background = new Background(FindWallpapers(), Path.Combine(root, "framing.txt"), ClientSize.Width, ClientSize.Height, ShadeMain, ShadeLists);

            try
            {
                string cfg = File.Exists(ConfigFile) ? File.ReadAllText(ConfigFile) : "";
                varied = !cfg.Contains("costumes=0");
                pad = !cfg.Contains("controls=0");
                charge = !cfg.Contains("charge=0");
                mine = cfg.Contains("mine=1");
                stages = cfg.Contains("stages=1");
                randomColor = !cfg.Contains("color=0");
            }
            catch { }
            knob = varied ? 1f : 0f;
            knob4 = pad ? 1f : 0f;
            knob5 = charge ? 1f : 0f;
            knob6 = mine ? 1f : 0f;
            knob7 = stages ? 1f : 0f;
            knobColor = randomColor ? 1f : 0f;
            LoadPool();
            LoadStages();
            anim.Tick += delegate
            {
                double dt = Math.Min(0.1, clock.Elapsed.TotalSeconds);
                clock.Restart();
                WatchGame(dt);
                if (!gameOn) { pulse += 0.06f; waiting += dt; }
                float before = knob + knob4 + knob5 + knob6 + knob7 + knobColor + lift;
                knob += ((varied ? 1f : 0f) - knob) * 0.25f;
                knob4 += ((pad ? 1f : 0f) - knob4) * 0.25f;
                knob5 += ((charge ? 1f : 0f) - knob5) * 0.25f;
                knob6 += ((mine ? 1f : 0f) - knob6) * 0.25f;
                knob7 += ((stages ? 1f : 0f) - knob7) * 0.25f;
                knobColor += ((randomColor ? 1f : 0f) - knobColor) * 0.25f;
                lift += ((hover ? 1f : 0f) - lift) * 0.18f;
                bool moving = Math.Abs(knob + knob4 + knob5 + knob6 + knob7 + knobColor + lift - before) > 0.0005f;
                // Nothing to attend to: stopped while the game is open; otherwise 30 pictures per second, which uses half the CPU.
                if (!moving && !dirty && status == lastStatus && (gameOn || waiting < 0.03)) return;
                if (waiting > 0) background.Advance(waiting);
                waiting = 0;
                dirty = false;
                lastStatus = status;
                Invalidate();
            };
            anim.Start();
        }

        // Checks every 2 s, without slowing the drawing, whether the game is open.
        void WatchGame(double dt)
        {
            sinceCheck += dt;
            if (sinceCheck < 2) return;
            sinceCheck = 0;
            Task.Run(() =>
            {
                var l = Process.GetProcessesByName(GameProcess);
                foreach (var p in l) p.Dispose();
                gameOn = l.Length > 0;
            });
        }

        // Nothing is drawn while minimized; it goes on from the same point afterwards.
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) anim.Stop();
            else if (background != null) { clock.Restart(); dirty = true; anim.Start(); }
        }

        // Mouse or keyboard: redraw even if the background is stopped.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg >= 0x100 && m.Msg <= 0x109 || m.Msg >= 0x200 && m.Msg <= 0x20E || m.Msg == 0x2A3) dirty = true;
            base.WndProc(ref m);
        }

        // Background: the pictures in launcher_art. If it has none, the wallpapers that come with the player's own copy of the game.
        string FindWallpapers()
        {
            string art = Path.Combine(root, "launcher_art");
            try
            {
                if (Directory.Exists(art) && Directory.GetFiles(art).Any(f => ".jpg.jpeg.png.webp".Contains(Path.GetExtension(f).ToLowerInvariant()) && Path.GetExtension(f).Length > 3)) return art;
                var dir = Directory.GetParent(root);
                for (int up = 0; dir != null && up < 3; up++, dir = dir.Parent)
                {
                    string folder = Path.Combine(dir.FullName, "WALLPAPER");
                    if (Directory.Exists(folder)) return folder;
                }
            }
            catch { }
            return art;     // nothing found: plain dark background
        }

        // ---------- Drawing ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int W = ClientSize.Width, H = ClientSize.Height;

            // Background in its real colors; only shaded behind the texts.
            background.Kind = poolOpen || stagesOpen ? 1 : 0;
            var mode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImageUnscaled(background.Image, 0, 0);
            g.InterpolationMode = mode;

            if (stagesOpen) DrawStages(g);
            else if (poolOpen) DrawPool(g);
            else
            {
                DrawName(g);
                playBtn = new Rectangle(36, H - 176 - (int)(lift * 3), 460, 116);
                DrawPlay(g, playBtn, lift);
                DrawOptions(g, W);
                DrawLanguage(g, W);
            }

            // Bottom bar.
            float statusWidth;
            using (var f = Language.FitFont(g, status, 10f, Language.Weight.Normal, W - 40))
            using (var b = new SolidBrush(Color.FromArgb(255, 240, 232, 218)))
            {
                g.DrawString(status, f, b, 22, H - 30);
                statusWidth = g.MeasureString(status, f).Width;
            }
            using (var f = Language.MakeFont(8.5f, Language.Weight.Normal))
            using (var b = new SolidBrush(Color.FromArgb(190, 255, 255, 255)))
            {
                string credit = Language.T("credit");
                var sz = g.MeasureString(credit, f);
                if (22 + statusWidth + 10 < W - sz.Width - 20) g.DrawString(credit, f, b, W - sz.Width - 20, H - 28); // with a long message they do not overlap
            }

            // Window buttons.
            minBtn = new Rectangle(W - 92, 10, 36, 28);
            closeBtn = new Rectangle(W - 50, 10, 36, 28);
            var mp = PointToClient(Cursor.Position);
            using (var b = new SolidBrush(minBtn.Contains(mp) ? Color.FromArgb(200, 110, 110, 118) : Glass)) g.FillRectangle(b, minBtn);
            using (var b = new SolidBrush(closeBtn.Contains(mp) ? Color.FromArgb(230, 210, 30, 30) : Glass)) g.FillRectangle(b, closeBtn);
            using (var p = new Pen(Color.White, 2))
            {
                g.DrawLine(p, minBtn.X + 12, minBtn.Y + 15, minBtn.Right - 12, minBtn.Y + 15);
                g.DrawLine(p, closeBtn.X + 12, closeBtn.Y + 8, closeBtn.Right - 12, closeBtn.Bottom - 8);
                g.DrawLine(p, closeBtn.Right - 12, closeBtn.Y + 8, closeBtn.X + 12, closeBtn.Bottom - 8);
            }
        }

        // Plain text title, outlined so it can be read on any picture.
        static void DrawName(Graphics g)
        {
            DrawOutlined(g, "SFV", 92f, Color.White, 22, 10);
            DrawOutlined(g, "EXTRA SETTINGS MOD", 31f, Accent, 30, 126);
        }

        static void DrawOutlined(Graphics g, string text, float px, Color color, float x, float y)
        {
            using (var path = new GraphicsPath())
            using (var f = new Font("Segoe UI Black", px, FontStyle.Italic, GraphicsUnit.Pixel))
            using (var p = new Pen(Color.FromArgb(215, 0, 0, 0), px / 14 + 3) { LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(color))
            {
                path.AddString(text, f.FontFamily, (int)f.Style, px, new PointF(x, y), StringFormat.GenericTypographic);
                g.DrawPath(p, path);
                g.FillPath(b, path);
            }
        }

        // ---------- Shades and panels ----------
        static readonly Color Glass = Color.FromArgb(172, 10, 10, 16);

        // Main screen: soft shade only behind the title, the options and the bottom bar.
        void ShadeMain(Graphics g)
        {
            int W = ClientSize.Width, H = ClientSize.Height;
            Fade(g, new Rectangle(0, 0, 640, 400), new PointF(200, 110), 130);
            Fade(g, new Rectangle(W - 560, -170, 860, 830), new PointF(W - 150, 240), 135);
            ShadeBottom(g, W, H);
        }

        // Costumes and stages: behind the title and the bottom bar.
        void ShadeLists(Graphics g)
        {
            int W = ClientSize.Width, H = ClientSize.Height;
            Slope(g, new Rectangle(0, 0, W, 190), 230, 0);
            ShadeBottom(g, W, H);
        }

        static void ShadeBottom(Graphics g, int W, int H) { Slope(g, new Rectangle(0, H - 110, W, 110), 0, 235); }

        // Oval spot that fades toward its edges.
        static void Fade(Graphics g, Rectangle r, PointF center, int alpha)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(r);
                using (var b = new PathGradientBrush(path) { CenterPoint = center, CenterColor = Color.FromArgb(alpha, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) } })
                {
                    b.SetSigmaBellShape(1f);
                    g.FillPath(b, path);
                }
            }
        }

        // From one transparency to another, top to bottom, with no visible step.
        static void Slope(Graphics g, Rectangle r, int top, int bottom)
        {
            using (var b = new LinearGradientBrush(new Rectangle(r.X, r.Y - 1, r.Width, r.Height + 2), Color.Black, Color.Black, 90f))
            {
                var mix = new ColorBlend(9);
                for (int i = 0; i < 9; i++)
                {
                    float t = i / 8f;
                    mix.Positions[i] = t;
                    mix.Colors[i] = Color.FromArgb((int)(top + (bottom - top) * t * t * (3 - 2 * t)), 0, 0, 0);
                }
                b.InterpolationColors = mix;
                g.FillRectangle(b, r);
            }
        }

        static void DrawPanel(Graphics g, Rectangle r, int alpha = 172)
        {
            using (var path = Rounded(r, 10))
            using (var b = new SolidBrush(Color.FromArgb(alpha, Glass)))
            using (var p = new Pen(Color.FromArgb(46, 255, 255, 255)))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
        }

        // Panel on the right: switches above and the three buttons, all the same size, below.
        void DrawOptions(Graphics g, int W)
        {
            int w = 318, x = W - 24 - 14 - w, y = 64, step = 44;
            DrawPanel(g, new Rectangle(x - 14, 50, w + 28, 394));
            padRect = new Rectangle(x, y, w, 30);
            chargeRect = new Rectangle(x, y + step, w, 30);
            toggleRect = new Rectangle(x, y + step * 2, w, 30);
            mineRect = new Rectangle(x, y + step * 3, w, 30);
            stageRect = new Rectangle(x, y + step * 4, w, 30);
            DrawToggle(g, padRect, knob4, pad, Language.T("option.controls"));
            DrawToggle(g, chargeRect, knob5, charge, Language.T("option.charge"));
            DrawToggle(g, toggleRect, knob, varied, Language.T("option.rivals"));
            DrawToggle(g, mineRect, knob6, mine, Language.T("option.me"));
            DrawToggle(g, stageRect, knob7, stages, Language.T("option.stages"));
            y += step * 5 + 12;
            poolBtn = new Rectangle(x, y, w, 34);
            stagesBtn = new Rectangle(x, y + step, w, 34);
            movesBtn = new Rectangle(x, y + step * 2, w, 34);
            DrawButton(g, poolBtn, Language.T("button.costumes") + "  ▶");
            DrawButton(g, stagesBtn, Language.T("button.stages") + "  ▶");
            DrawButton(g, movesBtn, Language.T("moves") + "  ▶");
        }

        // ---------- Language selector ----------
        void DrawLanguage(Graphics g, int W)
        {
            var mp = PointToClient(Cursor.Position);
            var gold = Color.FromArgb(255, 160, 30);
            langBtn = new Rectangle(W - 262, 11, 158, 26);
            using (var b = new SolidBrush(Glass)) g.FillRectangle(b, langBtn);
            using (var p = new Pen(Color.FromArgb(langOpen || langBtn.Contains(mp) ? 255 : 130, gold), 1.5f)) g.DrawRectangle(p, langBtn);
            DrawLangName(g, Language.Current, langBtn, Color.FromArgb(255, 235, 210));
            using (var b = new SolidBrush(gold))
                g.FillPolygon(b, new[] { new Point(langBtn.Right - 20, langBtn.Y + 10), new Point(langBtn.Right - 10, langBtn.Y + 10), new Point(langBtn.Right - 15, langBtn.Y + 16) });
            if (!langOpen) return;
            var box = new Rectangle(langBtn.X, langBtn.Bottom + 3, langBtn.Width, Language.All.Length * 25 + 6);
            using (var b = new SolidBrush(Color.FromArgb(255, 18, 14, 20))) g.FillRectangle(b, box);
            for (int i = 0; i < Language.All.Length; i++)
            {
                var r = langRects[i] = new Rectangle(box.X + 3, box.Y + 3 + i * 25, box.Width - 6, 25);
                bool hot = r.Contains(mp), now = Language.All[i] == Language.Current;
                if (hot || now) using (var b = new SolidBrush(hot ? gold : Color.FromArgb(70, gold))) g.FillRectangle(b, r);
                DrawLangName(g, Language.All[i], r, hot ? Color.Black : Color.FromArgb(255, 235, 210));
            }
            using (var p = new Pen(gold, 1.5f)) g.DrawRectangle(p, box);
        }

        // Each language, with its own name and its own font.
        static void DrawLangName(Graphics g, Language l, Rectangle r, Color c)
        {
            using (var f = Language.MakeFont(9.5f, Language.Weight.Normal, l))
            using (var b = new SolidBrush(c))
                g.DrawString(l.Name, f, b, r.X + 8, r.Y + (r.Height - g.MeasureString(l.Name, f).Height) / 2);
        }

        void SetLanguage(Language l)
        {
            chosen = l;
            Language.Use(l, root);
            SaveConfig();
            status = Language.T("help");
        }

        // PLAY: bottom left, plain red.
        void DrawPlay(Graphics g, Rectangle r, float t)
        {
            int slant = 18;
            using (var path = new GraphicsPath())
            {
                path.AddPolygon(new[] { new Point(r.X + slant, r.Y), new Point(r.Right, r.Y), new Point(r.Right - slant, r.Bottom), new Point(r.X, r.Bottom) });

                // Glow, only with the mouse over it.
                if (t > 0.01f)
                    for (int k = 8; k >= 1; k--)
                        using (var p = new Pen(Color.FromArgb((int)(t * (20 + 5 * Math.Sin(pulse))), Accent), k * 4)) { p.LineJoin = LineJoin.Round; g.DrawPath(p, path); }

                using (var b = new LinearGradientBrush(new Rectangle(r.X, r.Y - 1, r.Width, r.Height + 2), Accent, Accent2, 90f)) g.FillPath(b, path);

                string text = busy ? Language.T("starting") : Language.T("play");
                using (var f = Language.FitFont(g, text, 42f, Language.Weight.Black, r.Width - 120))
                {
                    var sz = g.MeasureString(text, f);
                    float arrow = busy ? 0 : 48, x = r.X + (r.Width - sz.Width - arrow) / 2 + arrow, y = r.Y + (r.Height - sz.Height) / 2;
                    if (!busy)
                    {
                        float ax = x - arrow + 6, ay = r.Y + r.Height / 2f;
                        using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, new[] { new PointF(ax, ay - 20), new PointF(ax + 31, ay), new PointF(ax, ay + 20) });
                    }
                    using (var sb = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.DrawString(text, f, sb, x + 2, y + 2);
                    using (var b = new SolidBrush(Color.White)) g.DrawString(text, f, b, x, y);
                }
            }
        }

        static void DrawToggle(Graphics g, Rectangle area, float k, bool value, string text)
        {
            var track = new Rectangle(area.X, area.Y + 4, 46, 22);
            using (var path = Rounded(track, 11))
            using (var b = new SolidBrush(Blend(Color.FromArgb(62, 62, 70), Color.FromArgb(255, 160, 30), k)))
            using (var p = new Pen(Color.FromArgb((int)(110 * (1 - k)), 255, 255, 255))) { g.FillPath(b, path); g.DrawPath(p, path); }
            int kx = track.X + 3 + (int)(k * (track.Width - 22));
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx, track.Y + 3, 16, 16);
            using (var f = Language.FitFont(g, text, 10.5f, Language.Weight.Semi, area.Right + 4 - track.Right - 10))
            using (var b = new SolidBrush(Color.FromArgb(value ? 255 : 205, 255, 235, 210)))
                g.DrawString(text, f, b, track.Right + 10, area.Y + 5);
        }

        void SaveConfig()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(ConfigFile, "costumes=" + (varied ? 1 : 0)
                    + Environment.NewLine + "controls=" + (pad ? 1 : 0)
                    + Environment.NewLine + "color=" + (randomColor ? 1 : 0) + Environment.NewLine + "mine=" + (mine ? 1 : 0) + Environment.NewLine + "stages=" + (stages ? 1 : 0) + Environment.NewLine + "charge=" + (charge ? 1 : 0)
                    + (chosen == null ? "" : Environment.NewLine + "language=" + chosen.Code));
            }
            catch { }
        }

        static GraphicsPath Rounded(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90);
            p.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
            p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
            p.AddArc(r.X, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
            p.CloseFigure();
            return p;
        }

        static Color Blend(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // ---------- Interaction ----------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (stagesOpen)
            {
                var m = e.Location;
                Cursor = backBtn.Contains(m) || allRect.Contains(m) || stageGroupRects.Any(r => r.Contains(m)) || StageAt(m) != null
                    || closeBtn.Contains(m) || minBtn.Contains(m) ? Cursors.Hand : Cursors.Default;
                return;
            }
            if (poolOpen)
            {
                var m = e.Location;
                Cursor = backBtn.Contains(m) || allRect.Contains(m) || colorRect.Contains(m) || groupRects.Any(r => r.Contains(m)) || CostumeAt(m) != null
                    || closeBtn.Contains(m) || minBtn.Contains(m) ? Cursors.Hand : Cursors.Default;
                return;
            }
            if (langOpen)
            {
                hover = false;
                Cursor = langBtn.Contains(e.Location) || langRects.Any(r => r.Contains(e.Location)) || closeBtn.Contains(e.Location) || minBtn.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
                return;
            }
            hover = playBtn.Contains(e.Location);
            Cursor = hover || movesBtn.Contains(e.Location) || langBtn.Contains(e.Location) || poolBtn.Contains(e.Location) || stagesBtn.Contains(e.Location) || stageRect.Contains(e.Location) || mineRect.Contains(e.Location) || padRect.Contains(e.Location) || chargeRect.Contains(e.Location) || toggleRect.Contains(e.Location) || closeBtn.Contains(e.Location) || minBtn.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }
        protected override void OnMouseLeave(EventArgs e) { hover = false; }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (closeBtn.Contains(e.Location)) { Close(); return; }
            if (minBtn.Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
            if (stagesOpen)
            {
                if (!ClickStages(e.Location)) { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); }
                return;
            }
            if (poolOpen)
            {
                if (!ClickPool(e.Location)) { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); }
                return;
            }
            if (langOpen)
            {
                langOpen = false;                   // a click outside the list only closes it
                for (int i = 0; i < langRects.Length; i++) if (langRects[i].Contains(e.Location)) SetLanguage(Language.All[i]);
                return;
            }
            if (langBtn.Contains(e.Location)) { langOpen = true; return; }
            if (poolBtn.Contains(e.Location)) { OpenPool(); return; }
            if (stagesBtn.Contains(e.Location)) { OpenStages(); return; }
            if (stageRect.Contains(e.Location))
            {
                stages = !stages;
                SaveConfig();
                status = stages ? Language.T("msg.stages.on")
                                : Language.T("msg.stages.off");
                return;
            }
            if (toggleRect.Contains(e.Location))
            {
                varied = !varied;
                SaveConfig();
                status = varied ? Language.T("msg.rivals.on")
                                : Language.T("msg.rivals.off");
                return;
            }
            if (padRect.Contains(e.Location))
            {
                pad = !pad;
                SaveConfig();
                status = pad ? Language.T("msg.controls.on")
                             : Language.T("msg.controls.off");
                return;
            }
            if (mineRect.Contains(e.Location))
            {
                mine = !mine;
                SaveConfig();
                status = mine ? Language.T("msg.me.on")
                              : Language.T("msg.me.off");
                return;
            }
            if (chargeRect.Contains(e.Location))
            {
                charge = !charge;
                SaveConfig();
                status = charge ? Language.T("msg.charge.on")
                                : Language.T("msg.charge.off");
                return;
            }
            if (movesBtn.Contains(e.Location)) { ShowMoves(); return; }
            if (playBtn.Contains(e.Location)) { Play(); return; }
            ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); // drag the window
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (stagesOpen) { if (e.KeyCode == Keys.Escape) CloseStages(); return; }
            if (poolOpen) { if (e.KeyCode == Keys.Escape) ClosePool(); return; }
            if (langOpen) { if (e.KeyCode == Keys.Escape) langOpen = false; return; }
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) Play();
            else if (e.KeyCode == Keys.Escape) Close();
        }

        // ---------- COSTUMES screen ----------
        sealed class Costume { public string Cod, Who, Folder, Group, Name; public int Colors; public bool Sure, On = true;
            public string Label { get { return Sure ? Name : Name.Replace("Unnamed", Language.T("group.unnamed")); } } }
        static readonly string[] Groups = { "Basics", "Nostalgia", "Summer", "School", "Professions", "Sports", "Holidays", "Halloween",
            "Track suits", "Esports track suits", "Capcom Pro Tour", "Crossovers", "Brands", "Specials", "Unnamed" };
        static string GroupName(string g)
        {
            string key = "group." + g.ToLowerInvariant().Replace(' ', '_'), t = Language.T(key);
            return t == key ? g : t;             // Capcom Pro Tour is a name: it is not translated
        }
        static readonly string PoolFile = Path.Combine(DataDir, "costume_choices.txt");
        readonly List<Costume> costumes = new List<Costume>();
        readonly HashSet<string> imported = new HashSet<string>();
        bool poolOpen, randomColor = true;
        float knobColor = 1f;
        int poolGroup, poolTop;                     // group shown (-1 = all) and first visible row
        Rectangle poolBtn, backBtn, allRect, colorRect;
        readonly Rectangle[] groupRects = new Rectangle[15];
        static readonly Rectangle PoolList = new Rectangle(400, 158, 690, 430);
        const int PoolRow = 30, PoolLines = 14;

        void LoadPool()
        {
            try
            {
                var json = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(root, @"engine\costumes.json")));
                foreach (var who in json)
                {
                    var p = (Dictionary<string, object>)who.Value;
                    foreach (Dictionary<string, object> t in (object[])p["costumes"])
                        costumes.Add(new Costume { Cod = who.Key, Who = (string)p["name"], Folder = (string)t["c"], Colors = (int)t["n"],
                            Group = (string)t["g"], Name = (string)t["t"], Sure = (bool)t["ok"] });
                }
                var off = new HashSet<string>();
                var on = new HashSet<string>();      // the unnamed ones start turned off
                if (File.Exists(PoolFile))
                    foreach (string l in File.ReadAllLines(PoolFile))
                    {
                        var w = l.Split(' ');
                        if (w.Length == 3) (w[0] == "off" ? off : w[0] == "unnamed" ? on : imported).Add(w[1] + " " + w[2]);
                    }
                // excluded_costumes.txt: each line is imported once; after that, this screen decides.
                string old = Path.Combine(root, "excluded_costumes.txt");
                bool news = false;
                if (File.Exists(old))
                    foreach (string l in File.ReadAllLines(old))
                    {
                        var w = l.Split('#')[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (w.Length == 2 && imported.Add((w[0] + " " + w[1]).ToUpperInvariant())) { off.Add((w[0] + " " + w[1]).ToUpperInvariant()); news = true; }
                    }
                foreach (var c in costumes) c.On = !off.Contains(c.Cod + " " + c.Folder) && (c.Sure || on.Contains(c.Cod + " " + c.Folder));
                if (news) SavePool();
            }
            catch (Exception ex) { LogL("Costumes: " + ex.Message); }
        }

        void SavePool()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllLines(PoolFile, costumes.Where(c => c.On != c.Sure).Select(c => (c.On ? "unnamed " : "off ") + c.Cod + " " + c.Folder)
                    .Concat(imported.Select(i => "imported " + i)));
            }
            catch (Exception ex) { status = Language.T("error.save", ex.Message); }
        }

        List<Costume> Listed() { return poolGroup < 0 ? costumes : costumes.Where(c => c.Group == Groups[poolGroup]).ToList(); }
        int PoolMax() { return Math.Max(0, (Listed().Count + 1) / 2 - PoolLines); }
        static float Share(ICollection<Costume> l) { return l.Count == 0 ? 0f : l.All(c => c.On) ? 1f : l.Any(c => c.On) ? 0.5f : 0f; }

        // Group or everything: if something is off, all of it is turned on; if all of it was on, it is turned off.
        void Flip(ICollection<Costume> l, string what)
        {
            if (l.Count == 0) { status = Language.T("costumes.empty"); return; }
            // "All costumes" does not turn on the unnamed ones; it does turn them off.
            bool mixed = l.Any(c => c.Sure), on = Share(mixed ? l.Where(c => c.Sure).ToList() : l) < 1f;
            foreach (var c in l) c.On = on && (c.On || c.Sure || !mixed);
            SavePool();
            status = Language.T(on ? "msg.all.on" : "msg.all.off", what) + (costumes.Any(c => c.On) ? "" : "  " + Language.T("msg.no_costumes"));
        }

        static void DrawSwitch(Graphics g, int x, int y, float k)
        {
            var track = new Rectangle(x, y, 38, 18);
            using (var path = Rounded(track, 9))
            using (var b = new SolidBrush(Blend(Color.FromArgb(62, 62, 70), Color.FromArgb(255, 160, 30), k)))
            using (var p = new Pen(Color.FromArgb((int)(110 * (1 - k)), 255, 255, 255))) { g.FillPath(b, path); g.DrawPath(p, path); }
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x + 3 + (int)(k * 20), y + 3, 12, 12);
        }

        void DrawButton(Graphics g, Rectangle r, string text)
        {
            bool hot = r.Contains(PointToClient(Cursor.Position));
            var gold = Color.FromArgb(255, 160, 30);
            using (var b = new SolidBrush(hot ? gold : Glass)) g.FillRectangle(b, r);
            using (var p = new Pen(gold, 1.5f)) g.DrawRectangle(p, r);
            using (var f = Language.FitFont(g, text, 9f, Language.Weight.Bold, r.Width - 4))
            using (var b = new SolidBrush(hot ? Color.Black : gold))
            {
                var sz = g.MeasureString(text, f);
                g.DrawString(text, f, b, r.X + (r.Width - sz.Width) / 2, r.Y + (r.Height - sz.Height) / 2);
            }
        }

        // Title of COSTUMES and STAGES, with the count right after it.
        static void DrawTitle(Graphics g, string title, int on, int total)
        {
            string count = Language.T("counter", on, total);
            float x;
            using (var f = Language.FitFont(g, title, 30f, Language.Weight.Black, 560))
            using (var b = new SolidBrush(Color.White))
            {
                g.DrawString(title, f, b, 36, 16);
                x = 36 + g.MeasureString(title, f).Width + 6;
            }
            using (var f = Language.FitFont(g, count, 10.5f, Language.Weight.Normal, 870 - x))
            using (var b = new SolidBrush(Color.FromArgb(255, 210, 120))) g.DrawString(count, f, b, x, 42);
        }

        void DrawPool(Graphics g)
        {
            DrawTitle(g, Language.T("costumes.title"), costumes.Count(c => c.On), costumes.Count);
            backBtn = new Rectangle(880, 34, 120, 28);
            DrawButton(g, backBtn, "◀  " + Language.T("back"));

            DrawPanel(g, new Rectangle(30, 92, 350, 502), 200);
            DrawPanel(g, new Rectangle(390, 92, 706, 502), 200);
            allRect = new Rectangle(44, 98, 322, 36);
            colorRect = new Rectangle(406, 100, 330, 30);
            DrawToggle(g, allRect, Share(costumes.Where(c => c.Sure).ToList()), costumes.Any(c => c.On), Language.T("costumes.all"));
            DrawToggle(g, colorRect, knobColor, randomColor, randomColor ? Language.T("costumes.color") : Language.T("costumes.color.off"));
            using (var p = new Pen(Color.FromArgb(255, 150, 30), 2)) { g.DrawLine(p, 44, 138, 366, 138); g.DrawLine(p, 406, 138, 1080, 138); }

            using (var small = Language.MakeFont(9f, Language.Weight.Normal))
            using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                for (int i = 0; i < Groups.Length; i++)
                {
                    var l = costumes.Where(c => c.Group == Groups[i]).ToList();
                    var r = groupRects[i] = new Rectangle(38, 144 + i * 30, 334, 28);
                    if (i == poolGroup) using (var b = new SolidBrush(Color.FromArgb(60, 255, 160, 30))) g.FillRectangle(b, r);
                    DrawSwitch(g, r.X + 8, r.Y + 5, Share(l));
                    using (var b = new SolidBrush(Color.FromArgb(l.Any(c => c.On) ? 255 : 195, 255, 235, 210)))
                    {
                        using (var f = Language.FitFont(g, GroupName(Groups[i]), 10.5f, Language.Weight.Semi, 210)) g.DrawString(GroupName(Groups[i]), f, b, r.X + 56, r.Y + 4);
                        string n = l.Count(c => c.On) + " / " + l.Count;
                        g.DrawString(n, small, b, r.Right - 10 - g.MeasureString(n, small).Width, r.Y + 6);
                    }
                }
                var shown = Listed();
                poolTop = Math.Max(0, Math.Min(poolTop, PoolMax()));
                for (int k = poolTop * 2; k < shown.Count && k < (poolTop + PoolLines) * 2; k++)
                {
                    var c = shown[k];
                    var r = PoolCell(k - poolTop * 2);
                    DrawSwitch(g, r.X, r.Y + 6, c.On ? 1f : 0f);
                    using (var b = new SolidBrush(Color.FromArgb(c.On ? 255 : 195, 255, 235, 210)))
                        g.DrawString(c.Who + " · " + c.Label, small, b, new RectangleF(r.X + 44, r.Y + 6, r.Width - 74, 20), fmt);
                    using (var b = new SolidBrush(c.Sure ? Color.FromArgb(190, 255, 255, 255) : Color.FromArgb(255, 196, 40)))
                        g.DrawString(c.Sure ? c.Colors.ToString() : c.Colors + " ?", small, b, r.Right - 30, r.Y + 6);
                }
                if (shown.Count == 0) using (var b = new SolidBrush(Color.FromArgb(170, 255, 235, 210))) g.DrawString(Language.T("costumes.empty"), small, b, PoolList.X + 8, PoolList.Y);
                int max = PoolMax();
                if (max > 0)
                {
                    int h = Math.Max(30, PoolList.Height * PoolLines / (max + PoolLines));
                    using (var b = new SolidBrush(Color.FromArgb(200, 255, 160, 30))) g.FillRectangle(b, 1086, PoolList.Y - 8 + (PoolList.Height - h) * poolTop / max, 5, h);
                }
            }
        }

        static Rectangle PoolCell(int k) { return new Rectangle(PoolList.X + 8 + k % 2 * 340, PoolList.Y - 10 + k / 2 * PoolRow, 332, PoolRow); }

        Costume CostumeAt(Point p)
        {
            var shown = Listed();
            for (int k = 0; k < PoolLines * 2 && poolTop * 2 + k < shown.Count; k++) if (PoolCell(k).Contains(p)) return shown[poolTop * 2 + k];
            return null;
        }

        void OpenPool()
        {
            poolOpen = true;
            hover = false;
            status = costumes.Count == 0 ? Language.T("error.file", "engine\\costumes.json") : Language.T("costumes.help");
        }

        void ClosePool() { poolOpen = false; status = Language.T("help"); }

        // Returns false if the click hits nothing (then the window is dragged).
        bool ClickPool(Point p)
        {
            if (backBtn.Contains(p)) { ClosePool(); return true; }
            if (allRect.Contains(p)) { Flip(costumes, Language.T("costumes.all")); return true; }
            if (colorRect.Contains(p))
            {
                randomColor = !randomColor;
                SaveConfig();
                status = randomColor ? Language.T("msg.color.on") : Language.T("msg.color.off");
                return true;
            }
            for (int i = 0; i < Groups.Length; i++)
                if (groupRects[i].Contains(p))
                {
                    if (p.X < groupRects[i].X + 52) Flip(costumes.Where(c => c.Group == Groups[i]).ToList(), GroupName(Groups[i]));
                    if (poolGroup != i) { poolGroup = i; poolTop = 0; }
                    return true;
                }
            var hit = CostumeAt(p);
            if (hit == null) return false;
            hit.On = !hit.On;
            SavePool();
            status = Language.T(hit.On ? "msg.one.on" : "msg.one.off", hit.Who + " · " + hit.Label)
                + (hit.Sure ? "" : "  " + Language.T("msg.unconfirmed_name"))
                + (costumes.Any(c => c.Cod == hit.Cod && c.On) ? "" : "  " + Language.T("msg.none_left"));
            return true;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (stagesOpen) stageTop = Math.Max(0, Math.Min(StageMax(), stageTop - Math.Sign(e.Delta) * 3));
            else if (poolOpen) poolTop = Math.Max(0, Math.Min(PoolMax(), poolTop - Math.Sign(e.Delta) * 3));
        }

        // ---------- STAGES screen ----------
        sealed class Stage { public string Cod, Name, Group; public bool Sure, GroupSure, On = true; }
        static readonly string[] StageGroups = { "All", "Day", "Night", "Classics", "Capcom Pro Tour", "Others" };
        static readonly string StageFile = Path.Combine(DataDir, "stage_choices.txt");
        readonly List<Stage> stageList = new List<Stage>();
        readonly Rectangle[] stageGroupRects = new Rectangle[6];
        bool stagesOpen;
        int stageGroup, stageTop;                   // group shown (0 = all) and first visible row
        Rectangle stagesBtn;

        void LoadStages()
        {
            try
            {
                foreach (Dictionary<string, object> s in (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(root, @"engine\stages.json"))))
                    stageList.Add(new Stage { Cod = (string)s["c"], Name = (string)s["t"], Group = (string)s["g"], Sure = (bool)s["ok"], GroupSure = (bool)s["gok"] });
                if (File.Exists(StageFile))
                {
                    var off = new HashSet<string>(File.ReadAllLines(StageFile));
                    foreach (var s in stageList) s.On = !off.Contains("off " + s.Cod);
                }
            }
            catch (Exception ex) { LogL("Stages: " + ex.Message); }
        }

        void SaveStages()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllLines(StageFile, stageList.Where(s => !s.On).Select(s => "off " + s.Cod));
            }
            catch (Exception ex) { status = Language.T("error.save", ex.Message); }
        }

        List<Stage> StagesIn(int g) { return g == 0 ? stageList : stageList.Where(s => s.Group == StageGroups[g]).ToList(); }
        int StageMax() { return Math.Max(0, (StagesIn(stageGroup).Count + 1) / 2 - PoolLines); }
        static float StageShare(ICollection<Stage> l) { return l.Count == 0 ? 0f : l.All(s => s.On) ? 1f : l.Any(s => s.On) ? 0.5f : 0f; }

        void FlipStages(ICollection<Stage> l, string what)
        {
            if (l.Count == 0) { status = Language.T("stages.empty"); return; }
            bool on = StageShare(l) < 1f;
            foreach (var s in l) s.On = on;
            SaveStages();
            status = Language.T(on ? "msg.all.on" : "msg.all.off", what) + NoStages();
        }

        string NoStages() { return stageList.Any(s => s.On) ? "" : "  " + Language.T("msg.no_stages"); }

        void DrawStages(Graphics g)
        {
            DrawTitle(g, Language.T("stages.title"), stageList.Count(s => s.On), stageList.Count);
            backBtn = new Rectangle(880, 34, 120, 28);
            DrawButton(g, backBtn, "◀  " + Language.T("back"));
            DrawPanel(g, new Rectangle(30, 92, 350, 502), 200);
            DrawPanel(g, new Rectangle(390, 92, 706, 502), 200);
            allRect = new Rectangle(44, 98, 322, 36);
            DrawToggle(g, allRect, StageShare(stageList), stageList.Any(s => s.On), Language.T("stages.all"));
            using (var p = new Pen(Color.FromArgb(255, 150, 30), 2)) { g.DrawLine(p, 44, 138, 366, 138); g.DrawLine(p, 406, 138, 1080, 138); }

            using (var bold = Language.MakeFont(10.5f, Language.Weight.Semi))
            using (var small = Language.MakeFont(9f, Language.Weight.Normal))
            using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                using (var b = new SolidBrush(Color.FromArgb(255, 255, 235, 210))) g.DrawString(GroupName(StageGroups[stageGroup]), bold, b, 406, 106);
                for (int i = 0; i < StageGroups.Length; i++)
                {
                    var l = StagesIn(i);
                    var r = stageGroupRects[i] = new Rectangle(38, 144 + i * 30, 334, 28);
                    if (i == stageGroup) using (var b = new SolidBrush(Color.FromArgb(60, 255, 160, 30))) g.FillRectangle(b, r);
                    DrawSwitch(g, r.X + 8, r.Y + 5, StageShare(l));
                    using (var b = new SolidBrush(Color.FromArgb(l.Any(s => s.On) ? 255 : 195, 255, 235, 210)))
                    {
                        using (var f = Language.FitFont(g, GroupName(StageGroups[i]), 10.5f, Language.Weight.Semi, 210)) g.DrawString(GroupName(StageGroups[i]), f, b, r.X + 56, r.Y + 4);
                        string n = l.Count(s => s.On) + " / " + l.Count;
                        g.DrawString(n, small, b, r.Right - 10 - g.MeasureString(n, small).Width, r.Y + 6);
                    }
                }
                var shown = StagesIn(stageGroup);
                stageTop = Math.Max(0, Math.Min(stageTop, StageMax()));
                for (int k = stageTop * 2; k < shown.Count && k < (stageTop + PoolLines) * 2; k++)
                {
                    var s = shown[k];
                    var r = PoolCell(k - stageTop * 2);
                    DrawSwitch(g, r.X, r.Y + 6, s.On ? 1f : 0f);
                    using (var b = new SolidBrush(Color.FromArgb(s.On ? 255 : 195, 255, 235, 210)))
                        g.DrawString(s.Name, small, b, new RectangleF(r.X + 44, r.Y + 6, r.Width - 74, 20), fmt);
                    if (!s.Sure || !s.GroupSure) using (var b = new SolidBrush(Color.FromArgb(255, 196, 40))) g.DrawString("?", small, b, r.Right - 30, r.Y + 6);
                }
                if (shown.Count == 0) using (var b = new SolidBrush(Color.FromArgb(170, 255, 235, 210))) g.DrawString(Language.T("stages.empty"), small, b, PoolList.X + 8, PoolList.Y);
                int max = StageMax();
                if (max > 0)
                {
                    int h = Math.Max(30, PoolList.Height * PoolLines / (max + PoolLines));
                    using (var b = new SolidBrush(Color.FromArgb(200, 255, 160, 30))) g.FillRectangle(b, 1086, PoolList.Y - 8 + (PoolList.Height - h) * stageTop / max, 5, h);
                }
            }
        }

        Stage StageAt(Point p)
        {
            var shown = StagesIn(stageGroup);
            for (int k = 0; k < PoolLines * 2 && stageTop * 2 + k < shown.Count; k++) if (PoolCell(k).Contains(p)) return shown[stageTop * 2 + k];
            return null;
        }

        void OpenStages()
        {
            stagesOpen = true;
            hover = false;
            status = stageList.Count == 0 ? Language.T("error.file", "engine\\stages.json") : Language.T("stages.help");
        }

        void CloseStages() { stagesOpen = false; status = Language.T("help"); }

        // Returns false if the click hits nothing (then the window is dragged).
        bool ClickStages(Point p)
        {
            if (backBtn.Contains(p)) { CloseStages(); return true; }
            if (allRect.Contains(p)) { FlipStages(stageList, Language.T("stages.all")); return true; }
            for (int i = 0; i < StageGroups.Length; i++)
                if (stageGroupRects[i].Contains(p))
                {
                    if (p.X < stageGroupRects[i].X + 52) FlipStages(StagesIn(i), GroupName(StageGroups[i]));
                    if (stageGroup != i) { stageGroup = i; stageTop = 0; }
                    return true;
                }
            var hit = StageAt(p);
            if (hit == null) return false;
            hit.On = !hit.On;
            SaveStages();
            status = Language.T(hit.On ? "msg.one.on" : "msg.one.off", hit.Name) + (hit.GroupSure ? "" : "  " + Language.T("msg.unconfirmed_group")) + NoStages();
            return true;
        }

        // ---------- Move list ----------
        void ShowMoves()
        {
            string html = Path.Combine(root, "moves.html");
            if (!File.Exists(html)) { status = Language.T("error.moves"); return; }
            try                                     // it is left written in the chosen language; the texts come from the languages folder
            {
                string old = File.ReadAllText(html), page = Language.Page(old);
                if (page != old)
                    try { File.WriteAllText(html, page); }
                    catch (Exception) { Directory.CreateDirectory(DataDir); html = Path.Combine(DataDir, "moves.html"); File.WriteAllText(html, page); }
            }
            catch (Exception ex) { LogL("Move list: " + ex.Message); }
            try { Process.Start(new ProcessStartInfo(html) { UseShellExecute = true }); }
            catch (Exception ex) { status = Language.T("error.table", ex.Message); }
        }

        // ---------- Launch ----------
        const string GameName = "Street Fighter V", GameProcess = "StreetFighterV";

        // StreetFighterV.exe of the game folder that contains the mod (up to 3 folders up).
        string GameExe()
        {
            var dir = Directory.GetParent(root);
            for (int up = 0; dir != null && up < 3; up++, dir = dir.Parent)
            {
                string exe = Path.Combine(dir.FullName, GameProcess + ".exe");
                if (File.Exists(exe)) return exe;
            }
            return null;
        }

        async void Play()
        {
            if (busy) return;
            if (Process.GetProcessesByName(GameProcess).Length > 0)
            { status = Language.T("status.already_open"); return; }
            busy = true;
            SaveConfig();
            LogL("PLAY | controls=" + pad + " charge=" + charge + " costumes=" + varied + " me=" + mine + " stages=" + stages);
            try
            {
                string exe = GameExe();
                if (exe == null) { status = Language.T("status.no_game"); LogL("StreetFighterV.exe was not found above " + root); return; }
                status = Language.T("status.starting", GameName);
                // With everything off the game is not touched: it is plain SFV.
                bool mod = pad || charge || varied || mine || (stages && stageList.Any(s => s.On));
                string warning = null;
                if (mod)
                {
                    string script = Path.Combine(root, @"engine\sfv_mod.py");
                    string pyw = FindPython();
                    if (!File.Exists(script) || pyw == null) { warning = Language.T("status.no_mod"); LogL("The mod is not active: the engine or runtime folder is missing."); }
                    else RunPy(pyw, script, "controls=" + (pad ? 1 : 0) + " charge=" + (charge ? 1 : 0) + " costumes=" + (varied ? 1 : 0) + " me=" + (mine ? 1 : 0) + " color=" + (randomColor ? 1 : 0)
                               + " stages=" + (stages ? 1 : 0));
                }
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
                for (int s = 0; s < 120; s++)
                {
                    await Task.Delay(1000);
                    if (GameWindow() != IntPtr.Zero)
                    {
                        status = warning ?? Language.T("status.running", GameName);
                        await Task.Delay(1500);
                        if (warning == null) WindowState = FormWindowState.Minimized;
                        break;
                    }
                    if (s == 119) { status = Language.T("status.late"); }
                }
            }
            catch (Exception ex) { status = Language.T("status.error", ex.Message); LogL("Error: " + ex.Message); }
            finally { busy = false; }
        }

        // ---------- Game window (only checks whether it exists; it is not touched) ----------
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        // SFV is two processes with the same name: the right one owns the UnrealWindow window.
        static IntPtr GameWindow()
        {
            IntPtr h = FindWindow("UnrealWindow", null);
            if (h == IntPtr.Zero) return IntPtr.Zero;
            uint pid; GetWindowThreadProcessId(h, out pid);
            try { using (var p = Process.GetProcessById((int)pid)) return p.ProcessName == GameProcess ? h : IntPtr.Zero; }
            catch { return IntPtr.Zero; }
        }

        Process RunPy(string pyw, string script, string args)
        {
            string line = "\"" + script + "\"" + (string.IsNullOrEmpty(args) ? "" : " " + args);
            LogL("Running: " + Path.GetFileName(pyw) + " " + Path.GetFileName(script) + " " + args);
            try
            {
                return Process.Start(new ProcessStartInfo(pyw, line)
                    { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(script) });
            }
            catch (Exception ex) { LogL("Could not run: " + ex.Message); return null; }
        }

        // Log in two places: %LOCALAPPDATA%\SFV Extra Settings Mod and next to the launcher (logs folder).
        static void LogL(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine;
            foreach (string dir in new[] { DataDir, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs") })
            {
                try { Directory.CreateDirectory(dir); File.AppendAllText(Path.Combine(dir, "launcher.log"), line); }
                catch (Exception ex) { try { File.AppendAllText(Path.Combine(Path.GetTempPath(), ModName + ".log"), line + "  error: " + ex.Message + Environment.NewLine); } catch { } }
            }
        }

        // The portable Python with Frida that comes with the mod (runtime folder). Nothing has to be installed.
        string FindPython()
        {
            string dir = Path.Combine(root, "runtime"), exe = Path.Combine(dir, "pythonw.exe");
            return File.Exists(exe) && Directory.Exists(Path.Combine(dir, @"Lib\site-packages\frida")) ? exe : null;
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (new Mutex(true, @"Local\SFVExtraSettingsMod.Launcher", out first))
            {
                if (!first) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                Application.Run(new LauncherForm(root));
            }
        }
    }
}
