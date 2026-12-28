using System;
using System.Runtime.InteropServices;

namespace DesktopWidgets.Desktop
{
    internal static partial class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct PowerStatus
        {
            public byte Line, BatteryFlag, Percent, SystemFlag;
            public int Remaining, Full;
        }
        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
        internal static bool OnBattery => GetSystemPowerStatus(out var status) &&
            (status.Line == 0 || status.SystemFlag == 1);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        internal static int OpenMessage => RegisterWindowMessage("DesktopWidgets.Show.49383A93-B15F-4D34-8F8E");
        internal static void OpenExisting() => PostMessage(new IntPtr(0xffff), OpenMessage, IntPtr.Zero, IntPtr.Zero);
    }
}
