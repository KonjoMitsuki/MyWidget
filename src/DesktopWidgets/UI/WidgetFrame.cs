using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DesktopWidgets.Core;

namespace DesktopWidgets.UI
{
    internal enum EditAction { Duplicate, Remove, Lock, PassThrough, Appearance, Undo, Redo, Finish }

    internal sealed class WidgetFrame : Grid
    {
        private readonly Border body;
        private readonly Grid overlay = new Grid();
        private Appearance lastLook;
        private bool wasDark, wasEditing, wasLocked, wasPassing;
        internal event Action<Edges> DragBegan;
        internal event Action Dragging;
        internal event Action<bool> DragEnded;
        internal event Action<EditAction> Edit;

        internal WidgetFrame(FrameworkElement view)
        {
            UseLayoutRounding = true;
            ClipToBounds = true;
            body = new Border { Margin = new Thickness(8), Child = view, ClipToBounds = true };
            Children.Add(body);
            Children.Add(overlay);
        }

        internal void Apply(Appearance look, Placement item, bool editing, bool enter)
        {
            bool dark = look.Theme == "System" && Theme.DarkSystem();
            if (enter || wasEditing != editing || dark != wasDark || !look.SameAs(lastLook))
                Theme.Apply(body, look, editing, enter);
            lastLook = look;
            wasDark = dark;
            if (!enter && wasEditing == editing && wasLocked == item.Locked && wasPassing == item.ClickThrough)
                return;
            wasEditing = editing;
            wasLocked = item.Locked;
            wasPassing = item.ClickThrough;
            overlay.Children.Clear();
            overlay.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            body.IsHitTestVisible = !editing;
            overlay.ContextMenu = null;
            if (!editing) return;

            var ink = Theme.Brush(item.Locked ? "#52627A" : "#056B66");
            var target = new Border
            {
                Margin = new Thickness(7), Background = Theme.Brush("#340E303E"),
                BorderThickness = new Thickness(2), BorderBrush = ink, CornerRadius = new CornerRadius(10)
            };
            overlay.Children.Add(target);
            if (!item.Locked)
            {
                var move = MakeThumb(Edges.Move, Cursors.SizeAll, Brushes.Transparent, Brushes.Transparent);
                move.Margin = new Thickness(7);
                overlay.Children.Add(move);
                foreach (var horizontal in new[] { Edges.Left, Edges.Right })
                    foreach (var vertical in new[] { Edges.Top, Edges.Bottom })
                    {
                        bool left = horizontal == Edges.Left, top = vertical == Edges.Top;
                        var handle = MakeThumb(horizontal | vertical,
                            left == top ? Cursors.SizeNWSE : Cursors.SizeNESW, Brushes.White, ink);
                        handle.Width = handle.Height = 18;
                        handle.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                        handle.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
                        overlay.Children.Add(handle);
                    }
            }

            overlay.Children.Add(new Border
            {
                IsHitTestVisible = false, Background = ink, CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 10, 6), VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12),
                Child = new TextBlock
                {
                    Text = item.Locked ? "配置をロック中\n右クリックで解除" : "ドラッグで移動\n右クリックで操作",
                    TextAlignment = TextAlignment.Center, FontSize = 12, FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White, FontFamily = new FontFamily("Yu Gothic UI")
                }
            });
            var menu = new ContextMenu();
            Add(menu, item.Locked ? "配置ロックを解除" : "配置をロック", EditAction.Lock);
            Add(menu, item.ClickThrough ? "クリック透過を解除" : "クリックを透過", EditAction.PassThrough);
            Add(menu, "外観を変更", EditAction.Appearance);
            Add(menu, "複製", EditAction.Duplicate);
            Add(menu, "削除", EditAction.Remove);
            menu.Items.Add(new Separator());
            Add(menu, "元に戻す", EditAction.Undo);
            Add(menu, "やり直す", EditAction.Redo);
            Add(menu, "編集を終了", EditAction.Finish);
            overlay.ContextMenu = menu;
        }

        private void Add(ContextMenu menu, string text, EditAction command)
        {
            var item = new MenuItem { Header = text };
            item.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => Edit?.Invoke(command)));
            menu.Items.Add(item);
        }

        private Thumb MakeThumb(Edges edges, Cursor cursor, Brush fill, Brush border)
        {
            var shape = new FrameworkElementFactory(typeof(Border));
            shape.SetValue(Border.BackgroundProperty, fill);
            shape.SetValue(Border.BorderBrushProperty, border);
            shape.SetValue(Border.BorderThicknessProperty, new Thickness(2));
            shape.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            var thumb = new Thumb { Cursor = cursor, Template = new ControlTemplate(typeof(Thumb)) { VisualTree = shape } };
            thumb.DragStarted += (s, e) => DragBegan?.Invoke(edges);
            thumb.DragDelta += (s, e) => Dragging?.Invoke();
            thumb.DragCompleted += (s, e) => DragEnded?.Invoke(e.Canceled);
            return thumb;
        }
    }
}
