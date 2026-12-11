using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace LeigodGuardian
{
    internal static class Native
    {
        internal const uint QueryLimitedInformation = 0x1000;
        internal delegate bool EnumProc(IntPtr handle, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left, Top, Right, Bottom;
            internal Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }

        [DllImport("user32", SetLastError = true)] internal static extern bool PostMessage(IntPtr window, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32")] internal static extern bool EnumWindows(EnumProc visit, IntPtr data);
        [DllImport("user32")] internal static extern bool EnumChildWindows(IntPtr parent, EnumProc visit, IntPtr data);
        [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32")] internal static extern bool IsIconic(IntPtr window);
        [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] internal static extern IntPtr GetAncestor(IntPtr window, uint flag);
        [DllImport("user32")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32")] internal static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32")] internal static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder title, int limit);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int limit);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        [DllImport("kernel32")] static extern IntPtr OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int capacity);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32")] static extern bool OpenProcessToken(IntPtr process, uint flags, out IntPtr token);
        [DllImport("advapi32")] static extern bool GetTokenInformation(IntPtr token, int type, out int value, int capacity, out int used);
        [DllImport("user32")] internal static extern uint GetDpiForWindow(IntPtr window);

        internal static string Title(IntPtr handle)
        {
            var title = new StringBuilder(256);
            GetWindowText(handle, title, title.Capacity);
            return title.ToString();
        }

        internal static string ClassName(IntPtr handle)
        {
            var name = new StringBuilder(256);
            GetClassName(handle, name, name.Capacity);
            return name.ToString();
        }

        internal static int Pid(IntPtr handle)
        {
            int pid;
            GetWindowThreadProcessId(handle, out pid);
            return pid;
        }

        internal static bool Cloaked(IntPtr handle)
        {
            int flag;
            return DwmGetWindowAttribute(handle, 14, out flag, sizeof(int)) == 0 && flag != 0;
        }

        internal static Rectangle ClientBounds(IntPtr handle)
        {
            Rect rect;
            Point point = Point.Empty;
            if (!GetClientRect(handle, out rect) || !ClientToScreen(handle, ref point)) return Rectangle.Empty;
            return new Rectangle(point, new Size(rect.Right, rect.Bottom));
        }

        internal static string ImagePath(int pid)
        {
            IntPtr process = OpenProcess(QueryLimitedInformation, false, pid);
            if (process == IntPtr.Zero) return "";
            try
            {
                var path = new StringBuilder(32768);
                int capacity = path.Capacity;
                return QueryFullProcessImageName(process, 0, path, ref capacity) ? path.ToString() : "";
            }
            finally { CloseHandle(process); }
        }

        internal static bool? Elevated(int pid)
        {
            IntPtr process = OpenProcess(QueryLimitedInformation, false, pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                IntPtr token;
                if (!OpenProcessToken(process, 8, out token)) return null;
                try
                {
                    int value, used;
                    return GetTokenInformation(token, 20, out value, sizeof(int), out used) ? (bool?)(value != 0) : null;
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(process); }
        }
    }
}