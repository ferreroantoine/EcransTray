using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EcransTray
{
    partial class App : NativeWindow, IDisposable
    {
        public Settings Settings;
        public static Icon TrayIcon;
        public bool DisplayOn = true;

        readonly NotifyIcon icon;
        readonly ContextMenuStrip menu;
        readonly SecureSleep secure;
        readonly Flyout flyout;
        readonly SynchronizationContext ui;
        int wakeRunning;
        DateTime lastAutoCheck = DateTime.MinValue;

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "EcransTray";

        public App()
        {
            ui = SynchronizationContext.Current;
            Settings = Settings.Load();
            CreateHandle(new CreateParams());

            Guid g = Native.GUID_CONSOLE_DISPLAY_STATE;
            Native.RegisterPowerSettingNotification(Handle, ref g, 0);

            secure = new SecureSleep(this);
            flyout = new Flyout(this);
            Brightness.Start();

            menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.Opening += delegate { BuildMenu(); };
            menu.Items.Add("...");

            icon = new NotifyIcon();
            TrayIcon = MakeIcon();
            icon.Icon = TrayIcon;
            icon.Text = "Écrans";
            icon.ContextMenuStrip = menu;
            icon.Visible = true;
            icon.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) flyout.Toggle();
            };

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;

            InitFeatures();
            Learn(Displays.ActiveCount());
            Log.Write("Démarrage, écrans actifs: " + Displays.ActiveCount() + ", attendus: " + Expected);
        }

        // ---------- état écrans ----------

        public int Expected
        {
            get { Learn(Displays.ActiveCount()); return Settings.ExpectedScreens > 0 ? Settings.ExpectedScreens : learned; }
        }
        int learned;

        void Learn(int count)
        {
            if (count > learned) learned = count;
        }

        // ---------- menu clic droit (minimal) ----------

        void BuildMenu()
        {
            menu.Items.Clear();
            menu.Items.Add("Ouvrir le panneau", null, delegate { flyout.ShowFlyout(); });
            menu.Items.Add("Réveiller les écrans", null, delegate { WakeScreens(true); });
            menu.Items.Add("Veille sécurisée", null, delegate { StartSecureSleep(); });
            menu.Items.Add("Paramètres", null, delegate { OpenSettings(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quitter", null, delegate { Application.Exit(); });
        }

        public static string KeyLabel(Keys k)
        {
            switch (k)
            {
                case Keys.Space: return "Espace";
                case Keys.Enter: return "Entrée";
                case Keys.Escape: return "Échap";
                default: return k.ToString();
            }
        }

        public void ShowPanel() { flyout.ShowFlyout(); }

        public static string UnlockHint(Settings s)
        {
            if (s.UnlockKey == Keys.None) return s.UnlockCount + " appuis clavier pour réveiller";
            return s.UnlockCount + "× " + KeyLabel(s.UnlockKey) + " pour réveiller";
        }

        public void StartSecureSleep() { secure.Start(); }

        public void OpenLog()
        {
            try { Process.Start("notepad.exe", "\"" + System.IO.Path.Combine(Log.Dir, "log.txt") + "\""); } catch { }
        }

        // ---------- actions ----------

        public void MonitorsOff()
        {
            Native.SendMessage(Handle, Native.WM_SYSCOMMAND, (IntPtr)Native.SC_MONITORPOWER, (IntPtr)2);
        }

        public void WakeScreens(bool manual)
        {
            if (Interlocked.Exchange(ref wakeRunning, 1) == 1) return;
            Thread th = new Thread(delegate()
            {
                try { WakeSequence(manual); }
                catch (Exception e) { Log.Write("Erreur réveil: " + e); }
                finally { Interlocked.Exchange(ref wakeRunning, 0); }
                StartWakeGuard(manual ? "réveil manuel" : "réveil", manual);
            });
            th.IsBackground = true;
            th.Start();
        }

        void WakeSequence(bool manual)
        {
            Log.Write("Réveil (" + (manual ? "manuel" : "auto") + ")");
            if (manual) BeginInvokeSafe(delegate { PowerOnAllSingles(); });
            InputSim.NudgeMouse();
            Native.PostMessage(Handle, Native.WM_SYSCOMMAND, (IntPtr)Native.SC_MONITORPOWER, (IntPtr)(-1));
            Thread.Sleep(2500);

            int expected = Expected;
            int count = Displays.ActiveCount();
            Log.Write("  écrans actifs " + count + "/" + expected);
            if (count >= expected && !manual) return;

            RunDisplaySwitch();
            Thread.Sleep(5000);
            count = Displays.ActiveCount();
            Log.Write("  après Étendre: " + count + "/" + expected);

            if (count < expected)
            {
                InputSim.RestartGraphicsDriver();
                Thread.Sleep(7000);
                count = Displays.ActiveCount();
                Log.Write("  après redémarrage pilote: " + count + "/" + expected);
                if (count < expected)
                {
                    RunDisplaySwitch();
                    Thread.Sleep(5000);
                    count = Displays.ActiveCount();
                    Log.Write("  après 2e Étendre: " + count + "/" + expected);
                }
            }

            int final = count;
            if (final < expected)
                Notify("Écran toujours absent", final + " écran(s) sur " + expected + ". Il faudra peut-être débrancher/rebrancher l'écran manquant.");
            else if (manual)
                Notify("Écrans réveillés", final + " écran(s) actif(s).");
            else
                Notify("Écran récupéré", "Un écran manquait, il a été réveillé automatiquement.");
        }

        static void RunDisplaySwitch()
        {
            try
            {
                Process p = Process.Start(new ProcessStartInfo(
                    Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\DisplaySwitch.exe"), "/extend")
                    { UseShellExecute = false, CreateNoWindow = true });
                if (p != null) p.WaitForExit(10000);
            }
            catch (Exception e) { Log.Write("DisplaySwitch: " + e.Message); }
        }

        void ScheduleAutoCheck(string reason)
        {
            if (!Settings.AutoWake || secure.Active) return;
            if ((DateTime.Now - lastAutoCheck).TotalSeconds < 20) return;
            lastAutoCheck = DateTime.Now;
            Log.Write("Vérification auto (" + reason + ")");
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 6000;
            t.Tick += delegate
            {
                t.Stop(); t.Dispose();
                if (secure.Active) return;
                if (Displays.ActiveCount() < Expected) WakeScreens(false);
            };
            t.Start();
        }

        public void Notify(string title, string text)
        {
            BeginInvokeSafe(delegate
            {
                icon.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);
                if (flyout.Visible) flyout.RefreshState();
            });
        }

        public void BeginInvokeSafe(Action a)
        {
            if (ui != null) ui.Post(delegate { a(); }, null); else a();
        }

        // ---------- événements système ----------

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY) { OnHotkey(m.WParam.ToInt32()); return; }
            if (m.Msg == Native.WM_POWERBROADCAST && m.WParam.ToInt32() == Native.PBT_POWERSETTINGCHANGE)
            {
                POWERBROADCAST_SETTING s = (POWERBROADCAST_SETTING)Marshal.PtrToStructure(m.LParam, typeof(POWERBROADCAST_SETTING));
                if (s.PowerSetting == Native.GUID_CONSOLE_DISPLAY_STATE)
                {
                    bool on = s.Data != 0;
                    bool was = DisplayOn;
                    DisplayOn = on;
                    if (on && !was)
                    {
                        if (secure.Active)
                        {
                            Log.Write("Écran rallumé pendant la veille sécurisée -> on rééteint");
                            MonitorsOff();
                        }
                        else { ScheduleAutoCheck("écran rallumé"); CheckRefreshSoon(10000); StartWakeGuard("écran rallumé", false); }
                    }
                }
            }
            base.WndProc(ref m);
        }

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                ScheduleAutoCheck("sortie de veille");
                StartWakeGuard("sortie de veille", false);
                ReapplyScheduleAfterWake();
                CheckRefreshSoon(12000);
            }
        }

        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock && secure.Active) secure.Stop(false);
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.SessionLogon)
            {
                ScheduleAutoCheck("déverrouillage");
                StartWakeGuard("déverrouillage", false);
                CheckRefreshSoon(10000);
            }
        }

        // ---------- démarrage auto ----------

        public static bool IsStartupEnabled()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(RunName) != null;
        }

        public static void SetStartup(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(RunName, false);
            }
        }

        // ---------- icône ----------

        // Icône monochrome unie (blanche sur barre sombre, noire sur barre claire), style Twinkle Tray
        static Icon MakeIcon()
        {
            int size;
            using (Graphics sg = Graphics.FromHwnd(IntPtr.Zero)) size = (int)Math.Round(16 * sg.DpiX / 96f);
            float k = size / 16f;
            Color c = Flyout.IsTaskbarLight() ? Color.Black : Color.White;
            Bitmap b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            using (SolidBrush br = new SolidBrush(c))
            using (Pen pen = new Pen(c, 1.5f * k))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // écran (contour arrondi)
                RectangleF r = new RectangleF(1.25f * k, 2f * k, 13.5f * k, 9f * k);
                using (GraphicsPath path = new GraphicsPath())
                {
                    float d = 2.5f * k;
                    path.AddArc(r.X, r.Y, d, d, 180, 90);
                    path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                    path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                    path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                    path.CloseFigure();
                    g.DrawPath(pen, path);
                }
                // pied
                g.FillRectangle(br, 7.25f * k, 11.5f * k, 1.5f * k, 2.2f * k);
                using (GraphicsPath foot = new GraphicsPath())
                {
                    g.FillRectangle(br, 4.5f * k, 13.2f * k, 7f * k, 1.5f * k);
                }
            }
            return Icon.FromHandle(b.GetHicon());
        }

        public void Dispose()
        {
            if (secure.Active) secure.Stop(false);
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            DisposeFeatures();
            flyout.Dispose();
            icon.Visible = false;
            icon.Dispose();
            DestroyHandle();
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (Mutex m = new Mutex(true, "EcransTray_SingleInstance", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log.Write("Exception: " + e.Exception); };
                SetProcessDPIAware();
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

                if (args.Length > 0 && args[0] == "--caps")
                {
                    System.IO.File.WriteAllText(System.IO.Path.Combine(Log.Dir, "caps.txt"), Brightness.DumpCapabilities());
                    return;
                }
                if (args.Length > 0 && args[0] == "--list")
                {
                    foreach (DisplayTarget t in Displays.GetActive())
                        Console.WriteLine(t.Name + " | HDR supporté=" + t.HdrSupported + " activé=" + t.HdrEnabled + " nouvelleAPI=" + t.UsesNewApi);
                    return;
                }

                using (App app = new App())
                {
                    if (Array.IndexOf(args, "--settings") >= 0)
                    {
                        App a2 = app;
                        SynchronizationContext.Current.Post(delegate { a2.OpenSettings(); }, null);
                    }
                    if (Array.IndexOf(args, "--show") >= 0)
                    {
                        App a = app;
                        SynchronizationContext.Current.Post(delegate { a.ShowPanel(); }, null);
                    }
                    Application.Run();
                }
            }
        }
    }
}
