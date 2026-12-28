using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopWidgets.Core;

namespace DesktopWidgets.Desktop
{
    // A sibling of Explorer's icon list, never a child of the wallpaper behind that list.
    // Create it as a child up front. Reparenting a live WPF window can reset DPI awareness.
    internal sealed class DesktopSurface : IDisposable
    {
        private HwndSource source;
        private IntPtr parent;
        private bool disposing;
        internal string FallbackReason { get; private set; }
        internal IntPtr Handle => source == null || source.IsDisposed ? IntPtr.Zero : source.Handle;
        internal bool Attached => parent != IntPtr.Zero;
        internal string Mode => Attached ? "デスクトップ" : "最背面";
        internal bool Alive => Handle != IntPtr.Zero && Native.IsWindow(Handle);
        internal bool Visible => Alive && Native.IsWindowVisible(Handle) && !Native.IsIconic(Handle);
        internal bool At(Bounds expected) => Area.Equals(expected) &&
            Native.GetWindowRect(Handle, out var actual) && actual.Bounds.Equals(expected);
        internal Bounds Area { get; private set; }
        internal event Action Lost;

        internal DesktopSurface(FrameworkElement content, Bounds area, bool preferDesktop, bool passThrough)
        {
            if (preferDesktop)
            {
                parent = Native.DesktopView();
                if (parent == IntPtr.Zero) FallbackReason = "デスクトップを検出できません";
            }
            try { Create(content, area, passThrough); }
            catch (Exception ex) when (Attached && (ex is Win32Exception ||
                ex is InvalidOperationException || ex is ArgumentException || ex is COMException))
            {
                FallbackReason = ex.GetType().Name + " (0x" + ex.HResult.ToString("X8") + ")";
                Release();
                parent = IntPtr.Zero;
                Create(content, area, passThrough);
            }
        }

        private void Create(FrameworkElement content, Bounds area, bool passThrough)
        {
            var options = new HwndSourceParameters("Desktop Widgets", area.Width, area.Height)
            {
                ParentWindow = parent,
                WindowStyle = Attached ? Native.Child | 0x04000000 : Native.Popup, // WS_CLIPSIBLINGS
                ExtendedWindowStyle = Native.ToolWindow | Native.NoActivate | (passThrough ? Native.Transparent : 0),
                UsesPerPixelTransparency = true,
                PositionX = area.X, PositionY = area.Y
            };
            source = new HwndSource(options);
            try
            {
                if (Attached && Native.GetParent(Handle) != parent)
                    throw new InvalidOperationException("Explorer に接続できません");
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
                source.SizeToContent = SizeToContent.Manual;
                source.AddHook(Hook);
                source.RootVisual = content;
                Place(area, true);
                source.Disposed += OnDisposed;
            }
            catch { Release(); throw; }
        }

        internal void Place(Bounds rect, bool show = false)
        {
            if (!Alive) return;
            var location = new Native.Point(rect.X, rect.Y);
            if (Attached && !Native.ScreenToClient(parent, ref location))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            uint flags = Native.NoFocus | (show ? Native.Show : Native.NoZOrder);
            if (!Native.SetWindowPos(Handle, Attached ? IntPtr.Zero : Native.Bottom,
                location.X, location.Y, rect.Width, rect.Height, flags))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Area = rect;
        }

        internal void SetVisible(bool visible)
        {
            if (!Alive) return;
            if (visible)
            {
                if (Native.IsIconic(Handle)) Native.ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE
                Place(Area, true);
            }
            else Native.ShowWindow(Handle, 0);
        }

        internal void SetClickThrough(bool enabled)
        {
            if (!Alive) return;
            long before = Native.GetWindowLongPtr(Handle, Native.ExStyle).ToInt64();
            long after = enabled ? before | Native.Transparent : before & ~Native.Transparent;
            if (after == before) return;
            Native.SetWindowLongPtr(Handle, Native.ExStyle, new IntPtr(after));
            if (Native.GetWindowLongPtr(Handle, Native.ExStyle).ToInt64() != after)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                Native.NoFocus | Native.NoZOrder | Native.Frame | 3);
        }

        internal bool NeedsReconnect(IntPtr view) =>
            !Alive || parent != view || (Attached && Native.GetParent(Handle) != parent);

        internal bool HitCenter()
        {
            if (!Visible || !Native.GetWindowRect(Handle, out Native.Rect rect)) return false;
            return Native.WindowFromPoint(new Native.Point((rect.Left + rect.Right) / 2,
                (rect.Top + rect.Bottom) / 2)) == Handle;
        }

        private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x21) { handled = true; return new IntPtr(3); } // MA_NOACTIVATE
            return IntPtr.Zero;
        }

        private void OnDisposed(object sender, EventArgs args)
        {
            if (!disposing) Lost?.Invoke();
        }

        private void Release()
        {
            if (source == null) return;
            source.Disposed -= OnDisposed;
            if (!source.IsDisposed)
            {
                source.RemoveHook(Hook);
                source.RootVisual = null;
                source.Dispose();
            }
            source = null;
        }

        public void Dispose()
        {
            disposing = true;
            Release();
        }
    }
}
