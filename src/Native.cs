using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Lumen
{
    static class Native
    {
        public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public int Flags; }

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint f, UIntPtr e);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        [StructLayout(LayoutKind.Sequential)] struct MEM { public int cb, faults; public UIntPtr peakWs, ws, a, b, c, d, pagefile, peakPagefile, priv, privWs; public ulong shared; }
        [DllImport("psapi.dll")] static extern bool GetProcessMemoryInfo(IntPtr h, ref MEM m, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        /// Стільки ж, скільки показує Диспетчер завдань
        public static long Memory(int pid)
        {
            var h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                var m = new MEM(); m.cb = Marshal.SizeOf(m);
                if (GetProcessMemoryInfo(h, ref m, m.cb)) return (long)m.privWs;
                m.cb = m.cb - 16; return GetProcessMemoryInfo(h, ref m, m.cb) ? (long)m.priv : 0;
            }
            finally { CloseHandle(h); }
        }

        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
        /// Час процесора в мілісекундах
        public static double Cpu(int pid)
        {
            var h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return 0;
            try { return GetProcessTimes(h, out _, out _, out var k, out var u) ? (k + u) / 10000.0 : 0; } finally { CloseHandle(h); }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern string SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token);
        public static string DownloadsFolder() { try { return SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero); } catch (Exception) { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); } }

        public const uint NOSIZE = 1, NOMOVE = 2, NOZORDER = 4, NOACTIVATE = 16, FRAMECHANGED = 32;

        public static void Dwm(IntPtr h, int attr, int v) { try { DwmSetWindowAttribute(h, attr, ref v, 4); } catch (Exception) { } }

        // Чи затиснута головна кнопка миші (з урахуванням лівшів)
        public static bool MainButtonDown => (GetAsyncKeyState(GetSystemMetrics(23) != 0 ? 2 : 1) & 0x8000) != 0;
        public static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    }
}
