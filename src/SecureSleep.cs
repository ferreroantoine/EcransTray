using System;
using System.Windows.Forms;

namespace EcransTray
{
    // Veille sécurisée : éteint les écrans et avale toute entrée souris/clavier
    // tant que la touche de déverrouillage n'a pas été tapée N fois.
    class SecureSleep
    {
        readonly App app;
        IntPtr kbHook = IntPtr.Zero, mouseHook = IntPtr.Zero;
        Native.LowLevelProc kbProc, mouseProc;   // gardés en champ pour éviter le GC
        Timer guard;
        int presses;
        DateTime firstPress;
        bool unlockKeyDown;

        public bool Active { get; private set; }

        public SecureSleep(App app)
        {
            this.app = app;
            kbProc = KeyboardHook;
            mouseProc = MouseHook;
            guard = new Timer();
            guard.Interval = 1500;
            guard.Tick += delegate { if (Active && app.DisplayOn) app.MonitorsOff(); };
        }

        public void Start()
        {
            if (Active) return;
            IntPtr mod = Native.GetModuleHandle(null);
            kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, kbProc, mod, 0);
            mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouseProc, mod, 0);
            if (kbHook == IntPtr.Zero || mouseHook == IntPtr.Zero)
            {
                Log.Write("Impossible d'installer les hooks clavier/souris");
                Unhook();
                app.Notify("Veille sécurisée impossible", "Windows a refusé le blocage clavier/souris.");
                return;
            }
            Active = true;
            presses = 0;
            held.Clear();
            Log.Write("Veille sécurisée ON");
            // petite pause pour laisser le menu se fermer, puis extinction
            Timer t = new Timer();
            t.Interval = 700;
            t.Tick += delegate { t.Stop(); t.Dispose(); if (Active) { app.MonitorsOff(); guard.Start(); } };
            t.Start();
        }

        public void Stop(bool wake)
        {
            if (!Active) return;
            Active = false;
            guard.Stop();
            Unhook();
            Log.Write("Veille sécurisée OFF (réveil=" + wake + ")");
            if (wake) app.WakeScreens(false);
        }

        void Unhook()
        {
            if (kbHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(kbHook); kbHook = IntPtr.Zero; }
            if (mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
        }

        IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && Active) return (IntPtr)1;   // on avale tout : mouvements, clics, molette
            return Native.CallNextHookEx(mouseHook, nCode, wParam, lParam);
        }

        IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0 || !Active) return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);

            KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)System.Runtime.InteropServices.Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            int msg = wParam.ToInt32();
            bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
            bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
            Keys key = (Keys)k.vkCode;
            Settings s = app.Settings;

            if (s.UnlockKey == Keys.None)
            {
                // n'importe quelle touche : chaque nouvel appui compte (la répétition auto d'une touche tenue est ignorée)
                if (down && !held.Contains(k.vkCode)) { held.Add(k.vkCode); CountPress(s); }
                else if (up) held.Remove(k.vkCode);
            }
            else if (key == s.UnlockKey)
            {
                if (down && !unlockKeyDown) { unlockKeyDown = true; CountPress(s); }
                else if (up) unlockKeyDown = false;
            }
            else if (down)
            {
                presses = 0;   // n'importe quelle autre touche remet le compteur à zéro
            }
            return (IntPtr)1;   // touche avalée
        }

        readonly System.Collections.Generic.HashSet<uint> held = new System.Collections.Generic.HashSet<uint>();

        void CountPress(Settings s)
        {
            DateTime now = DateTime.Now;
            if (presses == 0 || (now - firstPress).TotalSeconds > s.UnlockWindowSeconds)
            {
                presses = 0;
                firstPress = now;
            }
            presses++;
            if (presses >= s.UnlockCount)
            {
                presses = 0;
                held.Clear();
                app.BeginInvokeSafe(delegate { Stop(true); });
            }
        }
    }
}
