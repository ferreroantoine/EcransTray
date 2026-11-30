using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace EcransTray
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    // Luminosité via DDC/CI (comme Twinkle Tray). Tout l'accès DDC se fait sur un seul thread de fond,
    // car chaque commande prend 40 à 100 ms.
    static class Brightness
    {
        class Mon { public IntPtr Phys; public int Cur; public int Max; public bool Ok; }

        static readonly object lk = new object();
        static readonly Dictionary<string, Mon> mons = new Dictionary<string, Mon>();     // clé : \\.\DISPLAYx
        static readonly Dictionary<string, int> pending = new Dictionary<string, int>();
        static bool refreshRequested;
        static int pendingAll = -1;
        static readonly Dictionary<string, bool> pendingPower = new Dictionary<string, bool>();
        static readonly AutoResetEvent ev = new AutoResetEvent(false);
        static Thread worker;

        public static event Action Updated;

        public static void Start()
        {
            worker = new Thread(Loop);
            worker.IsBackground = true;
            worker.Start();
            RequestRefresh();
        }

        public static void RequestRefresh()
        {
            lock (lk) refreshRequested = true;
            ev.Set();
        }

        // renvoie -1 si inconnu / non disponible, sinon 0..100
        public static int Get(string gdi, out bool available, out bool known)
        {
            lock (lk)
            {
                Mon m;
                known = gdi != null && mons.TryGetValue(gdi, out m);
                if (!known) { available = false; return -1; }
                m = mons[gdi];
                available = m.Ok;
                if (!m.Ok || m.Max <= 0) return -1;
                return (int)Math.Round(m.Cur * 100.0 / m.Max);
            }
        }

        public static void Set(string gdi, int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            lock (lk)
            {
                Mon m;
                if (gdi == null || !mons.TryGetValue(gdi, out m) || !m.Ok) return;
                m.Cur = (int)Math.Round(percent * m.Max / 100.0);
                pending[gdi] = m.Cur;
            }
            ev.Set();
        }

        // Met tous les écrans au même pourcentage (appliqué après un éventuel rafraîchissement)
        public static void SetAll(int percent)
        {
            lock (lk) pendingAll = Math.Max(0, Math.Min(100, percent));
            ev.Set();
        }

        public static List<string> AllGdi()
        {
            lock (lk) return new List<string>(mons.Keys);
        }

        // Allume / met en veille un seul écran via DDC/CI (VCP 0xD6)
        public static void Power(string gdi, bool on)
        {
            if (gdi == null) return;
            lock (lk) pendingPower[gdi] = on;
            ev.Set();
        }

        static void Loop()
        {
            while (true)
            {
                ev.WaitOne();
                try { lock (ddc) Step(); }
                catch (Exception e) { Log.Write("DDC: " + e.Message); }
            }
        }

        static void Step()
        {
            {
                bool doRefresh;
                lock (lk) { doRefresh = refreshRequested; refreshRequested = false; }
                if (doRefresh)
                {
                    try { DoRefresh(); } catch (Exception e) { Log.Write("DDC refresh: " + e.Message); }
                    Action u = Updated; if (u != null) u();
                }

                int all;
                lock (lk)
                {
                    all = pendingAll; pendingAll = -1;
                    if (all >= 0)
                        foreach (KeyValuePair<string, Mon> kv in mons)
                            if (kv.Value.Ok) { kv.Value.Cur = (int)Math.Round(all * kv.Value.Max / 100.0); pending[kv.Key] = kv.Value.Cur; }
                }
                if (all >= 0) { Action u2 = Updated; if (u2 != null) u2(); }

                KeyValuePair<string, bool>[] pw;
                lock (lk)
                {
                    pw = new KeyValuePair<string, bool>[pendingPower.Count];
                    ((ICollection<KeyValuePair<string, bool>>)pendingPower).CopyTo(pw, 0);
                    pendingPower.Clear();
                }
                foreach (KeyValuePair<string, bool> kv in pw)
                {
                    IntPtr h;
                    lock (lk) { Mon m; h = mons.TryGetValue(kv.Key, out m) ? m.Phys : IntPtr.Zero; }
                    if (h == IntPtr.Zero) { Log.Write("DDC alim: écran inconnu " + kv.Key); continue; }
                    bool ok = SetVCPFeature(h, 0xD6, kv.Value ? 1u : 4u);
                    if (!ok && !kv.Value) ok = SetVCPFeature(h, 0xD6, 5u);
                    Log.Write("DDC alim " + kv.Key + " -> " + (kv.Value ? "on" : "veille") + (ok ? "" : " (échec)"));
                }

                while (true)
                {
                    KeyValuePair<string, int>[] work;
                    Dictionary<string, IntPtr> handles = new Dictionary<string, IntPtr>();
                    lock (lk)
                    {
                        if (pending.Count == 0) break;
                        work = new KeyValuePair<string, int>[pending.Count];
                        ((ICollection<KeyValuePair<string, int>>)pending).CopyTo(work, 0);
                        pending.Clear();
                        foreach (KeyValuePair<string, int> kv in work)
                        {
                            Mon m;
                            handles[kv.Key] = mons.TryGetValue(kv.Key, out m) ? m.Phys : IntPtr.Zero;
                        }
                    }
                    foreach (KeyValuePair<string, int> kv in work)
                    {
                        if (handles[kv.Key] == IntPtr.Zero) continue;
                        if (!SetVCPFeature(handles[kv.Key], 0x10, (uint)kv.Value))
                            Log.Write("DDC: échec luminosité " + kv.Key);
                    }
                }
            }
        }

        static readonly object ddc = new object();   // un seul accès DDC à la fois

        // Relit les écrans tout de suite (handles neufs), sans journaliser
        public static void RefreshNow()
        {
            lock (ddc) DoRefresh(true);
            Action u = Updated; if (u != null) u();
        }

        static IntPtr Handle(string gdi)
        {
            lock (lk) { Mon m; return gdi != null && mons.TryGetValue(gdi, out m) ? m.Phys : IntPtr.Zero; }
        }

        // État d'alimentation MCCS (VCP D6) : 1 = allumé, 2/3/4 = veille, 5 = éteint, -1 = pas de réponse
        public static int ReadPower(string gdi)
        {
            lock (ddc)
            {
                IntPtr h = Handle(gdi);
                if (h == IntPtr.Zero) return -1;
                uint type, cur, max;
                for (int i = 0; i < 3; i++)
                {
                    if (GetVCPFeatureAndVCPFeatureReply(h, 0xD6, out type, out cur, out max)) return (int)cur;
                    Thread.Sleep(80);
                }
                return -1;
            }
        }

        public static bool PowerOnNow(string gdi)
        {
            lock (ddc)
            {
                IntPtr h = Handle(gdi);
                return h != IntPtr.Zero && SetVCPFeature(h, 0xD6, 1);
            }
        }

        // Le remède qui marche quand un écran reste noir : veille DDC, rallumage, puis re-sélection de son entrée
        // (l'écran refait la détection du signal et renégocie la liaison HDMI/DP).
        public static bool PowerCycleAndReselect(string gdi)
        {
            lock (ddc)
            {
                IntPtr h = Handle(gdi);
                if (h == IntPtr.Zero) return false;
                uint type, input = 0, max;
                bool hasInput = GetVCPFeatureAndVCPFeatureReply(h, 0x60, out type, out input, out max);
                bool a = SetVCPFeature(h, 0xD6, 4);
                Thread.Sleep(3000);
                bool b = SetVCPFeature(h, 0xD6, 1);
                Thread.Sleep(2000);
                bool c = hasInput && SetVCPFeature(h, 0x60, input & 0xFF);
                Log.Write("DDC cycle " + gdi + " : veille=" + a + " rallumage=" + b + " entrée 0x" + (input & 0xFF).ToString("X2") + "=" + c);
                return b;
            }
        }

        static void DoRefresh() { DoRefresh(false); }

        static void DoRefresh(bool quiet)
        {
            Dictionary<string, Mon> found = new Dictionary<string, Mon>();
            List<IntPtr> hmons = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr h, IntPtr dc, ref RECT r, IntPtr d) { hmons.Add(h); return true; }, IntPtr.Zero);

            foreach (IntPtr h in hmons)
            {
                MONITORINFOEX mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                if (!GetMonitorInfo(h, ref mi)) continue;
                uint n;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(h, out n) || n == 0) continue;
                PHYSICAL_MONITOR[] phys = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(h, n, phys)) continue;

                Mon m = new Mon();
                m.Phys = phys[0].hPhysicalMonitor;
                uint type, cur = 0, max = 0;
                for (int attempt = 0; attempt < 3 && !m.Ok; attempt++)
                {
                    m.Ok = GetVCPFeatureAndVCPFeatureReply(m.Phys, 0x10, out type, out cur, out max) && max > 0;
                    if (!m.Ok) Thread.Sleep(60);
                }
                m.Cur = (int)cur; m.Max = (int)max;
                for (int i = 1; i < phys.Length; i++) DestroyPhysicalMonitor(phys[i].hPhysicalMonitor);
                found[mi.szDevice] = m;
            }

            lock (lk)
            {
                foreach (Mon old in mons.Values) DestroyPhysicalMonitor(old.Phys);
                mons.Clear();
                foreach (KeyValuePair<string, Mon> kv in found) mons[kv.Key] = kv.Value;
            }
            if (!quiet)
            foreach (KeyValuePair<string, Mon> kv in found)
                Log.Write("DDC " + kv.Key + " : " + (kv.Value.Ok ? kv.Value.Cur + "/" + kv.Value.Max : "indisponible"));
        }

        // Diagnostic : chaîne de capacités MCCS de chaque écran (codes VCP supportés)
        public static string DumpCapabilities()
        {
            System.Text.StringBuilder outp = new System.Text.StringBuilder();
            List<IntPtr> hmons = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr h, IntPtr dc, ref RECT r, IntPtr d) { hmons.Add(h); return true; }, IntPtr.Zero);
            foreach (IntPtr h in hmons)
            {
                MONITORINFOEX mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                GetMonitorInfo(h, ref mi);
                uint n;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(h, out n) || n == 0) continue;
                PHYSICAL_MONITOR[] phys = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(h, n, phys)) continue;
                uint len;
                string caps = "(indisponible)";
                if (GetCapabilitiesStringLength(phys[0].hPhysicalMonitor, out len) && len > 0)
                {
                    System.Text.StringBuilder sb = new System.Text.StringBuilder((int)len);
                    if (CapabilitiesRequestAndCapabilitiesReply(phys[0].hPhysicalMonitor, sb, len)) caps = sb.ToString();
                }
                outp.AppendLine(mi.szDevice + " : " + caps);
                uint type, cur, max;
                foreach (byte code in new byte[] { 0x14, 0xDC, 0xD6 })
                    if (GetVCPFeatureAndVCPFeatureReply(phys[0].hPhysicalMonitor, code, out type, out cur, out max))
                        outp.AppendLine("   VCP " + code.ToString("X2") + " = " + cur + " (max " + max + ")");
                foreach (PHYSICAL_MONITOR pm in phys) DestroyPhysicalMonitor(pm.hPhysicalMonitor);
            }
            return outp.ToString();
        }

        [DllImport("dxva2.dll")]
        static extern bool GetCapabilitiesStringLength(IntPtr h, out uint len);
        [DllImport("dxva2.dll")]
        static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr h, [MarshalAs(UnmanagedType.LPStr)] System.Text.StringBuilder caps, uint len);

        delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rc, IntPtr data);

        [DllImport("user32.dll")]
        static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);
        [DllImport("dxva2.dll")]
        static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
        [DllImport("dxva2.dll", CharSet = CharSet.Unicode)]
        static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")]
        static extern bool DestroyPhysicalMonitor(IntPtr h);
        [DllImport("dxva2.dll")]
        static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, out uint type, out uint current, out uint max);
        [DllImport("dxva2.dll")]
        static extern bool SetVCPFeature(IntPtr h, byte code, uint value);
    }
}
