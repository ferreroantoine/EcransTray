using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace EcransTray
{
    // Fenêtre de paramètres façon Twinkle Tray / Windows 11 : navigation à gauche, cartes à droite.
    class SettingsForm : Form
    {
        readonly App app;
        readonly float s;
        Flyout.Palette p;
        readonly NavPanel nav;
        readonly Panel page;
        int current;

        static readonly string[] Pages = { "Général", "Luminosité", "HDR et jeux", "Veille sécurisée", "Raccourcis", "Avancé" };
        static readonly string[] PageGlyphs = { "", "", "", "", "", "" };

        public SettingsForm(App app)
        {
            this.app = app;
            using (Graphics g = CreateGraphics()) s = g.DpiX / 96f;
            p = Flyout.LoadPalette();

            Text = "Paramètres — Écrans";
            Icon = App.TrayIcon;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(900), S(640));
            MinimumSize = new Size(S(720), S(480));
            BackColor = p.Bg;
            ForeColor = p.Text;
            Font = UiFont(13);

            nav = new NavPanel(this);
            nav.Dock = DockStyle.Left;
            nav.Width = S(230);

            page = new Panel();
            page.Dock = DockStyle.Fill;
            page.AutoScroll = true;
            page.BackColor = p.Bg;
            page.Padding = new Padding(S(8), S(8), S(24), S(24));

            Controls.Add(page);
            Controls.Add(nav);
            page.Resize += delegate { LayoutPage(); };
            ShowPage(0);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = Flyout.IsLightTheme() ? 0 : 1;
            Flyout.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        }

        int S(float v) { return (int)Math.Round(v * s); }

        Font UiFont(float px, bool bold = false)
        {
            string fam = Flyout.FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
            if (bold && Flyout.FontExists("Segoe UI Semibold")) return new Font("Segoe UI Semibold", px * s, FontStyle.Regular, GraphicsUnit.Pixel);
            return new Font(fam, px * s, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        // ================= pages =================

        readonly List<Control> rows = new List<Control>();

        void ShowPage(int i)
        {
            current = i;
            nav.Invalidate();
            page.SuspendLayout();
            foreach (Control c in page.Controls) c.Dispose();
            page.Controls.Clear();
            rows.Clear();
            page.AutoScrollPosition = Point.Empty;

            Heading(Pages[i]);
            switch (i)
            {
                case 0: BuildGeneral(); break;
                case 1: BuildBrightness(); break;
                case 2: BuildHdr(); break;
                case 3: BuildSecure(); break;
                case 4: BuildHotkeys(); break;
                case 5: BuildAdvanced(); break;
            }
            LayoutPage();
            page.ResumeLayout();
        }

        void LayoutPage()
        {
            int y = S(24);
            int w = page.ClientSize.Width - S(32) - S(24);
            foreach (Control c in rows)
            {
                c.Location = new Point(S(32) + page.AutoScrollPosition.X, y + page.AutoScrollPosition.Y);
                c.Width = Math.Max(S(300), w);
                if (c is Card) ((Card)c).DoLayout();
                y += c.Height + (c is Label ? S(6) : S(4));
            }
            // marge du bas
            Control spacer = page.Controls["spacer"];
            if (spacer == null) { spacer = new Panel(); spacer.Name = "spacer"; spacer.Size = new Size(1, 1); page.Controls.Add(spacer); }
            spacer.Location = new Point(0, y + S(24) + page.AutoScrollPosition.Y);
        }

        void Heading(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = UiFont(28, true);
            l.ForeColor = p.Text;
            l.AutoSize = false;
            l.Height = S(48);
            Add(l);
        }

        void Section(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = UiFont(14, true);
            l.ForeColor = p.Text;
            l.Height = S(40);
            l.TextAlign = ContentAlignment.BottomLeft;
            l.Padding = new Padding(0, 0, 0, S(4));
            Add(l);
        }

        void Add(Control c) { page.Controls.Add(c); rows.Add(c); }

        Card AddCard(string glyph, string title, string desc, params Control[] right)
        {
            Card c = new Card(this, glyph, title, desc, right);
            Add(c);
            return c;
        }

        ToggleSwitch Toggle(bool on, Action<bool> changed)
        {
            ToggleSwitch t = new ToggleSwitch(this);
            t.Checked = on;
            t.CheckedChanged += delegate { changed(t.Checked); };
            return t;
        }

        TextBox NumBox(string text, int width, Action<string> changed)
        {
            TextBox tb = new TextBox();
            tb.Text = text;
            tb.Width = S(width);
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.BackColor = p.CardHover;
            tb.ForeColor = p.Text;
            tb.Font = UiFont(13);
            tb.TextAlign = HorizontalAlignment.Center;
            tb.TextChanged += delegate { changed(tb.Text.Trim()); };
            return tb;
        }

        FlatButton Button(string text, Action click, bool accent = false)
        {
            FlatButton b = new FlatButton(this, text, accent);
            b.Click += delegate { click(); };
            return b;
        }

        Label Caption(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = p.Sub;
            l.Font = UiFont(12);
            l.BackColor = p.Card;
            return l;
        }

        void Save() { app.SaveSettings(); }

        // ---------- Général ----------

        void BuildGeneral()
        {
            AddCard("", "Lancer au démarrage de Windows", "L'icône apparaît dans la barre des tâches dès l'ouverture de session.",
                Toggle(App.IsStartupEnabled(), delegate(bool v) { App.SetStartup(v); }));

            Section("Réveil des écrans");
            AddCard("", "Réveil automatique si un écran manque",
                "Après une veille ou un déverrouillage, si un écran n'est plus détecté, il est réveillé (mode Étendre, puis redémarrage du pilote si besoin).",
                Toggle(app.Settings.AutoWake, delegate(bool v) { app.Settings.AutoWake = v; Save(); }));
            AddCard("", "Prévenir si un écran perd ses hautes fréquences",
                "Retient la fréquence max de chaque écran et t'avertit s'il revient limité (connexion HDMI/DisplayPort mal négociée).",
                Toggle(app.Settings.WarnRefresh, delegate(bool v) { app.Settings.WarnRefresh = v; Save(); }));
            AddCard("", "Nombre d'écrans attendus",
                "0 = détecté automatiquement (" + app.Expected + " actuellement).",
                NumBox(app.Settings.ExpectedScreens.ToString(), 60, delegate(string v)
                {
                    int n; if (int.TryParse(v, out n) && n >= 0) { app.Settings.ExpectedScreens = n; Save(); }
                }));
        }

        // ---------- Luminosité ----------

        void BuildBrightness()
        {
            AddCard("", "Lier la luminosité des écrans", "Bouger un curseur règle tous les écrans à la même valeur.",
                Toggle(app.Settings.LinkBrightness, delegate(bool v) { app.Settings.LinkBrightness = v; Save(); }));

            Section("Luminosité selon l'heure");
            AddCard("", "Activer la programmation",
                "À chaque horaire, tous les écrans passent à la luminosité indiquée. Elle est aussi réappliquée en sortie de veille.",
                Toggle(app.Settings.ScheduleEnabled, delegate(bool v) { app.SetScheduleEnabled(v); }));

            for (int i = 0; i < app.Settings.Schedule.Count; i++)
            {
                ScheduleEntry e = app.Settings.Schedule[i];
                TextBox time = NumBox(e.At.ToString(@"hh\:mm"), 70, delegate(string v)
                {
                    TimeSpan ts;
                    if (TimeSpan.TryParseExact(v, @"h\:mm", CultureInfo.InvariantCulture, out ts) && ts.TotalHours < 24)
                    { e.At = ts; CommitSchedule(); }
                });
                TextBox pct = NumBox(e.Percent.ToString(), 54, delegate(string v)
                {
                    int n; if (int.TryParse(v.TrimEnd('%'), out n) && n >= 0 && n <= 100) { e.Percent = n; CommitSchedule(); }
                });
                ScheduleEntry captured = e;
                AddCard("", "Horaire " + (i + 1), null,
                    Caption("à"), time, Caption("luminosité"), pct, Caption("%"),
                    Button("Supprimer", delegate { app.Settings.Schedule.Remove(captured); CommitSchedule(); ShowPage(current); }));
            }
            AddCard(null, null, null, Button("+  Ajouter un horaire", delegate
            {
                ScheduleEntry ne = new ScheduleEntry(); ne.At = new TimeSpan(12, 0, 0); ne.Percent = 70;
                app.Settings.Schedule.Add(ne);
                CommitSchedule();
                ShowPage(current);
            }, true));
        }

        void CommitSchedule()
        {
            app.Settings.Schedule.Sort(delegate(ScheduleEntry a, ScheduleEntry b) { return a.At.CompareTo(b.At); });
            Save();
            app.SetScheduleEnabled(app.Settings.ScheduleEnabled);
        }

        // ---------- HDR et jeux ----------

        void BuildHdr()
        {
            AddCard("", "HDR automatique pour les jeux",
                "Quand un jeu de la liste est lancé, le HDR s'active sur les écrans compatibles, puis revient comme avant à sa fermeture.",
                Toggle(app.Settings.AutoHdrGames, delegate(bool v) { app.SetAutoHdr(v); }));

            Section("Jeux");
            if (app.Settings.HdrGames.Count == 0)
            {
                Label l = Caption("Aucun jeu pour l'instant.");
                l.AutoSize = false; l.Height = S(28);
                Add(l);
            }
            foreach (string g in app.Settings.HdrGames)
            {
                string game = g;
                AddCard("", game, null, Button("Retirer", delegate
                {
                    app.Settings.HdrGames.Remove(game); Save(); ShowPage(current);
                }));
            }
            FlatButton running = null;
            running = Button("Choisir un programme ouvert…", delegate { ShowRunningMenu(running); });
            AddCard(null, null, null,
                Button("+  Ajouter un .exe…", delegate { BrowseGame(); }, true), running);
        }

        void AddGame(string exe)
        {
            exe = exe.Trim().ToLowerInvariant();
            if (exe.Length == 0) return;
            if (!exe.EndsWith(".exe")) exe += ".exe";
            if (!app.Settings.HdrGames.Contains(exe)) app.Settings.HdrGames.Add(exe);
            Save();
            ShowPage(current);
        }

        void BrowseGame()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Programmes (*.exe)|*.exe";
                d.Title = "Choisir le .exe du jeu";
                if (d.ShowDialog(this) == DialogResult.OK) AddGame(System.IO.Path.GetFileName(d.FileName));
            }
        }

        void ShowRunningMenu(Control anchor)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.ShowImageMargin = false;
            SortedDictionary<string, string> found = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process pr in Process.GetProcesses())
            {
                try
                {
                    if (pr.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(pr.MainWindowTitle) && pr.ProcessName != "EcransTray")
                        found[pr.ProcessName + ".exe"] = pr.MainWindowTitle;
                }
                catch { }
                finally { pr.Dispose(); }
            }
            foreach (KeyValuePair<string, string> kv in found)
            {
                string exe = kv.Key;
                string title = kv.Value.Length > 40 ? kv.Value.Substring(0, 40) + "…" : kv.Value;
                m.Items.Add(exe + "   —   " + title, null, delegate { AddGame(exe); });
            }
            if (found.Count == 0) m.Items.Add("(aucune fenêtre ouverte)").Enabled = false;
            m.Show(anchor, new Point(0, anchor.Height));
        }

        // ---------- Veille sécurisée ----------

        void BuildSecure()
        {
            ComboBox key = new ComboBox();
            key.DropDownStyle = ComboBoxStyle.DropDownList;
            key.FlatStyle = FlatStyle.Flat;
            key.BackColor = p.CardHover;
            key.ForeColor = p.Text;
            key.Font = UiFont(13);
            key.Width = S(220);
            Keys[] keys = { Keys.None, Keys.Space, Keys.Enter, Keys.Escape, Keys.F12 };
            string[] names = { "N'importe quelle touche", "Espace", "Entrée", "Échap", "F12" };
            key.Items.AddRange(names);
            int idx = Array.IndexOf(keys, app.Settings.UnlockKey);
            if (idx < 0) { key.Items.Add(app.Settings.UnlockKey.ToString()); idx = key.Items.Count - 1; }
            key.SelectedIndex = idx;
            key.SelectedIndexChanged += delegate
            {
                if (key.SelectedIndex < keys.Length) { app.Settings.UnlockKey = keys[key.SelectedIndex]; Save(); }
            };

            AddCard("", "Comment fonctionne la veille sécurisée",
                "Les écrans s'éteignent et la souris et le clavier sont bloqués : un mouvement involontaire ne les rallume pas. " +
                "Ctrl+Alt+Suppr reste toujours disponible en secours.");
            Section("Pour réveiller");
            AddCard("", "Touche à utiliser", null, key);
            AddCard("", "Nombre d'appuis", "Une touche maintenue enfoncée ne compte qu'une fois.",
                NumBox(app.Settings.UnlockCount.ToString(), 60, delegate(string v)
                {
                    int n; if (int.TryParse(v, out n) && n >= 1 && n <= 50) { app.Settings.UnlockCount = n; Save(); }
                }));
            AddCard("", "Délai pour faire tous les appuis", "En secondes.",
                NumBox(app.Settings.UnlockWindowSeconds.ToString(CultureInfo.InvariantCulture), 60, delegate(string v)
                {
                    double d; if (double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0.5)
                    { app.Settings.UnlockWindowSeconds = d; Save(); }
                }));
        }

        // ---------- Raccourcis ----------

        void BuildHotkeys()
        {
            AddCard("", "Raccourcis clavier globaux",
                "Clique dans une case puis appuie sur la combinaison voulue (avec Ctrl, Alt, Maj ou Win). Retour arrière pour effacer.");
            Section("Actions");
            HotkeyRow("Veille sécurisée", app.Settings.HotkeySecureSleep, delegate(string v) { app.Settings.HotkeySecureSleep = v; });
            HotkeyRow("Réveiller les écrans", app.Settings.HotkeyWake, delegate(string v) { app.Settings.HotkeyWake = v; });
            HotkeyRow("Luminosité +10 %", app.Settings.HotkeyBrightnessUp, delegate(string v) { app.Settings.HotkeyBrightnessUp = v; });
            HotkeyRow("Luminosité −10 %", app.Settings.HotkeyBrightnessDown, delegate(string v) { app.Settings.HotkeyBrightnessDown = v; });
            HotkeyRow("Activer / couper le HDR", app.Settings.HotkeyHdr, delegate(string v) { app.Settings.HotkeyHdr = v; });
        }

        void HotkeyRow(string title, string value, Action<string> set)
        {
            HotkeyBox hb = new HotkeyBox(this, value);
            hb.Enter += delegate { app.SuspendHotkeys(); };
            hb.Leave += delegate { app.RegisterHotkeys(); };
            hb.Changed += delegate(string v) { set(v); app.SaveSettings(); };
            AddCard("", title, null, hb);
        }

        // ---------- Avancé ----------

        void BuildAdvanced()
        {
            AddCard("", "Redémarrer le pilote graphique", "Équivaut à Win+Ctrl+Maj+B. L'image clignote une seconde.",
                Button("Redémarrer", delegate { InputSim.RestartGraphicsDriver(); }));
            AddCard("", "Journal", "Historique de ce que l'application a fait (réveils, HDR, DDC…).",
                Button("Ouvrir", delegate { app.OpenLog(); }));
            AddCard("", "Fichier de réglages", "Tous les réglages sont aussi dans un fichier texte modifiable.",
                Button("Ouvrir", delegate { Settings.OpenInEditor(); }));
            AddCard("", "À propos", "EcransTray — gestion des écrans : luminosité, HDR, réveil et veille sécurisée.");
        }

        // ================= contrôles =================

        class NavPanel : Control
        {
            readonly SettingsForm f;
            int hover = -1;
            public NavPanel(SettingsForm f)
            {
                this.f = f;
                DoubleBuffered = true;
                SetStyle(ControlStyles.ResizeRedraw, true);
            }
            RectangleF ItemRect(int i) { return new RectangleF(f.S(8), f.S(64) + i * f.S(40), Width - f.S(16), f.S(36)); }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(f.p.Bg);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Font tf = f.UiFont(14, true))
                    TextRenderer.DrawText(g, "Paramètres", tf, new Rectangle(f.S(20), f.S(18), Width, f.S(30)), f.p.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                string iconFont = Flyout.FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
                for (int i = 0; i < Pages.Length; i++)
                {
                    RectangleF r = ItemRect(i);
                    if (i == f.current) Flyout.FillRound(g, r, f.S(6), f.p.Card);
                    else if (i == hover) Flyout.FillRound(g, r, f.S(6), Color.FromArgb(60, f.p.CardHover));
                    if (i == f.current)
                        Flyout.FillRound(g, new RectangleF(r.X, r.Y + r.Height / 2 - f.S(8), f.S(3), f.S(16)), f.S(1.5f), f.p.Accent);
                    using (Font gf = new Font(iconFont, 15 * f.s, GraphicsUnit.Pixel))
                        TextRenderer.DrawText(g, PageGlyphs[i], gf, Rectangle.Round(new RectangleF(r.X + f.S(12), r.Y, f.S(24), r.Height)), f.p.Text,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    using (Font nf = f.UiFont(13))
                        TextRenderer.DrawText(g, Pages[i], nf, Rectangle.Round(new RectangleF(r.X + f.S(46), r.Y, r.Width - f.S(46), r.Height)), f.p.Text,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                }
            }
            int HitIndex(Point pt) { for (int i = 0; i < Pages.Length; i++) if (ItemRect(i).Contains(pt)) return i; return -1; }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                int h = HitIndex(e.Location);
                if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            }
            protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
            protected override void OnMouseClick(MouseEventArgs e)
            {
                int h = HitIndex(e.Location);
                if (h >= 0 && h != f.current) f.ShowPage(h);
            }
        }

        // Carte : icône, titre, description à gauche ; contrôles alignés à droite.
        class Card : Panel
        {
            readonly SettingsForm f;
            readonly string glyph, title, desc;
            readonly Control[] right;
            Rectangle textRect;

            public Card(SettingsForm f, string glyph, string title, string desc, Control[] right)
            {
                this.f = f; this.glyph = glyph; this.title = title; this.desc = desc; this.right = right ?? new Control[0];
                DoubleBuffered = true;
                BackColor = f.p.Bg;
                foreach (Control c in this.right) Controls.Add(c);
            }

            public void DoLayout()
            {
                int pad = f.S(16);
                // contrôles de droite, de droite à gauche
                int x = Width - pad;
                int maxH = 0;
                for (int i = right.Length - 1; i >= 0; i--)
                {
                    Control c = right[i];
                    x -= c.Width;
                    c.Left = x;
                    x -= f.S(8);
                    maxH = Math.Max(maxH, c.Height);
                }
                int textLeft = glyph != null ? f.S(56) : pad;
                if (title == null && desc == null) x = Width - pad;   // pas de texte : boutons alignés à gauche
                int textW = Math.Max(f.S(120), x - textLeft - f.S(8));

                int h = f.S(20);
                if (title != null) h += f.S(20);
                if (desc != null)
                {
                    using (Font df = f.UiFont(12))
                        h += TextRenderer.MeasureText(desc, df, new Size(textW, 1000), TextFormatFlags.WordBreak).Height + f.S(2);
                }
                h = Math.Max(h, Math.Max(f.S(64), maxH + f.S(28)));
                if (title == null && desc == null) h = maxH + f.S(24);
                Height = h;
                textRect = new Rectangle(textLeft, 0, textW, h);

                if (title == null && desc == null)
                {
                    int lx = pad;
                    foreach (Control c in right) { c.Left = lx; lx += c.Width + f.S(8); }
                }
                foreach (Control c in right) c.Top = (Height - c.Height) / 2;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(f.p.Bg);
                Flyout.FillRound(g, new RectangleF(0, 0, Width - 1, Height - 1), f.S(6), f.p.Card);
                if (glyph != null)
                {
                    string iconFont = Flyout.FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
                    using (Font gf = new Font(iconFont, 18 * f.s, GraphicsUnit.Pixel))
                        TextRenderer.DrawText(g, glyph, gf, new Rectangle(f.S(16), 0, f.S(24), Height), f.p.Text,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                int ty;
                int descH = 0;
                if (desc != null)
                    using (Font df = f.UiFont(12))
                        descH = TextRenderer.MeasureText(desc, df, new Size(textRect.Width, 1000), TextFormatFlags.WordBreak).Height;
                int total = (title != null ? f.S(20) : 0) + (desc != null ? descH + f.S(2) : 0);
                ty = (Height - total) / 2;
                if (title != null)
                {
                    using (Font tf = f.UiFont(13))
                        TextRenderer.DrawText(g, title, tf, new Rectangle(textRect.X, ty, textRect.Width, f.S(20)), f.p.Text,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    ty += f.S(22);
                }
                if (desc != null)
                    using (Font df = f.UiFont(12))
                        TextRenderer.DrawText(g, desc, df, new Rectangle(textRect.X, ty, textRect.Width, descH), f.p.Sub, TextFormatFlags.WordBreak);
            }
        }

        public class ToggleSwitch : Control
        {
            readonly SettingsForm f;
            bool on, hov;
            public event EventHandler CheckedChanged;
            public ToggleSwitch(SettingsForm f)
            {
                this.f = f;
                DoubleBuffered = true;
                Size = new Size(f.S(44), f.S(22));
                Cursor = Cursors.Hand;
                BackColor = f.p.Card;
            }
            public bool Checked
            {
                get { return on; }
                set { if (on != value) { on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); } }
            }
            protected override void OnMouseEnter(EventArgs e) { hov = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hov = false; Invalidate(); }
            protected override void OnClick(EventArgs e) { Checked = !Checked; }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(f.p.Card);
                RectangleF r = new RectangleF(1, 1, Width - 3, Height - 3);
                float rad = r.Height / 2;
                using (GraphicsPath path = Flyout.Round(r, rad))
                {
                    if (on)
                    {
                        using (SolidBrush b = new SolidBrush(f.p.Accent)) g.FillPath(b, path);
                        float k = r.Height - 8 * f.s * (hov ? 0.8f : 1f);
                        using (SolidBrush b = new SolidBrush(f.p.OnAccent)) g.FillEllipse(b, r.Right - 4 * f.s - k, r.Y + (r.Height - k) / 2, k, k);
                    }
                    else
                    {
                        using (Pen pen = new Pen(f.p.Sub, 1.2f * f.s)) g.DrawPath(pen, path);
                        float k = r.Height - 10 * f.s * (hov ? 0.8f : 1f);
                        using (SolidBrush b = new SolidBrush(f.p.Sub)) g.FillEllipse(b, r.X + 5 * f.s, r.Y + (r.Height - k) / 2, k, k);
                    }
                }
            }
        }

        public class FlatButton : Control
        {
            readonly SettingsForm f;
            readonly bool accent;
            bool hov;
            public FlatButton(SettingsForm f, string text, bool accent)
            {
                this.f = f; this.accent = accent;
                Text = text;
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                Font = f.UiFont(13);
                Size sz = TextRenderer.MeasureText(text, Font);
                Size = new Size(sz.Width + f.S(28), f.S(32));
                BackColor = f.p.Card;
            }
            protected override void OnMouseEnter(EventArgs e) { hov = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hov = false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(f.p.Card);
                Color bg = accent ? f.p.Accent : f.p.CardHover;
                if (hov) bg = accent ? ControlPaint.Light(bg, 0.2f) : ControlPaint.Light(bg, 0.15f);
                Flyout.FillRound(g, new RectangleF(0, 0, Width - 1, Height - 1), f.S(4), bg);
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, accent ? f.p.OnAccent : f.p.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        // Case qui capture une combinaison de touches
        public class HotkeyBox : TextBox
        {
            public event Action<string> Changed;
            public HotkeyBox(SettingsForm f, string value)
            {
                ReadOnly = true;
                Text = string.IsNullOrEmpty(value) ? "(aucun)" : value;
                Width = f.S(220);
                BorderStyle = BorderStyle.FixedSingle;
                BackColor = f.p.CardHover;
                ForeColor = f.p.Text;
                Font = f.UiFont(13);
                TextAlign = HorizontalAlignment.Center;
                Cursor = Cursors.Hand;
                ShortcutsEnabled = false;
            }
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                Keys key = keyData & Keys.KeyCode;
                if (key == Keys.Back || key == Keys.Delete) { Set(""); return true; }
                if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin) return true;
                bool ctrl = (keyData & Keys.Control) != 0, alt = (keyData & Keys.Alt) != 0, shift = (keyData & Keys.Shift) != 0;
                bool win = (Control.ModifierKeys & Keys.LWin) != 0 || IsKeyDown(0x5B) || IsKeyDown(0x5C);
                if (!ctrl && !alt && !win && !(key >= Keys.F1 && key <= Keys.F24)) return true;   // exige un modificateur
                List<string> parts = new List<string>();
                if (ctrl) parts.Add("Ctrl");
                if (alt) parts.Add("Alt");
                if (shift) parts.Add("Shift");
                if (win) parts.Add("Win");
                parts.Add(key.ToString());
                Set(string.Join("+", parts.ToArray()));
                return true;
            }
            void Set(string v)
            {
                Text = v.Length == 0 ? "(aucun)" : v;
                if (Changed != null) Changed(v);
            }
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            static extern short GetAsyncKeyState(int vk);
            static bool IsKeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
        }
    }
}
