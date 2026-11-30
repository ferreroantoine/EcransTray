using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EcransTray
{
    // Panneau façon Twinkle Tray / Windows 11 qui s'ouvre au-dessus de l'icône.
    class Flyout : Form
    {
        class Hit
        {
            public RectangleF R;
            public Action Click;
            public bool Card;
        }

        public class Palette
        {
            public Color Popup, Knob, Bg, Card, CardHover, Text, Sub, Border, Accent, OnAccent, Warn;
        }

        readonly App app;
        readonly float s;                      // facteur DPI
        readonly string iconFont;
        readonly List<Hit> hits = new List<Hit>();

        class Slider { public RectangleF Track; public string Gdi; public int Value; }
        readonly List<Slider> sliders = new List<Slider>();
        Slider dragging;
        readonly Dictionary<string, int> pendingHz = new Dictionary<string, int>();
        string hzOpenGdi;            // écran dont la liste des fréquences est ouverte
        RectangleF hzOpenAnchor;
        Hit hover;
        Palette p;
        List<DisplayTarget> targets = new List<DisplayTarget>();
        int expected;
        public DateTime HiddenAt = DateTime.MinValue;
        readonly Timer fade = new Timer();

        const float W = 400;

        // glyphes Segoe Fluent Icons / MDL2
        const string GMonitor = "", GSun = "", GMoon = "", GRefresh = "",
                     GSettings = "", GClose = "", GLog = "", GChevron = "\uE70D", GChevronUp = "\uE70E", GCheck = "\uE73E", GDisplay = "\uE7F8", GPower = "", GLink = "";

        public Flyout(App app)
        {
            this.app = app;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            using (Graphics g = CreateGraphics()) s = g.DpiX / 96f;
            iconFont = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

            fade.Interval = 12;
            fade.Tick += delegate
            {
                Opacity = Math.Min(1.0, Opacity + 0.15);
                if (Opacity >= 1.0) fade.Stop();
            };

            Deactivate += delegate { HideFlyout(); };
            Brightness.Updated += delegate
            {
                if (IsHandleCreated) BeginInvoke((Action)delegate { if (Visible) Invalidate(); });
            };
            KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Escape) return;
                if (hzOpenGdi != null) { hzOpenGdi = null; Invalidate(); }
                else HideFlyout();
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80;          // WS_EX_TOOLWINDOW : pas dans Alt+Tab
                cp.ClassStyle |= 0x20000;    // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2;   // DWMWCP_ROUND
            DwmSetWindowAttribute(Handle, 33, ref round, 4);
        }

        // ---------- ouverture / fermeture ----------

        public void Toggle()
        {
            if (Visible) { HideFlyout(); return; }
            if ((DateTime.Now - HiddenAt).TotalMilliseconds < 250) return;   // clic qui vient de fermer
            ShowFlyout();
        }

        public void ShowFlyout()
        {
            p = LoadPalette();
            BackColor = p.Bg;
            int dark = IsLightTheme() ? 0 : 1;
            if (IsHandleCreated) DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            RefreshState();
            Brightness.RequestRefresh();

            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int w = (int)(W * s), h = (int)Render(null);
            int margin = (int)(12 * s);
            Bounds = new Rectangle(wa.Right - w - margin, wa.Bottom - h - margin, w, h);

            Opacity = 0;
            Show();
            if (IsHandleCreated) DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            Activate();
            fade.Start();
        }

        public void HideFlyout()
        {
            if (!Visible) return;
            fade.Stop();
            hzOpenGdi = null;
            Hide();
            HiddenAt = DateTime.Now;
        }

        public void RefreshState()
        {
            targets = Displays.GetActive();
            expected = app.Expected;
            if (Visible)
            {
                int h = (int)Render(null);
                if (h != Height) { Top = Bottom - h; Height = h; }
                Invalidate();
            }
        }

        void RefreshSoon(int ms)
        {
            Timer t = new Timer();
            t.Interval = ms;
            t.Tick += delegate { t.Stop(); t.Dispose(); RefreshState(); };
            t.Start();
        }

        // ---------- rendu ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(p.Bg);
            Render(e.Graphics);
        }

        // Dessine (ou mesure si g == null) et renvoie la hauteur totale en pixels.
        float Render(Graphics g)
        {
            if (g != null)
            {
                hits.Clear();
                sliders.Clear();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            }
            float pad = 16 * s, w = W * s, inner = w - 2 * pad;
            float y = pad;

            // En-tête
            if (g != null)
            {
                Text2(g, "Écrans", 20, FontStyle.Bold, p.Text, pad, y, inner, 28 * s, false);
                bool missing = targets.Count < expected;
                string status = targets.Count + " / " + expected + " actifs";
                Text2(g, status, 12, FontStyle.Regular, missing ? p.Warn : p.Sub, pad, y, inner, 28 * s, true);
            }
            y += 28 * s + 14 * s;

            // Cartes écrans : nom + HDR en haut, luminosité en bas
            foreach (DisplayTarget t in targets)
            {
                DisplayTarget target = t;
                float ch = 104 * s;
                RectangleF card = new RectangleF(pad, y, inner, ch);
                if (g != null)
                {
                    bool isOff = app.IsScreenOff(t.Gdi);
                    FillRound(g, card, 8 * s, p.Card);
                    Glyph(g, GMonitor, 20, isOff ? p.Sub : p.Text, new RectangleF(card.X + 14 * s, card.Y + 8 * s, 28 * s, 44 * s));
                    int knownHz = app.KnownMaxHz(t.Name);
                    bool degraded = !isOff && t.MaxHz > 0 && t.MaxHz < knownHz;

                    // bouton fréquence "280 Hz ⌄", à gauche de la zone HDR
                    int shownHz = t.CurrentHz;
                    int pend;
                    if (t.Gdi != null && pendingHz.TryGetValue(t.Gdi, out pend)) shownHz = pend;
                    string hzText = shownHz + " Hz";
                    float hzW;
                    using (Font hf = UiFont(12, FontStyle.Bold)) hzW = TextRenderer.MeasureText(hzText, hf).Width + 28 * s;
                    float hdrX = card.Right - 104 * s;
                    RectangleF hzr = new RectangleF(hdrX - 4 * s - hzW, card.Y + 14 * s, hzW, 28 * s);
                    bool canPick = !isOff && t.Rates.Count > 1;
                    bool open = hzOpenGdi != null && hzOpenGdi == t.Gdi;
                    Hit hzh = null;
                    if (canPick)
                    {
                        string gdiKey = t.Gdi;
                        RectangleF anchor = hzr;
                        hzh = AddHit(hzr, delegate
                        {
                            if (hzOpenGdi == gdiKey) hzOpenGdi = null;
                            else { hzOpenGdi = gdiKey; hzOpenAnchor = anchor; }
                            Invalidate();
                        }, true);
                    }
                    Color chipBg = open ? p.CardHover : (hzh != null && hzh == hover ? p.CardHover : Color.FromArgb(20, p.Text));
                    FillRound(g, hzr, 6 * s, chipBg);
                    if (open)
                        using (GraphicsPath op = Round(hzr, 6 * s))
                        using (Pen pen = new Pen(p.Accent, 1.4f * s)) g.DrawPath(pen, op);
                    Text2(g, hzText, 12, FontStyle.Bold, degraded ? p.Warn : (isOff ? p.Sub : p.Text), hzr.X + 8 * s, hzr.Y, hzW - 24 * s, hzr.Height, false);
                    if (canPick) Glyph(g, open ? GChevronUp : GChevron, 9, p.Sub, new RectangleF(hzr.Right - 20 * s, hzr.Y, 14 * s, hzr.Height));

                    // bouton marche/arrêt de cet écran seul, à gauche du bouton fréquence
                    RectangleF pz = new RectangleF(hzr.X - 4 * s - 32 * s, card.Y + 12 * s, 32 * s, 32 * s);
                    Hit ph = AddHit(pz, delegate { app.ToggleScreenPower(target.Gdi); Invalidate(); }, true);
                    if (isOff) FillRound(g, pz, 6 * s, p.Accent);
                    else if (ph == hover) FillRound(g, pz, 6 * s, p.CardHover);
                    Glyph(g, GPower, 14, isOff ? p.OnAccent : p.Sub, pz);

                    // nom + sous-titre
                    float nameW = pz.X - 4 * s - (card.X + 54 * s);
                    Text2(g, t.Name, 14, FontStyle.Bold, isOff ? p.Sub : p.Text, card.X + 54 * s, card.Y + 10 * s, nameW, 20 * s, false);
                    string sub = isOff ? "Éteint"
                        : degraded ? "Limité (max " + knownHz + " Hz)"
                        : (t.Width > 0 ? t.Width + " × " + t.Height : "");
                    Text2(g, sub, 12, FontStyle.Regular, isOff || degraded ? p.Warn : p.Sub, card.X + 54 * s, card.Y + 30 * s, nameW, 18 * s, false);

                    if (t.HdrSupported)
                    {
                        RectangleF hz = new RectangleF(card.Right - 104 * s, card.Y + 8 * s, 96 * s, 40 * s);
                        Hit hh = AddHit(hz, delegate
                        {
                            if (!Displays.SetHdr(target, !target.HdrEnabled))
                                app.Notify("HDR", "Impossible de changer le HDR sur " + target.Name + ".");
                            RefreshSoon(900);
                        }, true);
                        if (hh == hover) FillRound(g, hz, 6 * s, p.CardHover);
                        Text2(g, "HDR", 12, FontStyle.Regular, p.Sub, hz.X + 4 * s, hz.Y, 40 * s, hz.Height, false);
                        DrawSwitch(g, hz.Right - 6 * s - 40 * s, hz.Y + (hz.Height - 20 * s) / 2, t.HdrEnabled);
                    }

                    // luminosité
                    float ry = card.Y + 58 * s, rh = 36 * s;
                    Glyph(g, GSun, 16, p.Sub, new RectangleF(card.X + 14 * s, ry, 28 * s, rh));
                    bool avail, known;
                    int val = Brightness.Get(t.Gdi, out avail, out known);
                    if (dragging != null && (dragging.Gdi == t.Gdi || (app.Settings.LinkBrightness && avail))) val = dragging.Value;
                    RectangleF track = new RectangleF(card.X + 54 * s, ry, inner - 54 * s - 56 * s, rh);
                    if (avail && val >= 0)
                    {
                        DrawSlider(g, track, val);
                        Slider sl = new Slider(); sl.Track = track; sl.Gdi = t.Gdi; sl.Value = val;
                        sliders.Add(sl);
                        Text2(g, val.ToString(), 14, FontStyle.Bold, p.Text, track.Right, ry, card.Right - 14 * s - track.Right, rh, true);
                    }
                    else
                    {
                        Text2(g, known ? "Luminosité indisponible (DDC/CI désactivé ?)" : "Lecture de la luminosité...",
                            12, FontStyle.Regular, p.Sub, track.X, ry, card.Right - 14 * s - track.X, rh, false);
                    }

                }
                y += ch + 8 * s;
            }
            y += 6 * s;

            // Grandes actions
            float bw = (inner - 8 * s) / 2, bh = 84 * s;
            if (g != null)
            {
                BigButton(g, new RectangleF(pad, y, bw, bh), GSun, "Réveiller", "rallume et rescanne", delegate
                {
                    HideFlyout();
                    app.WakeScreens(true);
                });
                BigButton(g, new RectangleF(pad + bw + 8 * s, y, bw, bh), GMoon, "Veille sécurisée",
                    App.UnlockHint(app.Settings), delegate
                {
                    HideFlyout();
                    app.StartSecureSleep();
                });
            }
            y += bh + 14 * s;

            // Pied : petites actions
            if (g != null) Line(g, pad, y, inner);
            y += 6 * s;
            float fh = 36 * s;
            if (g != null)
            {
                // Pilote GPU à gauche, Affichage Windows au milieu, Paramètres à droite
                FooterButton(g, pad, y, fh, GRefresh, "Pilote GPU", delegate { HideFlyout(); InputSim.RestartGraphicsDriver(); });
                float mw = FooterWidth("Affichage");
                FooterButton(g, pad + (inner - mw) / 2, y, fh, GDisplay, "Affichage", delegate
                {
                    HideFlyout();
                    try { Process.Start("ms-settings:display"); } catch { }
                });
                FooterButton(g, pad + inner - FooterWidth("Paramètres"), y, fh, GSettings, "Paramètres", delegate { HideFlyout(); app.OpenSettings(); });
            }
            y += fh + 10 * s;
            if (g != null && hzOpenGdi != null) DrawHzDropdown(g, y);
            return y;
        }

        float OptionRow(Graphics g, float y, float x, float w, string label, string sub, bool on, Action click)
        {
            float h = (sub == null ? 38 : 50) * s;
            RectangleF r = new RectangleF(x, y, w, h);
            if (g != null)
            {
                Hit hit = AddHit(r, click, true);
                if (hit == hover) FillRound(g, r, 6 * s, p.CardHover);
                if (sub == null)
                    Text2(g, label, 13, FontStyle.Regular, p.Text, x + 8 * s, y, w - 70 * s, h, false);
                else
                {
                    Text2(g, label, 13, FontStyle.Regular, p.Text, x + 8 * s, y + 6 * s, w - 70 * s, 20 * s, false);
                    Text2(g, sub, 11, FontStyle.Regular, p.Sub, x + 8 * s, y + 26 * s, w - 70 * s, 18 * s, false);
                }
                DrawSwitch(g, r.Right - 8 * s - 40 * s, y + (h - 20 * s) / 2, on);
            }
            return y + h;
        }

        void BigButton(Graphics g, RectangleF r, string glyph, string label, string sub, Action click)
        {
            Hit hit = AddHit(r, click, true);
            FillRound(g, r, 8 * s, hit == hover ? p.CardHover : p.Card);
            Glyph(g, glyph, 22, p.Accent, new RectangleF(r.X, r.Y + 12 * s, r.Width, 28 * s));
            Text2(g, label, 13, FontStyle.Bold, p.Text, r.X, r.Y + 44 * s, r.Width, 18 * s, false, true);
            Text2(g, sub, 11, FontStyle.Regular, p.Sub, r.X, r.Y + 62 * s, r.Width, 16 * s, false, true);
        }

        void DrawHzDropdown(Graphics g, float panelH)
        {
            DisplayTarget t = null;
            foreach (DisplayTarget dt in targets) if (dt.Gdi == hzOpenGdi) t = dt;
            if (t == null || t.Rates.Count < 2) { hzOpenGdi = null; return; }

            // clic n'importe où ailleurs : ferme la liste
            AddHit(new RectangleF(0, 0, Width, panelH), delegate { hzOpenGdi = null; Invalidate(); }, false);

            List<int> rates = new List<int>(t.Rates);
            rates.Reverse();
            float ih = 34 * s, head = 30 * s, padY = 6 * s;
            float w = Math.Max(hzOpenAnchor.Width, 168 * s);
            float h = head + rates.Count * ih + padY;
            float x = hzOpenAnchor.Right - w;
            float top = hzOpenAnchor.Bottom + 6 * s;
            if (top + h > panelH - 8 * s) top = Math.Max(8 * s, hzOpenAnchor.Y - 6 * s - h);
            RectangleF box = new RectangleF(x, top, w, h);

            // ombre douce
            for (int i = 4; i >= 1; i--)
                FillRound(g, new RectangleF(box.X - i * s, box.Y - i * s + 2 * s, box.Width + 2 * i * s, box.Height + 2 * i * s), (8 + i) * s,
                    Color.FromArgb(14, 0, 0, 0));
            FillRound(g, box, 8 * s, p.Popup);
            using (GraphicsPath bp = Round(box, 8 * s))
            using (Pen pen = new Pen(p.Border, 1)) g.DrawPath(pen, bp);

            Text2(g, "Fréquence (Hz)", 11, FontStyle.Regular, p.Sub, box.X + 12 * s, box.Y + 4 * s, box.Width - 24 * s, head - 4 * s, false);

            float iy = box.Y + head;
            foreach (int hz in rates)
            {
                int v = hz;
                RectangleF ir = new RectangleF(box.X + 4 * s, iy, box.Width - 8 * s, ih - 2 * s);
                bool sel = hz == t.CurrentHz;
                string gdi = t.Gdi;
                Hit hit = AddHit(ir, delegate
                {
                    hzOpenGdi = null;
                    if (sel || gdi == null) { Invalidate(); return; }
                    pendingHz[gdi] = v;
                    Invalidate();
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        int code = Displays.SetRefresh(gdi, v);
                        BeginInvoke((Action)delegate
                        {
                            pendingHz.Remove(gdi);
                            if (code != 0) app.Notify("Fréquence", "Impossible de passer à " + v + " Hz (code " + code + ").");
                            RefreshState();
                        });
                    });
                }, true);
                if (sel) FillRound(g, ir, 6 * s, p.CardHover);
                else if (hit == hover) FillRound(g, ir, 6 * s, Color.FromArgb(28, p.Text));
                if (sel) FillRound(g, new RectangleF(ir.X, ir.Y + ir.Height / 2 - 8 * s, 3 * s, 16 * s), 1.5f * s, p.Accent);
                Text2(g, hz + " Hz", 13, sel ? FontStyle.Bold : FontStyle.Regular, p.Text, ir.X + 14 * s, ir.Y, ir.Width - 50 * s, ir.Height, false);
                if (hz == t.MaxHz && !sel)
                    Text2(g, "max", 11, FontStyle.Regular, p.Sub, ir.X, ir.Y, ir.Width - 14 * s, ir.Height, true);
                if (sel) Glyph(g, GCheck, 12, p.Accent, new RectangleF(ir.Right - 32 * s, ir.Y, 24 * s, ir.Height));
                iy += ih;
            }
        }

        float FooterWidth(string label)
        {
            Size ts;
            using (Font f = UiFont(12, FontStyle.Regular)) ts = TextRenderer.MeasureText(label, f);
            return 30 * s + ts.Width + 8 * s;
        }

        float FooterButton(Graphics g, float x, float y, float h, string glyph, string label, Action click)
        {
            Size ts;
            using (Font f = UiFont(12, FontStyle.Regular)) ts = TextRenderer.MeasureText(label, f);
            float w = 30 * s + ts.Width + 8 * s;
            RectangleF r = new RectangleF(x, y, w, h);
            Hit hit = AddHit(r, click, true);
            if (hit == hover) FillRound(g, r, 6 * s, p.CardHover);
            Glyph(g, glyph, 12, p.Sub, new RectangleF(x + 8 * s, y, 20 * s, h));
            Text2(g, label, 12, FontStyle.Regular, p.Sub, x + 30 * s, y, ts.Width + 4 * s, h, false);
            return x + w + 2 * s;
        }

        void DrawSlider(Graphics g, RectangleF track, int val)
        {
            float th = 4 * s, cy = track.Y + track.Height / 2;
            float x0 = track.X + 10 * s, x1 = track.Right - 10 * s;
            float kx = x0 + (x1 - x0) * val / 100f;
            FillRound(g, new RectangleF(x0, cy - th / 2, x1 - x0, th), th / 2, p.Border);
            if (kx - x0 > th) FillRound(g, new RectangleF(x0, cy - th / 2, kx - x0, th), th / 2, p.Accent);
            float r = 10 * s;
            using (SolidBrush b = new SolidBrush(p.Knob)) g.FillEllipse(b, kx - r, cy - r, 2 * r, 2 * r);
            using (Pen pen = new Pen(p.Border, 1)) g.DrawEllipse(pen, kx - r, cy - r, 2 * r, 2 * r);
            float ir = (dragging != null ? 7 : 5) * s;
            using (SolidBrush b = new SolidBrush(p.Accent)) g.FillEllipse(b, kx - ir, cy - ir, 2 * ir, 2 * ir);
        }

        static int SliderValue(RectangleF track, float x, float s)
        {
            float x0 = track.X + 10 * s, x1 = track.Right - 10 * s;
            return (int)Math.Round(Math.Max(0, Math.Min(1, (x - x0) / (x1 - x0))) * 100);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (hzOpenGdi != null) return;   // liste des Hz ouverte : elle passe avant les curseurs en dessous
            foreach (Slider sl in sliders)
            {
                RectangleF grab = RectangleF.Inflate(sl.Track, 0, 4 * s);
                if (grab.Contains(e.Location))
                {
                    dragging = sl;
                    Capture = true;
                    DragTo(e.X);
                    return;
                }
            }
        }

        void DragTo(float x)
        {
            int v = SliderValue(dragging.Track, x, s);
            if (v == dragging.Value) { Invalidate(); return; }
            dragging.Value = v;
            if (app.Settings.LinkBrightness) foreach (Slider o in sliders) Brightness.Set(o.Gdi, v);
            else Brightness.Set(dragging.Gdi, v);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (hzOpenGdi != null) return;
            foreach (Slider sl in sliders)
            {
                RectangleF zone = new RectangleF(sl.Track.X - 50 * s, sl.Track.Y - 60 * s, sl.Track.Width + 110 * s, sl.Track.Height + 64 * s);
                if (zone.Contains(e.Location))
                {
                    int v = Math.Max(0, Math.Min(100, sl.Value + (e.Delta > 0 ? 5 : -5)));
                    if (app.Settings.LinkBrightness) foreach (Slider o in sliders) Brightness.Set(o.Gdi, v);
                    else Brightness.Set(sl.Gdi, v);
                    Invalidate();
                    return;
                }
            }
        }

        void DrawSwitch(Graphics g, float x, float y, bool on)
        {
            RectangleF r = new RectangleF(x, y, 40 * s, 20 * s);
            using (GraphicsPath path = Round(r, 10 * s))
            {
                if (on)
                {
                    using (SolidBrush b = new SolidBrush(p.Accent)) g.FillPath(b, path);
                    using (SolidBrush b = new SolidBrush(p.OnAccent))
                        g.FillEllipse(b, r.Right - 5 * s - 12 * s, r.Y + 4 * s, 12 * s, 12 * s);
                }
                else
                {
                    using (Pen pen = new Pen(p.Sub, 1.2f * s)) g.DrawPath(pen, path);
                    using (SolidBrush b = new SolidBrush(p.Sub))
                        g.FillEllipse(b, r.X + 5 * s, r.Y + 5 * s, 10 * s, 10 * s);
                }
            }
        }

        // ---------- utilitaires de dessin ----------

        Hit AddHit(RectangleF r, Action click, bool card)
        {
            Hit h = new Hit(); h.R = r; h.Click = click; h.Card = card;
            if (hover != null && hover.R == r) hover = h;
            hits.Add(h);
            return h;
        }

        Font UiFont(float px, FontStyle style)
        {
            string fam = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
            if (style == FontStyle.Bold && FontExists("Segoe UI Semibold")) { fam = "Segoe UI Semibold"; style = FontStyle.Regular; }
            return new Font(fam, px * s, style, GraphicsUnit.Pixel);
        }

        void Text2(Graphics g, string text, float px, FontStyle style, Color c, float x, float y, float w, float h, bool right, bool center = false)
        {
            TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            if (right) f |= TextFormatFlags.Right;
            if (center) f |= TextFormatFlags.HorizontalCenter;
            using (Font font = UiFont(px, style))
                TextRenderer.DrawText(g, text, font, Rectangle.Round(new RectangleF(x, y, w, h)), c, f);
        }

        void Glyph(Graphics g, string glyph, float px, Color c, RectangleF r)
        {
            using (Font font = new Font(iconFont, px * s, FontStyle.Regular, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, glyph, font, Rectangle.Round(r), c,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        void Line(Graphics g, float x, float y, float w)
        {
            using (Pen pen = new Pen(p.Border, 1)) g.DrawLine(pen, x, y, x + w, y);
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath path = new GraphicsPath();
            float d = rad * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
        {
            using (GraphicsPath path = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, path);
        }

        // ---------- souris ----------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging != null) { DragTo(e.X); return; }
            Hit h = null;
            foreach (Hit x in hits) if (x.R.Contains(e.Location)) h = x;
            if (h != hover)
            {
                hover = h;
                Cursor = h != null ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hover != null) { hover = null; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (dragging != null) { dragging = null; Capture = false; Invalidate(); return; }
            Hit[] arr = hits.ToArray();
            for (int i = arr.Length - 1; i >= 0; i--)
                if (arr[i].R.Contains(e.Location)) { arr[i].Click(); Invalidate(); return; }
        }

        // ---------- thème ----------

        public static bool IsLightTheme()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        public static bool IsTaskbarLight()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        static Color AccentColor()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    object v = k == null ? null : k.GetValue("AccentColor");
                    if (v is int)
                    {
                        int abgr = (int)v;
                        return Color.FromArgb(abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
                    }
                }
            }
            catch { }
            return Color.FromArgb(0, 120, 212);
        }

        public static Palette LoadPalette()
        {
            Palette p = new Palette();
            Color acc = AccentColor();
            if (IsLightTheme())
            {
                p.Bg = Color.FromArgb(243, 243, 243); p.Card = Color.White; p.CardHover = Color.FromArgb(234, 234, 234);
                p.Text = Color.FromArgb(26, 26, 26); p.Sub = Color.FromArgb(96, 96, 96); p.Border = Color.FromArgb(224, 224, 224);
                p.Knob = Color.White;
                p.Popup = Color.FromArgb(249, 249, 249);
                p.Accent = acc; p.Warn = Color.FromArgb(196, 43, 28);
            }
            else
            {
                p.Bg = Color.FromArgb(32, 32, 32); p.Card = Color.FromArgb(43, 43, 43); p.CardHover = Color.FromArgb(55, 55, 55);
                p.Text = Color.White; p.Sub = Color.FromArgb(170, 170, 170); p.Border = Color.FromArgb(58, 58, 58);
                // éclaircit l'accent en mode sombre, comme Windows
                p.Accent = Color.FromArgb(acc.R + (255 - acc.R) / 2, acc.G + (255 - acc.G) / 2, acc.B + (255 - acc.B) / 2);
                p.Warn = Color.FromArgb(255, 153, 164);
                p.Knob = Color.FromArgb(69, 69, 69);
                p.Popup = Color.FromArgb(44, 44, 44);
            }
            double lum = 0.299 * p.Accent.R + 0.587 * p.Accent.G + 0.114 * p.Accent.B;
            p.OnAccent = lum > 150 ? Color.Black : Color.White;
            return p;
        }

        public static bool FontExists(string name)
        {
            using (Font f = new Font(name, 10)) return f.Name == name;
        }

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    }
}
