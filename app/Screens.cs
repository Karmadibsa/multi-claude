// Les écrans : lequel porte l'îlot, sa définition (DPI) et la liste des programmes qui le masquent.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MultiClaude
{
    // Un écran tel que Windows le décrit, en pixels réels.
    struct Display
    {
        public IntPtr Handle;
        public Native.RECT Bounds, Work;
        public int Dpi;
        public bool Primary;

        public double Scale { get { return Dpi / 96.0; } }
        public int Width { get { return Bounds.Right - Bounds.Left; } }
        // Le milieu de l'écran, où se pose le milieu de l'îlot.
        public int Middle { get { return Bounds.Left + Width / 2; } }
    }

    static class Screens
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int cbSize; public Native.RECT rcMonitor, rcWork; public int dwFlags; }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.POINT point, int flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        // « main » : l'écran principal ; « mouse » : celui du pointeur ; « window » : celui de la fenêtre active.
        public static readonly string[] Modes = { "main", "mouse", "window" };

        public static Display Home()
        {
            var one = Of(MonitorFromPoint(new Native.POINT(), 1));
            if (one.Handle != IntPtr.Zero) return one;
            // Aucun écran lisible (session verrouillée, veille) : un écran de secours, jamais hors champ.
            var rect = new Native.RECT { Right = 1920, Bottom = 1080 };
            return new Display { Handle = IntPtr.Zero, Bounds = rect, Work = rect, Dpi = 96, Primary = true };
        }

        // Handle nul si l'écran n'existe plus (débranché).
        public static Display Of(IntPtr monitor)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return new Display();
            return new Display { Handle = monitor, Bounds = info.rcMonitor, Work = info.rcWork, Dpi = Dpi(monitor), Primary = (info.dwFlags & 1) != 0 };
        }

        // L'écran qui contient ce point en pixels (le plus proche sinon).
        public static Display At(int x, int y)
        {
            var one = Of(MonitorFromPoint(new Native.POINT { X = x, Y = y }, 2));
            return one.Handle != IntPtr.Zero ? one : Home();
        }

        public static IntPtr MonitorOf(IntPtr window) { return window == IntPtr.Zero ? IntPtr.Zero : MonitorFromWindow(window, 2); }

        static int Dpi(IntPtr monitor)
        {
            try
            {
                uint x, y;
                if (GetDpiForMonitor(monitor, 0, out x, out y) == 0 && x >= 96 && x <= 960) return (int)x;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }  // Windows 7 : un seul réglage pour tous les écrans
            using (var screen = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return (int)Math.Round(screen.DpiX);
        }

        // L'écran qui doit porter l'îlot. current : celui où il est déjà, gardé tant que rien ne dit d'en changer.
        public static Display Choose(string mode, IntPtr current, int self)
        {
            Display picked = new Display();
            if (mode == "mouse")
            {
                Native.POINT point;
                if (Native.GetCursorPos(out point)) picked = Of(MonitorFromPoint(point, 2));
            }
            else if (mode == "window")
            {
                var window = Native.GetForegroundWindow();
                int pid;
                Native.GetWindowThreadProcessId(window, out pid);
                // Nos menus et les surfaces de Windows ne disent rien de l'écran de travail.
                picked = pid == self || FullScreen.IsShell(window) ? Of(current) : Of(MonitorOf(window));
                if (picked.Handle == IntPtr.Zero) picked = Of(current);
            }
            return picked.Handle != IntPtr.Zero ? picked : Home();
        }

        public static string Mode
        {
            get { var now = Settings.Screen; return Array.IndexOf(Modes, now) >= 0 ? now : Modes[0]; }
        }

        // Où poser une fenêtre de largeur « width » (pixels) pour qu'elle reste dans l'écran, centrée sur « middle » si possible.
        public static int Fit(int middle, int width, int left, int right)
        {
            int at = middle - width / 2;
            return Math.Max(left, Math.Min(right - width, at));
        }
    }

    // La liste des programmes qui masquent l'îlot dès qu'ils sont devant, en plus du plein écran.
    static class Hiders
    {
        // « vlc », « VLC.EXE » et « C:\\...\\vlc.exe » désignent le même programme.
        public static string Clean(string name)
        {
            if (name == null) return "";
            name = name.Trim().Trim('"');
            int slash = Math.Max(name.LastIndexOf('\\'), name.LastIndexOf('/'));
            if (slash >= 0) name = name.Substring(slash + 1);
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            return name.Trim().ToLowerInvariant();
        }

        public static List<string> Parse(string stored)
        {
            var list = new List<string>();
            foreach (var part in (stored ?? "").Split(';'))
            {
                var one = Clean(part);
                if (one != "" && !list.Contains(one)) list.Add(one);
            }
            return list;
        }

        public static string Join(IEnumerable<string> names) { return string.Join(";", names.ToArray()); }

        public static bool Has(string stored, string process)
        {
            var one = Clean(process);
            return one != "" && Parse(stored).Contains(one);
        }

        public static string With(string stored, string process)
        {
            var list = Parse(stored);
            var one = Clean(process);
            if (one != "" && !list.Contains(one)) list.Add(one);
            return Join(list);
        }

        public static string Without(string stored, string process)
        {
            var one = Clean(process);
            return Join(Parse(stored).Where(n => n != one));
        }

        // Le nom du programme d'une fenêtre, sans « .exe » ; vide s'il n'est pas lisible.
        public static string NameOf(int pid)
        {
            try
            {
                using (var process = Process.GetProcessById(pid)) return Clean(process.ProcessName);
            }
            catch (Exception error)
            {
                if (error is ArgumentException || error is InvalidOperationException || error is System.ComponentModel.Win32Exception) return "";
                throw;
            }
        }
    }
}
