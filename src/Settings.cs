using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace EcransTray
{
    class ScheduleEntry { public TimeSpan At; public int Percent; }

    class Settings
    {
        // Veille sécurisée
        public Keys UnlockKey = Keys.None;   // None = n'importe quelle touche
        public int UnlockCount = 5;
        public double UnlockWindowSeconds = 4;

        // Réveil
        public bool AutoWake = true;
        public int ExpectedScreens = 0;

        // Luminosité
        public bool LinkBrightness = false;
        public bool ScheduleEnabled = false;
        public List<ScheduleEntry> Schedule = ParseSchedule("07:00=80; 19:00=60; 22:00=35");

        // HDR auto pour les jeux
        public bool AutoHdrGames = false;
        public List<string> HdrGames = new List<string>();

        // Fréquences : avertir si un écran perd ses hautes fréquences
        public bool WarnRefresh = true;
        public Dictionary<string, int> KnownMaxHz = new Dictionary<string, int>();

        // Raccourcis (vide = désactivé)
        public string HotkeySecureSleep = "Ctrl+Alt+End";
        public string HotkeyBrightnessUp = "Ctrl+Alt+PageUp";
        public string HotkeyBrightnessDown = "Ctrl+Alt+PageDown";
        public string HotkeyHdr = "Ctrl+Alt+H";
        public string HotkeyWake = "Ctrl+Alt+Home";

        public static string FilePath { get { return Path.Combine(Log.Dir, "settings.ini"); } }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string raw in File.ReadAllLines(FilePath))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                        int eq = line.IndexOf('=');
                        if (eq < 0) continue;
                        string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = line.Substring(eq + 1).Trim();
                        try { s.Apply(k, v); }
                        catch (Exception e) { Log.Write("Réglage invalide '" + line + "': " + e.Message); }
                    }
                }
            }
            catch (Exception e) { Log.Write("Erreur settings: " + e.Message); }
            s.Save();   // réécrit le fichier avec toutes les clés (les nouvelles apparaissent)
            return s;
        }

        void Apply(string k, string v)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            switch (k)
            {
                case "unlockkey":
                    UnlockKey = (v.Equals("Any", StringComparison.OrdinalIgnoreCase) || v.Equals("Toutes", StringComparison.OrdinalIgnoreCase))
                        ? Keys.None : (Keys)Enum.Parse(typeof(Keys), v, true);
                    break;
                case "unlockcount": UnlockCount = Math.Max(1, int.Parse(v)); break;
                case "unlockwindowseconds": UnlockWindowSeconds = double.Parse(v, ci); break;
                case "autowake": AutoWake = bool.Parse(v); break;
                case "expectedscreens": ExpectedScreens = int.Parse(v); break;
                case "linkbrightness": LinkBrightness = bool.Parse(v); break;
                case "scheduleenabled": ScheduleEnabled = bool.Parse(v); break;
                case "schedule": Schedule = ParseSchedule(v); break;
                case "autohdrgames": AutoHdrGames = bool.Parse(v); break;
                case "hdrgames":
                    HdrGames = new List<string>();
                    foreach (string g in v.Split(';', ','))
                    {
                        string n = g.Trim().ToLowerInvariant();
                        if (n.Length == 0) continue;
                        if (!n.EndsWith(".exe")) n += ".exe";
                        HdrGames.Add(n);
                    }
                    break;
                case "warnrefresh": WarnRefresh = bool.Parse(v); break;
                case "knownmaxhz":
                    KnownMaxHz = new Dictionary<string, int>();
                    foreach (string part in v.Split(';'))
                    {
                        int c = part.LastIndexOf(':');
                        int hz;
                        if (c > 0 && int.TryParse(part.Substring(c + 1).Trim(), out hz)) KnownMaxHz[part.Substring(0, c).Trim()] = hz;
                    }
                    break;
                case "hotkeysecuresleep": HotkeySecureSleep = v; break;
                case "hotkeybrightnessup": HotkeyBrightnessUp = v; break;
                case "hotkeybrightnessdown": HotkeyBrightnessDown = v; break;
                case "hotkeyhdr": HotkeyHdr = v; break;
                case "hotkeywake": HotkeyWake = v; break;
            }
        }

        public static List<ScheduleEntry> ParseSchedule(string v)
        {
            List<ScheduleEntry> l = new List<ScheduleEntry>();
            foreach (string part in v.Split(';'))
            {
                string[] kv = part.Split('=');
                if (kv.Length != 2) continue;
                TimeSpan at;
                int pct;
                if (TimeSpan.TryParse(kv[0].Trim(), CultureInfo.InvariantCulture, out at) && int.TryParse(kv[1].Trim().TrimEnd('%'), out pct))
                {
                    ScheduleEntry se = new ScheduleEntry(); se.At = at; se.Percent = Math.Max(0, Math.Min(100, pct));
                    l.Add(se);
                }
            }
            l.Sort(delegate(ScheduleEntry a, ScheduleEntry b) { return a.At.CompareTo(b.At); });
            return l;
        }

        public string ScheduleText()
        {
            List<string> parts = new List<string>();
            foreach (ScheduleEntry e in Schedule) parts.Add(e.At.ToString(@"hh\:mm") + "=" + e.Percent);
            return string.Join("; ", parts.ToArray());
        }

        // Plage horaire active (la dernière entrée passée, ou celle de la veille)
        public ScheduleEntry CurrentSlot(DateTime now)
        {
            if (Schedule.Count == 0) return null;
            ScheduleEntry cur = Schedule[Schedule.Count - 1];
            foreach (ScheduleEntry e in Schedule) if (e.At <= now.TimeOfDay) cur = e;
            return cur;
        }

        public ScheduleEntry NextSlot(DateTime now)
        {
            if (Schedule.Count == 0) return null;
            foreach (ScheduleEntry e in Schedule) if (e.At > now.TimeOfDay) return e;
            return Schedule[0];
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Log.Dir);
                List<string> l = new List<string>();
                l.Add("# Réglages EcransTray : les changements sont pris en compte dès l'enregistrement du fichier.");
                l.Add("");
                l.Add("# --- Veille sécurisée ---");
                l.Add("# Touche à taper pour réveiller : Any = n'importe quelle touche, ou un nom (Space, Enter, F12, A...)");
                l.Add("UnlockKey=" + (UnlockKey == Keys.None ? "Any" : UnlockKey.ToString()));
                l.Add("UnlockCount=" + UnlockCount);
                l.Add("# Délai max (secondes) pour faire tous les appuis");
                l.Add("UnlockWindowSeconds=" + UnlockWindowSeconds.ToString(CultureInfo.InvariantCulture));
                l.Add("");
                l.Add("# --- Réveil ---");
                l.Add("AutoWake=" + B(AutoWake));
                l.Add("# Nombre d'écrans attendus (0 = détecté automatiquement)");
                l.Add("ExpectedScreens=" + ExpectedScreens);
                l.Add("");
                l.Add("# --- Luminosité ---");
                l.Add("LinkBrightness=" + B(LinkBrightness));
                l.Add("ScheduleEnabled=" + B(ScheduleEnabled));
                l.Add("# Heure=pourcentage, séparés par des points-virgules");
                l.Add("Schedule=" + ScheduleText());
                l.Add("");
                l.Add("# --- HDR automatique pour les jeux ---");
                l.Add("AutoHdrGames=" + B(AutoHdrGames));
                l.Add("# Noms des .exe séparés par des points-virgules, ex : eldenring.exe; cyberpunk2077.exe");
                l.Add("HdrGames=" + string.Join("; ", HdrGames.ToArray()));
                l.Add("");
                l.Add("# --- Fréquences ---");
                l.Add("# Prévenir si un écran revient avec moins de Hz que d'habitude (connexion HDMI/DP dégradée)");
                l.Add("WarnRefresh=" + B(WarnRefresh));
                List<string> hz = new List<string>();
                foreach (KeyValuePair<string, int> kv in KnownMaxHz) hz.Add(kv.Key + ":" + kv.Value);
                l.Add("# Fréquence max connue par écran (appris automatiquement)");
                l.Add("KnownMaxHz=" + string.Join("; ", hz.ToArray()));
                l.Add("");
                l.Add("# --- Raccourcis clavier (vide = désactivé). Modificateurs : Ctrl, Alt, Shift, Win ---");
                l.Add("HotkeySecureSleep=" + HotkeySecureSleep);
                l.Add("HotkeyWake=" + HotkeyWake);
                l.Add("HotkeyBrightnessUp=" + HotkeyBrightnessUp);
                l.Add("HotkeyBrightnessDown=" + HotkeyBrightnessDown);
                l.Add("HotkeyHdr=" + HotkeyHdr);
                string text = string.Join(Environment.NewLine, l.ToArray()) + Environment.NewLine;
                if (!File.Exists(FilePath) || File.ReadAllText(FilePath) != text)
                    File.WriteAllText(FilePath, text, new System.Text.UTF8Encoding(false));
            }
            catch (Exception e) { Log.Write("Erreur sauvegarde settings: " + e.Message); }
        }

        static string B(bool b) { return b ? "true" : "false"; }

        public static void OpenInEditor()
        {
            try { System.Diagnostics.Process.Start("notepad.exe", "\"" + FilePath + "\""); } catch { }
        }
    }
}
