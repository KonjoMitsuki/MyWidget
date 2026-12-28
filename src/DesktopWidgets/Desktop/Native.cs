using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DesktopWidgets.Core;

namespace DesktopWidgets.Desktop
{
    internal static partial class Native
    {
        internal const int ToolWindow = 0x80, NoActivate = 0x08000000, Transparent = 0x20;
        internal const int Child = 0x40000000, Popup = unchecked((int)0x80000000);
        internal const int ExStyle = -20;
        internal const uint NoFocus = 0x10, NoZOrder = 4, Show = 0x40, Frame = 0x20;
        internal static readonly IntPtr Bottom = new IntPtr(1);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point
        {
            public int X, Y;
            public Point(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left, Top, Right, Bottom;
            public Bounds Bounds => new Bounds(Left, Top, Right - Left, Bottom - Top);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Monitor, Work;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }

        private delegate bool EnumProc(IntPtr window, IntPtr state);
        private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr state);

        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] internal static extern IntPtr GetParent(IntPtr window);
        [DllImport("user32.dll")] internal static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool ScreenToClient(IntPtr parent, ref Point point);
        [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowPos(
            IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr state);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(
            IntPtr window, StringBuilder buffer, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(
            IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint id);
        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(
            IntPtr dc, IntPtr clip, MonitorProc callback, IntPtr state);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(
            IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(
            string adapter, uint index, ref DisplayDevice device, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(
            IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(
            IntPtr window, uint attribute, out int value, int size);

        internal static bool Cloaked(IntPtr window) =>
            DwmGetWindowAttribute(window, 14, out int value, 4) == 0 && value != 0;

        internal static string ClassName(IntPtr window)
        {
            var value = new StringBuilder(128);
            GetClassName(window, value, value.Capacity);
            return value.ToString();
        }

        // Look only in Explorer's desktop tree. Folder windows can also contain a DefView.
        internal static IntPtr DesktopView()
        {
            var shell = GetShellWindow();
            if (shell == IntPtr.Zero || GetWindowThreadProcessId(shell, out uint shellPid) == 0)
                return IntPtr.Zero;
            IntPtr result = IntPtr.Zero;
            EnumWindows((top, _) =>
            {
                var name = ClassName(top);
                if ((name != "Progman" && name != "WorkerW") ||
                    GetWindowThreadProcessId(top, out uint pid) == 0 || pid != shellPid)
                    return true;
                var view = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view == IntPtr.Zero || !IsWindowVisible(view) ||
                    GetWindowThreadProcessId(view, out pid) == 0 || pid != shellPid)
                    return true;
                result = view;
                return false;
            }, IntPtr.Zero);
            return result;
        }

        // DISPLAY1 and DISPLAY2 can be reassigned after docking. Never export the raw device path.
        private static string MonitorKey(string adapter)
        {
            var device = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
            if (!EnumDisplayDevices(adapter, 0, ref device, 1) || string.IsNullOrEmpty(device.Id)) return adapter;
            using (var sha = SHA256.Create())
                return "monitor-" + BitConverter.ToString(sha.ComputeHash(
                    Encoding.UTF8.GetBytes(device.Id.ToUpperInvariant()))).Replace("-", "");
        }

        internal static List<Display> Displays()
        {
            var result = new List<Display>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, dc, rect, state) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                if (GetMonitorInfo(monitor, ref info) && info.Work.Right > info.Work.Left &&
                    info.Work.Bottom > info.Work.Top)
                {
                    double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out uint _) == 0 && dpi > 0
                        ? dpi / 96.0 : 1;
                    result.Add(new Display(MonitorKey(info.Device), info.Work.Bounds, scale,
                        (info.Flags & 1) != 0, info.Device));
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }
    }
}
