using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace EcransTray
{
    class DisplayTarget
    {
        public LUID AdapterId;
        public uint TargetId;
        public string Name;
        public string Gdi;      // \.\DISPLAYx, sert à retrouver l'écran pour la luminosité
        public bool HdrSupported;
        public bool HdrEnabled;
        public bool UsesNewApi;
        public int CurrentHz;
        public int Width, Height;   // fréquence actuelle
        public int MaxHz;       // fréquence max proposée à la résolution max de l'écran
        public List<int> Rates = new List<int>();   // fréquences proposées à la résolution actuelle
    }

    static class Displays
    {
        static DISPLAYCONFIG_DEVICE_INFO_HEADER Header(int type, int size, LUID adapter, uint id)
        {
            DISPLAYCONFIG_DEVICE_INFO_HEADER h = new DISPLAYCONFIG_DEVICE_INFO_HEADER();
            h.type = type; h.size = size; h.adapterId = adapter; h.id = id;
            return h;
        }

        public static List<DisplayTarget> GetActive()
        {
            List<DisplayTarget> result = new List<DisplayTarget>();
            uint nPaths, nModes;
            if (Native.GetDisplayConfigBufferSizes(Native.QDC_ONLY_ACTIVE_PATHS, out nPaths, out nModes) != 0) return result;

            int pathSize = Marshal.SizeOf(typeof(DISPLAYCONFIG_PATH_INFO));
            IntPtr paths = Marshal.AllocHGlobal((int)(nPaths * pathSize));
            IntPtr modes = Marshal.AllocHGlobal((int)(nModes * 64));
            try
            {
                if (Native.QueryDisplayConfig(Native.QDC_ONLY_ACTIVE_PATHS, ref nPaths, paths, ref nModes, modes, IntPtr.Zero) != 0)
                    return result;

                for (int i = 0; i < nPaths; i++)
                {
                    DISPLAYCONFIG_PATH_INFO p = (DISPLAYCONFIG_PATH_INFO)Marshal.PtrToStructure(
                        new IntPtr(paths.ToInt64() + i * pathSize), typeof(DISPLAYCONFIG_PATH_INFO));
                    DisplayTarget t = new DisplayTarget();
                    t.AdapterId = p.targetInfo.adapterId;
                    t.TargetId = p.targetInfo.id;

                    DISPLAYCONFIG_TARGET_DEVICE_NAME dn = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    dn.header = Header(Native.GET_TARGET_NAME, Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME)), t.AdapterId, t.TargetId);
                    if (Native.DisplayConfigGetDeviceInfo(ref dn) == 0 && !string.IsNullOrEmpty(dn.monitorFriendlyDeviceName))
                        t.Name = dn.monitorFriendlyDeviceName;
                    else
                        t.Name = "Écran " + (i + 1);

                    DISPLAYCONFIG_SOURCE_DEVICE_NAME sn = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                    sn.header = Header(Native.GET_SOURCE_NAME, Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME)), p.sourceInfo.adapterId, p.sourceInfo.id);
                    if (Native.DisplayConfigGetDeviceInfo(ref sn) == 0) t.Gdi = sn.viewGdiDeviceName;

                    ReadHdr(t);
                    ReadRefresh(t);
                    result.Add(t);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(paths);
                Marshal.FreeHGlobal(modes);
            }
            return result;
        }

        static void ReadRefresh(DisplayTarget t)
        {
            if (t.Gdi == null) return;
            DEVMODE dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (Native.EnumDisplaySettings(t.Gdi, -1, ref dm)) { t.CurrentHz = dm.dmDisplayFrequency; t.Width = dm.dmPelsWidth; t.Height = dm.dmPelsHeight; }
            long bestPixels = 0;
            int best = 0;
            for (int i = 0; Native.EnumDisplaySettings(t.Gdi, i, ref dm); i++)
            {
                long px = (long)dm.dmPelsWidth * dm.dmPelsHeight;
                if (px > bestPixels) { bestPixels = px; best = 0; }
                if (px == bestPixels && dm.dmDisplayFrequency > best) best = dm.dmDisplayFrequency;
            }
            // la résolution max peut être une 4K "virtuelle" limitée à 60 Hz : on prend aussi la résolution actuelle
            DEVMODE cur = new DEVMODE();
            cur.dmSize = dm.dmSize;
            int bestCur = 0;
            if (Native.EnumDisplaySettings(t.Gdi, -1, ref cur))
                for (int i = 0; Native.EnumDisplaySettings(t.Gdi, i, ref dm); i++)
                    if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmDisplayFrequency > bestCur)
                        bestCur = dm.dmDisplayFrequency;
            t.MaxHz = Math.Max(best, bestCur);
            if (Native.EnumDisplaySettings(t.Gdi, -1, ref cur))
                for (int i = 0; Native.EnumDisplaySettings(t.Gdi, i, ref dm); i++)
                    if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmBitsPerPel == cur.dmBitsPerPel
                        && !t.Rates.Contains(dm.dmDisplayFrequency))
                        t.Rates.Add(dm.dmDisplayFrequency);
            t.Rates.Sort();
        }

        static void ReadHdr(DisplayTarget t)
        {
            // Windows 11 24H2+ : API qui distingue HDR et "couleur avancée"
            DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 c2 = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2();
            c2.header = Header(Native.GET_ADVANCED_COLOR_INFO_2, Marshal.SizeOf(typeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2)), t.AdapterId, t.TargetId);
            if (Native.DisplayConfigGetDeviceInfo(ref c2) == 0)
            {
                t.UsesNewApi = true;
                t.HdrSupported = (c2.value & (1u << 4)) != 0;   // highDynamicRangeSupported
                t.HdrEnabled = (c2.value & (1u << 5)) != 0;     // highDynamicRangeUserEnabled
                return;
            }

            DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO c = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
            c.header = Header(Native.GET_ADVANCED_COLOR_INFO, Marshal.SizeOf(typeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO)), t.AdapterId, t.TargetId);
            if (Native.DisplayConfigGetDeviceInfo(ref c) == 0)
            {
                t.HdrSupported = (c.value & 1u) != 0;
                t.HdrEnabled = (c.value & 2u) != 0;
            }
        }

        public static bool SetHdr(DisplayTarget t, bool enable)
        {
            DISPLAYCONFIG_SET_STATE s = new DISPLAYCONFIG_SET_STATE();
            s.value = enable ? 1u : 0u;
            int type = t.UsesNewApi ? Native.SET_HDR_STATE : Native.SET_ADVANCED_COLOR_STATE;
            s.header = Header(type, Marshal.SizeOf(typeof(DISPLAYCONFIG_SET_STATE)), t.AdapterId, t.TargetId);
            int r = Native.DisplayConfigSetDeviceInfo(ref s);
            if (r != 0 && t.UsesNewApi)
            {
                s.header.type = Native.SET_ADVANCED_COLOR_STATE;
                r = Native.DisplayConfigSetDeviceInfo(ref s);
            }
            Log.Write("HDR " + t.Name + " -> " + enable + " (code " + r + ")");
            return r == 0;
        }

        // Change la fréquence de l'écran (même résolution). Renvoie le code DISP_CHANGE (0 = OK).
        public static int SetRefresh(string gdi, int hz)
        {
            DEVMODE dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (!Native.EnumDisplaySettings(gdi, -1, ref dm)) return -99;
            dm.dmDisplayFrequency = hz;
            dm.dmFields = 0x400000 | 0x80000 | 0x100000;   // DM_DISPLAYFREQUENCY | DM_PELSWIDTH | DM_PELSHEIGHT
            int r = Native.ChangeDisplaySettingsEx(gdi, ref dm, IntPtr.Zero, 1 /*CDS_UPDATEREGISTRY*/, IntPtr.Zero);
            Log.Write("Fréquence " + gdi + " -> " + hz + " Hz (code " + r + ")");
            return r;
        }

        // Réapplique le mode actuel en forçant un vrai changement (CDS_RESET)
        public static int ResetMode(string gdi)
        {
            DEVMODE dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (!Native.EnumDisplaySettings(gdi, -1, ref dm)) return -99;
            dm.dmFields = 0x400000 | 0x80000 | 0x100000 | 0x40000;
            int r = Native.ChangeDisplaySettingsEx(gdi, ref dm, IntPtr.Zero, 0x40000000, IntPtr.Zero);
            Log.Write("Reset du mode " + gdi + " (code " + r + ")");
            return r;
        }

        public static int ActiveCount()
        {
            return GetActive().Count;
        }
    }
}
