// Installateur d'EcransTray : un seul exe qui embarque EcransTray.exe.
// Installation par utilisateur (pas de droits admin) dans %LOCALAPPDATA%\Programs\EcransTray,
// raccourci menu Démarrer, démarrage avec Windows, entrée « Applications installées » avec désinstallation.
//   EcransTray-Setup.exe              assistant
//   EcransTray-Setup.exe /S           installation silencieuse (options par défaut)
//   uninstall.exe /uninstall [/S]     désinstallation
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EcransTraySetup
{
    static class Program
    {
        public const string AppName = "EcransTray";
        public const string ExeName = "EcransTray.exe";
        public const string UninstKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\EcransTray";
        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string Version
        {
            get
            {
                object[] a = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                return a.Length > 0 ? ((AssemblyInformationalVersionAttribute)a[0]).InformationalVersion : "?";
            }
        }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            bool silent = false, uninstall = false;
            foreach (string a in args)
            {
                string s = a.ToLowerInvariant().TrimStart('/', '-');
                if (s == "s" || s == "silent") silent = true;
                else if (s == "uninstall" || s == "u") uninstall = true;
            }
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (uninstall) return Installer.Uninstall(silent) ? 0 : 1;

            if (silent)
            {
                try { Installer.Install(Installer.DefaultDir(), true, false, true, null); return 0; }
                catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
            }
            Application.Run(new SetupForm());
            return 0;
        }
    }

    static class Installer
    {
        public static string DefaultDir()
        {
            string prev = InstalledDir();
            if (prev != null) return prev;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\EcransTray");
        }

        public static string InstalledDir()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Program.UninstKey))
            {
                string d = k == null ? null : k.GetValue("InstallLocation") as string;
                return string.IsNullOrEmpty(d) ? null : d;
            }
        }

        public static string InstalledVersion()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Program.UninstKey))
                return k == null ? null : k.GetValue("DisplayVersion") as string;
        }

        static string StartMenuLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "EcransTray.lnk"); }
        }

        static string DesktopLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "EcransTray.lnk"); }
        }

        // Ferme l'instance en cours (appli de zone de notification : pas de fenêtre principale à fermer)
        static void StopRunning()
        {
            foreach (Process p in Process.GetProcessesByName("EcransTray"))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { }
                finally { p.Dispose(); }
            }
        }

        public static void Install(string dir, bool autostart, bool desktop, bool launch, Action<int, string> progress)
        {
            Action<int, string> step = progress ?? delegate { };
            step(10, "Fermeture d'EcransTray…");
            StopRunning();

            step(30, "Copie des fichiers…");
            Directory.CreateDirectory(dir);
            string exe = Path.Combine(dir, Program.ExeName);
            using (Stream src = Assembly.GetExecutingAssembly().GetManifestResourceStream(Program.ExeName))
            {
                if (src == null) throw new Exception("EcransTray.exe n'est pas inclus dans l'installateur.");
                WriteWithRetry(exe, src);
            }
            string uninst = Path.Combine(dir, "uninstall.exe");
            string self = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(uninst), StringComparison.OrdinalIgnoreCase))
                File.Copy(self, uninst, true);

            step(55, "Création des raccourcis…");
            CreateShortcut(StartMenuLink, exe, "Gère les écrans : luminosité, HDR, fréquence, réveil");
            if (desktop) CreateShortcut(DesktopLink, exe, "EcransTray");
            else TryDelete(DesktopLink);

            step(75, "Enregistrement…");
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Program.RunKey))
            {
                if (autostart) k.SetValue(Program.AppName, "\"" + exe + "\"");
                else k.DeleteValue(Program.AppName, false);
            }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Program.UninstKey))
            {
                k.SetValue("DisplayName", "EcransTray");
                k.SetValue("DisplayVersion", Program.Version);
                k.SetValue("Publisher", "ferreroantoine");
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("InstallLocation", dir);
                k.SetValue("URLInfoAbout", "https://github.com/ferreroantoine/EcransTray");
                k.SetValue("UninstallString", "\"" + uninst + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + uninst + "\" /uninstall /S");
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)Math.Max(1, new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }

            step(95, launch ? "Lancement…" : "Finalisation…");
            if (launch) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = true });
            step(100, "Terminé");
        }

        static void WriteWithRetry(string path, Stream src)
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    using (FileStream fs = File.Create(path)) src.CopyTo(fs);
                    return;
                }
                catch (IOException)
                {
                    if (i >= 10) throw;
                    Thread.Sleep(300);
                    src.Position = 0;
                }
            }
        }

        static void CreateShortcut(string lnk, string target, string description)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            try
            {
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.FinalReleaseComObject(sc);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        static void TryDelete(string f)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }

        public static bool Uninstall(bool silent)
        {
            string dir = InstalledDir();
            if (dir == null) dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            bool removeSettings = false;
            if (!silent)
            {
                if (MessageBox.Show("Désinstaller EcransTray ?", "EcransTray", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return false;
                removeSettings = MessageBox.Show("Supprimer aussi tes réglages et le journal (%APPDATA%\\EcransTray) ?\n\nChoisis Non pour les garder en cas de réinstallation.",
                    "EcransTray", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            }

            StopRunning();
            TryDelete(StartMenuLink);
            TryDelete(DesktopLink);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Program.RunKey, true))
            {
                if (k != null)
                {
                    // ne retire la clé que si elle pointe vers cette installation
                    string v = k.GetValue(Program.AppName) as string;
                    if (v != null && v.IndexOf(dir, StringComparison.OrdinalIgnoreCase) >= 0) k.DeleteValue(Program.AppName, false);
                }
            }
            Registry.CurrentUser.DeleteSubKeyTree(Program.UninstKey, false);
            if (removeSettings)
            {
                try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EcransTray"), true); } catch { }
            }

            TryDelete(Path.Combine(dir, Program.ExeName));
            // uninstall.exe est en cours d'exécution : le dossier est supprimé juste après sa fermeture
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe",
                "/c ping -n 3 127.0.0.1 > nul & rmdir /s /q \"" + dir + "\"");
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetTempPath();
            try { Process.Start(psi); } catch { }

            if (!silent) MessageBox.Show("EcransTray a été désinstallé.", "EcransTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }
    }

    // ---------- assistant ----------

    class Theme
    {
        public bool Light;
        public Color Back, Card, Text, Sub, Accent, AccentText, Border;

        public static Theme Load()
        {
            Theme t = new Theme();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    t.Light = v is int && (int)v == 1;
                }
            }
            catch { }
            Color accent = Color.FromArgb(0, 120, 212);
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    object v = k == null ? null : k.GetValue("AccentColor");
                    if (v is int)
                    {
                        int abgr = (int)v;
                        accent = Color.FromArgb(abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
                    }
                }
            }
            catch { }
            t.Accent = accent;
            t.AccentText = (accent.R * 0.299 + accent.G * 0.587 + accent.B * 0.114) > 150 ? Color.Black : Color.White;
            if (t.Light)
            {
                t.Back = Color.FromArgb(243, 243, 243); t.Card = Color.White; t.Text = Color.FromArgb(26, 26, 26);
                t.Sub = Color.FromArgb(96, 96, 96); t.Border = Color.FromArgb(222, 222, 222);
            }
            else
            {
                t.Back = Color.FromArgb(32, 32, 32); t.Card = Color.FromArgb(43, 43, 43); t.Text = Color.White;
                t.Sub = Color.FromArgb(170, 170, 170); t.Border = Color.FromArgb(58, 58, 58);
            }
            return t;
        }
    }

    class SetupForm : Form
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        readonly Theme th = Theme.Load();
        readonly Font fTitle = new Font("Segoe UI Semibold", 16f);
        readonly Font fBody = new Font("Segoe UI", 9.75f);
        readonly Font fSmall = new Font("Segoe UI", 8.75f);
        Image logo;

        Panel options, done;
        TextBox pathBox;
        Toggle tAuto, tDesk, tLaunch;
        FlatBtn install, cancel, browse;
        ProgressBar bar;
        Label status;

        public SetupForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Installation d'EcransTray";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 400);
            BackColor = th.Back;
            ForeColor = th.Text;
            Font = fBody;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); logo = new Icon(Icon, 64, 64).ToBitmap(); } catch { }

            string prevVer = Installer.InstalledVersion();

            options = new Panel { Location = new Point(0, 96), Size = new Size(520, 244), BackColor = th.Back };
            Controls.Add(options);

            Label lp = new Label { Text = "Dossier d'installation", Location = new Point(28, 4), AutoSize = true, ForeColor = th.Sub, Font = fSmall };
            options.Controls.Add(lp);
            pathBox = new TextBox { Text = Installer.DefaultDir(), Location = new Point(28, 26), Width = 360, BorderStyle = BorderStyle.FixedSingle, BackColor = th.Card, ForeColor = th.Text };
            options.Controls.Add(pathBox);
            browse = new FlatBtn(th, false) { Text = "Parcourir…", Location = new Point(398, 24), Size = new Size(94, 28) };
            browse.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = "Dossier d'installation d'EcransTray";
                    if (d.ShowDialog(this) == DialogResult.OK)
                        pathBox.Text = d.SelectedPath.TrimEnd('\\').EndsWith("EcransTray", StringComparison.OrdinalIgnoreCase)
                            ? d.SelectedPath : Path.Combine(d.SelectedPath, "EcransTray");
                }
            };
            options.Controls.Add(browse);

            tAuto = new Toggle(th, "Lancer au démarrage de Windows", true) { Location = new Point(28, 72), Size = new Size(464, 40) };
            tDesk = new Toggle(th, "Raccourci sur le bureau", false) { Location = new Point(28, 116), Size = new Size(464, 40) };
            tLaunch = new Toggle(th, "Lancer EcransTray à la fin", true) { Location = new Point(28, 160), Size = new Size(464, 40) };
            options.Controls.Add(tAuto); options.Controls.Add(tDesk); options.Controls.Add(tLaunch);

            bar = new ProgressBar { Location = new Point(28, 216), Size = new Size(464, 6), Visible = false, Style = ProgressBarStyle.Continuous };
            options.Controls.Add(bar);

            done = new Panel { Location = new Point(0, 96), Size = new Size(520, 244), BackColor = th.Back, Visible = false };
            Controls.Add(done);
            Label dl = new Label
            {
                Text = "EcransTray est installé.\n\nSon icône est dans la zone de notification, à côté de l'horloge (au besoin dans la flèche ^). "
                     + "Clic gauche pour le panneau, clic droit pour les paramètres.\n\nPour le désinstaller : Paramètres Windows → Applications → Applications installées.",
                Location = new Point(28, 8), Size = new Size(464, 200), ForeColor = th.Text
            };
            done.Controls.Add(dl);

            status = new Label { Location = new Point(28, 362), Size = new Size(240, 20), ForeColor = th.Sub, Font = fSmall,
                Text = prevVer != null ? "Version installée : " + prevVer : "" };
            Controls.Add(status);

            cancel = new FlatBtn(th, false) { Text = "Annuler", Location = new Point(292, 354), Size = new Size(96, 32) };
            cancel.Click += delegate { Close(); };
            install = new FlatBtn(th, true) { Text = prevVer != null ? "Mettre à jour" : "Installer", Location = new Point(396, 354), Size = new Size(96, 32) };
            install.Click += OnInstall;
            Controls.Add(cancel); Controls.Add(install);
            AcceptButton = install;
            CancelButton = cancel;
            ActiveControl = install;

            if (prevVer != null)
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Program.RunKey))
                    tAuto.Checked = k != null && k.GetValue(Program.AppName) != null;
                tDesk.Checked = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "EcransTray.lnk"));
            }
            ResumeLayout(false);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = th.Light ? 0 : 1;
            try { DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float s = CurrentDpi() / 96f;
            int pad = (int)(28 * s), sz = (int)(48 * s);
            if (logo != null) g.DrawImage(logo, pad, (int)(28 * s), sz, sz);
            using (SolidBrush b = new SolidBrush(th.Text)) g.DrawString("EcransTray", fTitle, b, pad + sz + 14 * s, 26 * s);
            using (SolidBrush b = new SolidBrush(th.Sub))
                g.DrawString("Version " + Program.Version + "  ·  luminosité, HDR, fréquence et réveil des écrans", fSmall, b, pad + sz + 16 * s, 58 * s);
            using (Pen p = new Pen(th.Border)) g.DrawLine(p, 0, 340 * s, ClientSize.Width, 340 * s);
        }

        int CurrentDpi()
        {
            using (Graphics g = CreateGraphics()) return (int)g.DpiX;
        }

        void OnInstall(object sender, EventArgs e)
        {
            if (done.Visible) { Close(); return; }
            string dir = pathBox.Text.Trim();
            if (dir.Length == 0) return;
            try { dir = Path.GetFullPath(dir); }
            catch { MessageBox.Show(this, "Ce dossier n'est pas valide.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            install.Enabled = cancel.Enabled = browse.Enabled = pathBox.Enabled = false;
            tAuto.Enabled = tDesk.Enabled = tLaunch.Enabled = false;
            bar.Visible = true;
            bool auto = tAuto.Checked, desk = tDesk.Checked, launch = tLaunch.Checked;

            Thread t = new Thread(delegate()
            {
                Exception err = null;
                try
                {
                    Installer.Install(dir, auto, desk, launch, delegate(int pct, string msg)
                    {
                        BeginInvoke((MethodInvoker)delegate { bar.Value = pct; status.Text = msg; });
                    });
                }
                catch (Exception ex) { err = ex; }
                BeginInvoke((MethodInvoker)delegate
                {
                    if (err != null)
                    {
                        MessageBox.Show(this, "L'installation a échoué :\n" + err.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                        install.Enabled = cancel.Enabled = browse.Enabled = pathBox.Enabled = true;
                        tAuto.Enabled = tDesk.Enabled = tLaunch.Enabled = true;
                        bar.Visible = false; status.Text = "";
                        return;
                    }
                    options.Visible = false;
                    done.Visible = true;
                    status.Text = "Installé dans " + dir;
                    cancel.Visible = false;
                    install.Text = "Fermer";
                    install.Enabled = true;
                    install.Focus();
                });
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    // Interrupteur façon Windows 11, avec libellé
    class Toggle : Control
    {
        readonly Theme th;
        bool on;
        public bool Checked { get { return on; } set { on = value; Invalidate(); } }

        public Toggle(Theme theme, string text, bool value)
        {
            th = theme; Text = text; on = value;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); if (Enabled) Checked = !on; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) Checked = !on; }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : th.Back);
            Rectangle card = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Round(card, 6))
            using (SolidBrush b = new SolidBrush(th.Card))
            using (Pen pen = new Pen(Focused ? th.Accent : th.Border))
            { g.FillPath(b, p); g.DrawPath(pen, p); }

            float s = Height / 40f;
            int sw = (int)(40 * s), sh = (int)(20 * s);
            Rectangle sr = new Rectangle(Width - sw - (int)(12 * s), (Height - sh) / 2, sw, sh);
            Color fill = on ? th.Accent : th.Card;
            if (!Enabled) fill = Color.FromArgb(120, fill);
            using (GraphicsPath p = Round(sr, sh / 2))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (!on) using (Pen pen = new Pen(th.Sub, 1.2f * s)) g.DrawPath(pen, p);
            }
            int kd = (int)((on ? 12 : 10) * s);
            int kx = on ? sr.Right - kd - (int)(5 * s) : sr.X + (int)(5 * s);
            using (SolidBrush b = new SolidBrush(on ? th.AccentText : th.Sub))
                g.FillEllipse(b, kx, sr.Y + (sh - kd) / 2, kd, kd);

            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(14 * s), 0, sr.X - (int)(20 * s), Height),
                Enabled ? th.Text : th.Sub, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        public static GraphicsPath Round(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = Math.Max(1, rad * 2);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    class FlatBtn : Button
    {
        readonly Theme th; readonly bool primary;
        bool hover;

        public FlatBtn(Theme theme, bool isPrimary)
        {
            th = theme; primary = isPrimary;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : th.Back);
            Color bg = primary ? th.Accent : th.Card;
            if (hover && Enabled) bg = primary ? ControlPaint.Light(bg, 0.15f) : (th.Light ? Color.FromArgb(235, 235, 235) : Color.FromArgb(55, 55, 55));
            if (!Enabled) bg = Color.FromArgb(110, bg);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Toggle.Round(r, 5))
            {
                using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, p);
                if (!primary) using (Pen pen = new Pen(Focused ? th.Accent : th.Border)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, r, primary ? th.AccentText : th.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
