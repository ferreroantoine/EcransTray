using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace EcransTray
{
    static class Log
    {
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EcransTray");

        public static void Write(string msg)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string file = Path.Combine(Dir, "log.txt");
                FileInfo fi = new FileInfo(file);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }

    static class InputSim
    {
        static int Size { get { return System.Runtime.InteropServices.Marshal.SizeOf(typeof(INPUT)); } }

        public static void NudgeMouse()
        {
            INPUT[] inp = new INPUT[2];
            inp[0].type = Native.INPUT_MOUSE; inp[0].u.mi.dx = 1; inp[0].u.mi.dwFlags = Native.MOUSEEVENTF_MOVE;
            inp[1].type = Native.INPUT_MOUSE; inp[1].u.mi.dx = -1; inp[1].u.mi.dwFlags = Native.MOUSEEVENTF_MOVE;
            Native.SendInput(2, inp, Size);
        }

        // Win + Ctrl + Maj + B : redémarre le pilote graphique
        public static void RestartGraphicsDriver()
        {
            ushort[] keys = { 0x5B /*LWin*/, 0xA2 /*LCtrl*/, 0xA0 /*LShift*/, 0x42 /*B*/ };
            INPUT[] inp = new INPUT[keys.Length * 2];
            for (int i = 0; i < keys.Length; i++)
            {
                inp[i].type = Native.INPUT_KEYBOARD; inp[i].u.ki.wVk = keys[i];
                int j = keys.Length * 2 - 1 - i;
                inp[j].type = Native.INPUT_KEYBOARD; inp[j].u.ki.wVk = keys[i]; inp[j].u.ki.dwFlags = Native.KEYEVENTF_KEYUP;
            }
            uint sent = Native.SendInput((uint)inp.Length, inp, Size);
            Log.Write("Redémarrage pilote graphique (SendInput " + sent + "/" + inp.Length + ")");
        }
    }
}
