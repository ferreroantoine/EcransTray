using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace EcransTray
{
    // Fonctions ajoutées : luminosité programmée, HDR auto pour les jeux, raccourcis, extinction d'un seul écran.
    partial class App
    {
        System.Windows.Forms.Timer scheduleTimer, gameTimer, settingsDebounce;
        FileSystemWatcher settingsWatcher;
        ScheduleEntry lastSlot;
        bool scheduleForce = true;

        bool autoHdrActive;
        readonly List<string> autoHdrChanged = new List<string>();   // écrans dont on a allumé le HDR
        string autoHdrGame;

        public readonly HashSet<string> OffScreens = new HashSet<string>();   // clés gdi des écrans éteints seuls

        const int WM_HOTKEY = 0x0312;
        readonly List<int> hotkeyIds = new List<int>();

        void InitFeatures()
        {
            scheduleTimer = new System.Windows.Forms.Timer();
            scheduleTimer.Interval = 20000;
            scheduleTimer.Tick += delegate { ApplySchedule(false); };
            scheduleTimer.Start();

            gameTimer = new System.Windows.Forms.Timer();
            gameTimer.Interval = 4000;
            gameTimer.Tick += delegate { CheckGames(); };
            gameTimer.Start();

            settingsDebounce = new System.Windows.Forms.Timer();
            settingsDebounce.Interval = 400;
            settingsDebounce.Tick += delegate { settingsDebounce.Stop(); ReloadSettings(); };
            try
            {
                settingsWatcher = new FileSystemWatcher(Log.Dir, "settings.ini");
                settingsWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size;
                settingsWatcher.Changed += delegate { BeginInvokeSafe(delegate { settingsDebounce.Stop(); settingsDebounce.Start(); }); };
                settingsWatcher.EnableRaisingEvents = true;
            }
            catch (Exception e) { Log.Write("Surveillance réglages impossible: " + e.Message); }

            RegisterHotkeys();

            refreshDebounce = new System.Windows.Forms.Timer();
            refreshDebounce.Tick += delegate { refreshDebounce.Stop(); CheckRefresh(); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            CheckRefreshSoon(5000);

            // première application de l'horaire, une fois la luminosité lue
            System.Windows.Forms.Timer first = new System.Windows.Forms.Timer();
            first.Interval = 3000;
            first.Tick += delegate { first.Stop(); first.Dispose(); ApplySchedule(true); };
            first.Start();
        }

        void ReloadSettings()
        {
            Settings = Settings.Load();
            RegisterHotkeys();
            scheduleForce = true;
            ApplySchedule(false);
            Log.Write("Réglages rechargés");
        }

        public void SaveSettings()
        {
            if (settingsWatcher != null) settingsWatcher.EnableRaisingEvents = false;
            Settings.Save();
            if (settingsWatcher != null) settingsWatcher.EnableRaisingEvents = true;
            if (flyout.Visible) flyout.Invalidate();
        }

        SettingsForm settingsForm;

        public void OpenSettings()
        {
            if (settingsForm == null || settingsForm.IsDisposed)
            {
                settingsForm = new SettingsForm(this);
                settingsForm.FormClosed += delegate { settingsForm = null; RegisterHotkeys(); };
                settingsForm.Show();
            }
            else
            {
                if (settingsForm.WindowState == FormWindowState.Minimized) settingsForm.WindowState = FormWindowState.Normal;
                settingsForm.Activate();
            }
        }

        // ---------- luminosité selon l'heure ----------

        public void SetScheduleEnabled(bool on)
        {
            Settings.ScheduleEnabled = on;
            SaveSettings();
            if (on) { scheduleForce = true; ApplySchedule(false); }
        }

        public void ApplySchedule(bool force)
        {
            if (!Settings.ScheduleEnabled || secure.Active) return;
            ScheduleEntry slot = Settings.CurrentSlot(DateTime.Now);
            if (slot == null) return;
            if (!force && !scheduleForce && lastSlot != null && lastSlot.At == slot.At && lastSlot.Percent == slot.Percent) return;
            lastSlot = slot;
            scheduleForce = false;
            Log.Write("Horaire : luminosité " + slot.Percent + " % (plage " + slot.At.ToString(@"hh\:mm") + ")");
            Brightness.SetAll(slot.Percent);
        }

        void ReapplyScheduleAfterWake()
        {
            scheduleForce = true;
            Brightness.RequestRefresh();
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 8000;
            t.Tick += delegate { t.Stop(); t.Dispose(); ApplySchedule(true); };
            t.Start();
        }

        // ---------- HDR automatique pour les jeux ----------

        public void SetAutoHdr(bool on)
        {
            Settings.AutoHdrGames = on;
            SaveSettings();
            if (!on && autoHdrActive) RestoreHdr();
        }

        void CheckGames()
        {
            if (!Settings.AutoHdrGames || Settings.HdrGames.Count == 0)
            {
                if (autoHdrActive) RestoreHdr();
                return;
            }
            string running = null;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName.ToLowerInvariant() + ".exe";
                    if (Settings.HdrGames.Contains(n)) { running = n; break; }
                }
                catch { }
                finally { p.Dispose(); }
            }

            if (running != null && !autoHdrActive)
            {
                autoHdrActive = true;
                autoHdrGame = running;
                autoHdrChanged.Clear();
                foreach (DisplayTarget t in Displays.GetActive())
                {
                    if (t.HdrSupported && !t.HdrEnabled && Displays.SetHdr(t, true)) autoHdrChanged.Add(t.Name);
                }
                Log.Write("HDR auto ON pour " + running + " (" + autoHdrChanged.Count + " écran(s))");
                if (autoHdrChanged.Count > 0) Notify("HDR activé", "Jeu détecté : " + running);
            }
            else if (running == null && autoHdrActive)
            {
                RestoreHdr();
            }
        }

        void RestoreHdr()
        {
            foreach (DisplayTarget t in Displays.GetActive())
                if (autoHdrChanged.Contains(t.Name) && t.HdrEnabled) Displays.SetHdr(t, false);
            Log.Write("HDR auto OFF (" + autoHdrGame + " fermé)");
            autoHdrChanged.Clear();
            autoHdrActive = false;
            autoHdrGame = null;
        }

        // ---------- fréquences dégradées ----------

        System.Windows.Forms.Timer refreshDebounce;
        readonly HashSet<string> refreshWarned = new HashSet<string>();

        void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            BeginInvokeSafe(delegate { CheckRefreshSoon(4000); });
        }

        public void CheckRefreshSoon(int ms)
        {
            refreshDebounce.Stop();
            refreshDebounce.Interval = ms;
            refreshDebounce.Start();
        }

        // Fréquence max habituelle de cet écran, ou 0 si inconnue
        public int KnownMaxHz(string name)
        {
            int hz;
            return name != null && Settings.KnownMaxHz.TryGetValue(name, out hz) ? hz : 0;
        }

        void CheckRefresh()
        {
            bool learned = false;
            foreach (DisplayTarget t in Displays.GetActive())
            {
                if (t.MaxHz <= 0) continue;
                int known = KnownMaxHz(t.Name);
                if (t.MaxHz > known)
                {
                    Settings.KnownMaxHz[t.Name] = t.MaxHz;
                    learned = true;
                    refreshWarned.Remove(t.Name);
                    if (known > 0) Log.Write("Fréquence de " + t.Name + " revenue à " + t.MaxHz + " Hz");
                }
                else if (t.MaxHz < known)
                {
                    if (!refreshWarned.Contains(t.Name))
                    {
                        refreshWarned.Add(t.Name);
                        Log.Write("Fréquence dégradée : " + t.Name + " limité à " + t.MaxHz + " Hz au lieu de " + known + " Hz");
                        if (Settings.WarnRefresh)
                            Notify(t.Name + " limité à " + t.MaxHz + " Hz",
                                "Il monte normalement à " + known + " Hz : la connexion s'est mal négociée. Débranche et rebranche son câble (ou son alimentation).");
                    }
                }
                else refreshWarned.Remove(t.Name);
                if (t.CurrentHz > 0 && t.MaxHz >= KnownMaxHz(t.Name) && t.CurrentHz <= t.MaxHz)
                    PreferredHz[t.Name] = t.CurrentHz;
            }
            if (learned) SaveSettings();
            if (flyout.Visible) flyout.RefreshState();
        }

        // ---------- sécurité de réveil ----------
        // Après chaque réveil, vérifie pendant ~45 s que chaque écran est vraiment allumé (DDC) et reçoit
        // un mode qu'il peut afficher ; sinon escalade : rallumage DDC -> veille/rallumage + entrée
        // -> reset du mode -> redémarrage du pilote. Les tentatives se rejouent jusqu'à ce que tout soit stable.

        int guardRunning;
        public readonly Dictionary<string, int> PreferredHz = new Dictionary<string, int>();

        public void StartWakeGuard(string reason, bool manual)
        {
            if (Interlocked.Exchange(ref guardRunning, 1) == 1) return;
            HashSet<string> skip = new HashSet<string>(OffScreens);
            System.Threading.Thread th = new System.Threading.Thread(delegate()
            {
                try { WakeGuard(reason, manual, skip); }
                catch (Exception e) { Log.Write("Sécurité de réveil : " + e.Message); }
                finally { Interlocked.Exchange(ref guardRunning, 0); }
            });
            th.IsBackground = true;
            th.Start();
        }

        void WakeGuard(string reason, bool manual, HashSet<string> skip)
        {
            Log.Write("Sécurité de réveil (" + reason + ")");
            System.Threading.Thread.Sleep(manual ? 500 : 3000);
            Dictionary<string, int> fails = new Dictionary<string, int>();
            List<string> fixedNames = new List<string>();
            bool driverRestarted = false;
            int okStreak = 0;

            if (manual)
            {
                // l'utilisateur a demandé un réveil : on applique d'office le remède à chaque écran qui ne répond pas « allumé »
                Brightness.RefreshNow();
                foreach (DisplayTarget t in Displays.GetActive())
                {
                    if (t.Gdi == null || skip.Contains(t.Gdi)) continue;
                    int pw = Brightness.ReadPower(t.Gdi);
                    bool bad = pw != 1 || (t.CurrentHz > t.MaxHz && t.MaxHz > 0);
                    if (bad) { Brightness.PowerCycleAndReselect(t.Gdi); fixedNames.Add(t.Name); }
                }
            }

            for (int round = 0; round < 12; round++)
            {
                if (secure.Active) return;
                Brightness.RefreshNow();
                bool allOk = true;
                foreach (DisplayTarget t in Displays.GetActive())
                {
                    if (t.Gdi == null || skip.Contains(t.Gdi)) continue;
                    int pw = Brightness.ReadPower(t.Gdi);
                    bool asleep = pw >= 2 && pw <= 5;
                    bool badMode = t.CurrentHz > 0 && t.MaxHz > 0 && t.CurrentHz > t.MaxHz;
                    if (!asleep && !badMode) { fails[t.Name] = 0; continue; }

                    allOk = false;
                    int k;
                    fails.TryGetValue(t.Name, out k);
                    k++;
                    fails[t.Name] = k;
                    Log.Write("  " + t.Name + " pas prêt (D6=" + pw + ", " + t.CurrentHz + " Hz / max " + t.MaxHz + ") - tentative " + k);
                    if (!fixedNames.Contains(t.Name)) fixedNames.Add(t.Name);

                    if (badMode && t.MaxHz > 0 && k >= 3)
                        Displays.SetRefresh(t.Gdi, t.MaxHz);   // dernier recours : une fréquence que la liaison accepte

                    if (k == 1 && asleep) Brightness.PowerOnNow(t.Gdi);
                    else if (k == 1 || k == 2 || k == 4) Brightness.PowerCycleAndReselect(t.Gdi);
                    else if (k == 3) Displays.ResetMode(t.Gdi);
                    else if (!driverRestarted) { driverRestarted = true; InputSim.RestartGraphicsDriver(); System.Threading.Thread.Sleep(6000); }
                }

                if (allOk)
                {
                    okStreak++;
                    if (okStreak >= 2) break;
                }
                else okStreak = 0;
                System.Threading.Thread.Sleep(4000);
            }

            // remet la fréquence habituelle si la liaison la permet de nouveau
            foreach (DisplayTarget t in Displays.GetActive())
            {
                int pref;
                if (t.Gdi != null && PreferredHz.TryGetValue(t.Name, out pref) && pref > t.CurrentHz && t.Rates.Contains(pref))
                    Displays.SetRefresh(t.Gdi, pref);
            }

            if (fixedNames.Count > 0)
            {
                Log.Write("Sécurité de réveil : terminé (" + string.Join(", ", fixedNames.ToArray()) + ")");
                Notify("Écran rallumé", string.Join(", ", fixedNames.ToArray()) + " ne s'était pas bien réveillé : relancé automatiquement.");
            }
            BeginInvokeSafe(delegate { if (flyout.Visible) flyout.RefreshState(); });
        }

        // ---------- un seul écran ----------

        public bool IsScreenOff(string gdi) { return gdi != null && OffScreens.Contains(gdi); }

        public void ToggleScreenPower(string gdi)
        {
            if (gdi == null) return;
            bool off = !OffScreens.Contains(gdi);
            if (off) OffScreens.Add(gdi); else OffScreens.Remove(gdi);
            Brightness.Power(gdi, !off);
        }

        void PowerOnAllSingles()
        {
            foreach (string gdi in OffScreens) Brightness.Power(gdi, true);
            OffScreens.Clear();
        }

        // ---------- luminosité liée / pas à pas ----------

        public void AdjustBrightness(int delta)
        {
            List<string> all = Brightness.AllGdi();
            if (Settings.LinkBrightness)
            {
                int max = -1;
                foreach (string g in all) { bool a, k; max = Math.Max(max, Brightness.Get(g, out a, out k)); }
                if (max >= 0) Brightness.SetAll(max + delta);
            }
            else
            {
                foreach (string g in all)
                {
                    bool a, k;
                    int v = Brightness.Get(g, out a, out k);
                    if (a && v >= 0) Brightness.Set(g, v + delta);
                }
            }
        }

        public void ToggleAllHdr()
        {
            List<DisplayTarget> ts = Displays.GetActive();
            bool anyOn = false;
            foreach (DisplayTarget t in ts) if (t.HdrSupported && t.HdrEnabled) anyOn = true;
            foreach (DisplayTarget t in ts) if (t.HdrSupported && t.HdrEnabled != !anyOn) Displays.SetHdr(t, !anyOn);
            Notify("HDR", anyOn ? "HDR désactivé" : "HDR activé");
        }

        // ---------- raccourcis clavier ----------

        public void SuspendHotkeys()
        {
            foreach (int id in hotkeyIds) UnregisterHotKey(Handle, id);
            hotkeyIds.Clear();
        }

        public void RegisterHotkeys()
        {
            foreach (int id in hotkeyIds) UnregisterHotKey(Handle, id);
            hotkeyIds.Clear();
            Register(1, Settings.HotkeySecureSleep);
            Register(2, Settings.HotkeyWake);
            Register(3, Settings.HotkeyBrightnessUp);
            Register(4, Settings.HotkeyBrightnessDown);
            Register(5, Settings.HotkeyHdr);
        }

        void Register(int id, string spec)
        {
            if (string.IsNullOrEmpty(spec)) return;
            uint mods = 0x4000;   // MOD_NOREPEAT
            Keys key = Keys.None;
            try
            {
                foreach (string part in spec.Split('+'))
                {
                    string x = part.Trim().ToLowerInvariant();
                    if (x == "ctrl" || x == "control") mods |= 2;
                    else if (x == "alt") mods |= 1;
                    else if (x == "shift" || x == "maj") mods |= 4;
                    else if (x == "win") mods |= 8;
                    else key = (Keys)Enum.Parse(typeof(Keys), part.Trim(), true);
                }
            }
            catch { Log.Write("Raccourci invalide : " + spec); return; }
            if (key == Keys.None) return;
            if (RegisterHotKey(Handle, id, mods, (uint)key)) hotkeyIds.Add(id);
            else Log.Write("Raccourci déjà utilisé par une autre appli : " + spec);
        }

        void OnHotkey(int id)
        {
            switch (id)
            {
                case 1: StartSecureSleep(); break;
                case 2: WakeScreens(true); break;
                case 3: AdjustBrightness(+10); break;
                case 4: AdjustBrightness(-10); break;
                case 5: ToggleAllHdr(); break;
            }
            if (flyout.Visible) flyout.RefreshState();
        }

        void DisposeFeatures()
        {
            foreach (int id in hotkeyIds) UnregisterHotKey(Handle, id);
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            if (settingsWatcher != null) settingsWatcher.Dispose();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }
}
