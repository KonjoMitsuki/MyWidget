using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DesktopWidgets.Desktop
{
    internal enum TrayCommand { Settings = 1, Edit, Hide, Undo, Redo, Probe, Quit, Shell, Display, Power, Theme }

    internal sealed class Tray : IDisposable
    {
        private const int Callback = 0x8001, HotKey = 0x312;
        private readonly int taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        private readonly int open = Native.OpenMessage;
        private readonly HwndSource source;
        private readonly DispatcherTimer retry = new DispatcherTimer();
        private int attempts;
        private IconData data;
        private bool ownsIcon;
        private bool disposed;
        internal bool Registered { get; private set; }
        internal bool Editing { get; set; }
        internal bool Hidden { get; set; }
        internal bool CanUndo { get; set; }
        internal bool CanRedo { get; set; }
        internal event Action<TrayCommand> Invoked;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct IconData
        {
            public int Size;
            public IntPtr Window;
            public uint Id, Flags;
            public int Callback;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
            public uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
            public uint Timeout;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
            public uint InfoFlags;
            public Guid Guid;
            public IntPtr BalloonIcon;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIcon(uint message, ref IconData data);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(string path, int index, IntPtr large, out IntPtr small, uint count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadIcon(IntPtr module, IntPtr id);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string text);
        [DllImport("user32.dll")] private static extern int TrackPopupMenu(
            IntPtr menu, uint flags, int x, int y, int reserved, IntPtr owner, IntPtr rect);
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint mods, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);

        internal Tray()
        {
            // A hidden top-level window (not HWND_MESSAGE) receives Explorer restart and display broadcasts.
            source = new HwndSource(new HwndSourceParameters("Desktop Widgets · Tray", 1, 1)
            {
                WindowStyle = Native.Popup,
                ExtendedWindowStyle = Native.ToolWindow | Native.NoActivate
            });
            source.AddHook(Hook);
            using (var process = Process.GetCurrentProcess())
                ownsIcon = ExtractIconEx(process.MainModule.FileName, 0, IntPtr.Zero, out data.Icon, 1) == 1;
            if (!ownsIcon) data.Icon = LoadIcon(IntPtr.Zero, new IntPtr(32512));
            data.Size = Marshal.SizeOf(typeof(IconData));
            data.Window = source.Handle;
            data.Id = 1;
            data.Flags = 1 | 2 | 4;
            data.Callback = Callback;
            data.Tip = "Desktop Widgets";
            retry.Tick += (s, e) => Register();
            Register();
        }

        internal void Register()
        {
            retry.Stop();
            if (disposed) return;
            Registered = Shell_NotifyIcon(0, ref data) || Shell_NotifyIcon(1, ref data);
            if (Registered) attempts = 0;
            else if (attempts < 5)
            {
                retry.Interval = TimeSpan.FromSeconds(1 << attempts++);
                retry.Start();
            }
        }

        internal bool SetShortcuts(bool enabled)
        {
            UnregisterHotKey(data.Window, 1);
            UnregisterHotKey(data.Window, 2);
            if (!enabled) return true;
            const uint modifiers = 0x4003; // Ctrl + Alt, no repeat
            if (RegisterHotKey(data.Window, 1, modifiers, 'E') &&
                RegisterHotKey(data.Window, 2, modifiers, 'H')) return true;
            SetShortcuts(false);
            return false;
        }

        private void Post(TrayCommand command)
        {
            source.Dispatcher.BeginInvoke(new Action(() => { if (!disposed) Invoked?.Invoke(command); }));
        }

        private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == Callback)
            {
                int mouse = (int)(lParam.ToInt64() & 0xffff);
                if (mouse == 0x205 || mouse == 0x7b) Menu();
                else if (mouse == 0x202 || mouse == 0x400 || mouse == 0x401) Post(TrayCommand.Settings);
                handled = true;
            }
            else if (message == HotKey) Post(wParam.ToInt32() == 1 ? TrayCommand.Edit : TrayCommand.Hide);
            else if (message == open) Post(TrayCommand.Settings);
            else if (message == taskbarCreated) { attempts = 0; Register(); Post(TrayCommand.Shell); }
            else if (message == 0x7e || message == 0x2e0) Post(TrayCommand.Display);
            else if (message == 0x1a || message == 0x31a || message == 0x320) Post(TrayCommand.Theme);
            else if (message == 0x218) Post(TrayCommand.Power);
            return IntPtr.Zero;
        }

        private void Menu()
        {
            var menu = CreatePopupMenu();
            if (menu == IntPtr.Zero) return;
            try
            {
                Add(menu, TrayCommand.Settings, "設定を開く");
                AppendMenu(menu, 0x800, UIntPtr.Zero, null);
                Add(menu, TrayCommand.Edit, Editing ? "編集を終了" : "編集モード", Editing ? 8u : 0u);
                Add(menu, TrayCommand.Hide, Hidden ? "すべて表示" : "すべて非表示");
                Add(menu, TrayCommand.Undo, "元に戻す", CanUndo ? 0u : 1u);
                Add(menu, TrayCommand.Redo, "やり直す", CanRedo ? 0u : 1u);
                AppendMenu(menu, 0x800, UIntPtr.Zero, null);
                Add(menu, TrayCommand.Probe, "Win＋D の確認");
                Add(menu, TrayCommand.Quit, "終了");
                SetForegroundWindow(data.Window);
                Native.GetCursorPos(out var point);
                int id = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, data.Window, IntPtr.Zero);
                Native.PostMessage(data.Window, 0, IntPtr.Zero, IntPtr.Zero);
                if (id != 0) Post((TrayCommand)id);
            }
            finally { DestroyMenu(menu); }
        }

        private static void Add(IntPtr menu, TrayCommand id, string title, uint flags = 0) =>
            AppendMenu(menu, flags, new UIntPtr((uint)id), title);

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            retry.Stop();
            SetShortcuts(false);
            Shell_NotifyIcon(2, ref data);
            if (ownsIcon) DestroyIcon(data.Icon);
            source.RemoveHook(Hook);
            source.Dispose();
        }
    }
}
