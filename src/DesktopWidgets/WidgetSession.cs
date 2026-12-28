using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using DesktopWidgets.Api;
using DesktopWidgets.Core;
using DesktopWidgets.Desktop;
using DesktopWidgets.Services;
using DesktopWidgets.UI;

namespace DesktopWidgets
{
    internal sealed class WidgetSession : IDisposable
    {
        private readonly WidgetManager owner;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private CancellationTokenSource refresh;
        private IWidget widget;
        private WidgetFrame frame;
        private DesktopSurface surface;
        private bool initializing, disposed, transparent, pendingRefresh = true;
        private Native.Point pointer;
        private Bounds original;
        private Edges edges;
        private bool dragging;

        internal PluginEntry Plugin { get; }
        internal string Id { get; }
        internal RefreshPolicy Policy { get; }
        internal bool Refreshing => refresh != null;
        internal Bounds? Area => surface?.Area;
        internal string Mode => surface == null ? "準備中" : surface.Mode +
            (surface.FallbackReason == null ? "" : "（" + surface.FallbackReason + "）");
        internal bool Active => !disposed && frame != null;
        private Placement Item => owner.Layout.Find(Id);

        internal FrameworkElement CreateEditor()
        {
            if (!Active || !(widget is IWidgetSettings settings)) return null;
            try
            {
                var view = settings.CreateSettingsView();
                if (view != null && view.Parent == null) return view;
                throw new InvalidOperationException();
            }
            catch (Exception ex)
            {
                owner.Log.Write("settings-view " + Plugin.Info.Id, ex);
                return Ui.Note("ウィジェットの設定画面を表示できません。");
            }
        }

        internal WidgetSession(WidgetManager manager, PluginEntry entry, string id)
        {
            owner = manager;
            Plugin = entry;
            Id = id;
            Policy = new RefreshPolicy(entry.Info.RefreshSeconds);
        }

        internal async Task StartAsync()
        {
            initializing = true;
            try
            {
                widget = owner.Factory.Create(Plugin, owner.Preferences);
                if (widget.Id != Plugin.Info.Id || string.IsNullOrWhiteSpace(widget.Name))
                    throw new InvalidOperationException("マニフェストと実装が一致しません。");
                var context = new WidgetContext(Item, lifetime.Token, owner.Cache, owner.Network,
                    () => Item, settings => owner.SetSettings(Id, settings));
                await widget.InitializeAsync(context);
                if (disposed) return;
                var view = widget.CreateView();
                if (view == null || view.Parent != null) throw new InvalidOperationException("表示内容が不正です。");
                frame = new WidgetFrame(view);
                frame.DragBegan += Begin;
                frame.Dragging += Move;
                frame.DragEnded += End;
                frame.Edit += action => owner.Command(Id, action);
                Apply(false);
            }
            catch (Exception ex) { if (!disposed) owner.Failed(this, ex); }
            finally
            {
                initializing = false;
                if (disposed) FinalizeWidget();
            }
            if (Active && !owner.Hidden) await RefreshAsync();
        }

        internal void Apply(bool reconnect)
        {
            if (!Active) return;
            dragging = false;
            if (reconnect) CloseSurface();
            if (owner.Hidden)
            {
                surface?.SetVisible(false);
                PauseRefresh();
                return;
            }
            var item = Item;
            var look = owner.Layout.Look.Resolve(item.Look);
            var area = item.Position.Restore(owner.Displays);
            transparent = !owner.Editing && look.Transparency == 100;
            if (transparent) PauseRefresh();
            var through = !owner.Editing && (item.ClickThrough || transparent);
            if (surface != null && !surface.Alive) CloseSurface();
            frame.Apply(look, item, owner.Editing, surface == null);
            if (surface == null)
            {
                surface = new DesktopSurface(frame, area, !owner.Preferences.BottomOnly, through);
                surface.Lost += owner.RequestReconnect;
                if (surface.FallbackReason != null) owner.RetryShell();
            }
            else
            {
                surface.SetClickThrough(through);
                if (!surface.At(area)) surface.Place(area);
                if (!surface.Visible) surface.SetVisible(true);
            }
            Scale(area);
        }

        internal bool Disconnected(IntPtr view) =>
            surface == null || surface.NeedsReconnect(owner.Preferences.BottomOnly ? IntPtr.Zero : view);

        private void Scale(Bounds area)
        {
            // A child HWND may inherit the DPI of a desktop spanning more than one monitor.
            var source = PresentationSource.FromVisual(frame);
            if (source?.CompositionTarget == null) return;
            var actual = source.CompositionTarget.TransformToDevice.M11;
            double factor = LayoutMath.Nearest(area, owner.Displays).Scale / actual;
            if (Math.Abs(frame.LayoutTransform.Value.M11 - factor) < .001) return;
            frame.LayoutTransform = Math.Abs(factor - 1) < .001
                ? System.Windows.Media.Transform.Identity : new System.Windows.Media.ScaleTransform(factor, factor);
        }

        private void Begin(Edges corner)
        {
            if (!owner.Editing || Item.Locked || !Native.GetCursorPos(out pointer)) return;
            original = surface.Area;
            edges = corner;
            dragging = true;
        }

        private void Move()
        {
            if (!dragging || !Native.GetCursorPos(out var point)) return;
            bool moving = edges == Edges.Move;
            var display = LayoutMath.Nearest(moving ? new Bounds(point.X, point.Y, 1, 1) : original, owner.Displays);
            var start = original;
            if (moving)
            {
                int width = Math.Min(display.Work.Width, display.Px(Item.Position.Width));
                int height = Math.Min(display.Work.Height, display.Px(Item.Position.Height));
                start = new Bounds(pointer.X - (int)((pointer.X - original.X) * (double)width / original.Width),
                    pointer.Y - (int)((pointer.Y - original.Y) * (double)height / original.Height), width, height);
            }
            bool free = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            var rect = LayoutMath.Drag(start, edges, point.X - pointer.X, point.Y - pointer.Y, display,
                owner.Neighbors(Id), free ? 0 : owner.Layout.Grid, !free && owner.Layout.Align);
            try
            {
                surface.Place(moving ? rect : rect.ClipResize(display.Work));
                Scale(rect);
            }
            catch (System.ComponentModel.Win32Exception) { dragging = false; owner.RequestReconnect(); }
        }

        private void End(bool canceled)
        {
            if (!dragging) return;
            dragging = false;
            if (canceled || !surface.Alive) { owner.RequestReconnect(); return; }
            if (surface.Area.Equals(original)) return;
            var area = surface.Area;
            var position = Position.Save(area, LayoutMath.Nearest(area, owner.Displays));
            owner.Change(layout => layout.Find(Id).Position = position);
        }

        internal DateTime? Due(bool battery)
        {
            if (!Active || initializing || Refreshing || owner.Hidden || transparent) return null;
            return pendingRefresh ? DateTime.MinValue : Policy.Due(battery);
        }

        internal async Task RefreshAsync()
        {
            if (!Active || Refreshing || initializing || owner.Hidden || transparent) return;
            pendingRefresh = false;
            refresh = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            try
            {
                await widget.RefreshAsync(refresh.Token);
                if (!refresh.IsCancellationRequested) Policy.Finish(DateTime.UtcNow, true);
            }
            catch (Exception ex)
            {
                if (!refresh.IsCancellationRequested)
                {
                    Policy.Finish(DateTime.UtcNow, false);
                    owner.Log.Write("refresh " + Plugin.Info.Id, ex);
                }
            }
            finally
            {
                refresh.Dispose();
                refresh = null;
                if (disposed) FinalizeWidget();
                else owner.Schedule();
            }
        }

        private void PauseRefresh()
        {
            if (refresh == null) return;
            pendingRefresh = true;
            Cancel(refresh);
        }

        private void Cancel(CancellationTokenSource source)
        {
            try { source.Cancel(); }
            catch (AggregateException ex) { owner.Log.Write("cancel " + Plugin.Info.Id, ex); }
        }

        private void CloseSurface()
        {
            if (surface == null) return;
            surface.Lost -= owner.RequestReconnect;
            surface.Dispose();
            surface = null;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            dragging = false;
            Cancel(lifetime);
            CloseSurface();
            if (!initializing && !Refreshing) FinalizeWidget();
        }

        private void FinalizeWidget()
        {
            try { widget?.Dispose(); }
            catch (Exception ex) { owner.Log.Write("dispose " + Plugin.Info.Id, ex); }
            widget = null;
            frame = null;
            lifetime.Dispose();
        }
    }
}
