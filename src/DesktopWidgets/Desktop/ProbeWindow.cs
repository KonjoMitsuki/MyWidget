using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopWidgets.Core;
using Microsoft.Win32;

namespace DesktopWidgets.Desktop
{
    // The two targets use the shipping surface. Do not infer a Win+D pass from WS_VISIBLE.
    internal sealed class ProbeWindow : Window
    {
        private readonly DesktopSurface[] targets = new DesktopSurface[2];
        private readonly int[] clicks = new int[2];
        private readonly TextBox records = new TextBox();
        private readonly Queue<string> lines = new Queue<string>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private string last;
        private readonly string version = "Windows " + Environment.OSVersion.Version + "  x64";

        internal ProbeWindow()
        {
            Title = "Desktop Widgets  ·  Win＋D の確認";
            Width = 630; Height = 460; MinWidth = 420; MinHeight = 320;
            FontFamily = new FontFamily("Yu Gothic UI"); FontSize = 14;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.White;
            var panel = new DockPanel { Margin = new Thickness(24) };
            var top = new StackPanel();
            top.Children.Add(new TextBlock { Text = "デスクトップの表示テスト", FontSize = 22,
                FontWeight = FontWeights.SemiBold, Foreground = Brushes.MidnightBlue });
            top.Children.Add(new TextBlock
            {
                Text = "① Win＋D を押し、画面右上の A と B を見比べます。\n" +
                    "② 見えるカードの「クリックを記録」を押してください。\n" +
                    "③ タスクバーからこの画面に戻り、記録を確認します。",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 14)
            });
            DockPanel.SetDock(top, Dock.Top);
            panel.Children.Add(top);
            var bottom = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            bottom.Children.Add(ActionButton("今の状態を記録", () => Record("手動")));
            bottom.Children.Add(ActionButton("結果を保存", Save));
            bottom.Children.Add(ActionButton("終了", Close));
            DockPanel.SetDock(bottom, Dock.Bottom);
            panel.Children.Add(bottom);
            records.IsReadOnly = true;
            records.FontFamily = new FontFamily("Consolas, Yu Gothic UI"); records.FontSize = 13;
            records.TextWrapping = TextWrapping.Wrap;
            records.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            records.Background = new SolidColorBrush(Color.FromRgb(244, 247, 252));
            records.BorderThickness = new Thickness(0); records.Padding = new Thickness(12);
            panel.Children.Add(records);
            Content = panel;
            Loaded += Start;
            timer.Tick += (s, e) => Record(null);
            Closed += (s, e) =>
            {
                timer.Stop();
                foreach (var surface in targets) surface?.Dispose();
            };
        }

        private static Button ActionButton(string title, Action action)
        {
            var button = new Button { Content = title, Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(4, 0, 0, 0), MinWidth = 74 };
            button.Click += (s, e) => action();
            return button;
        }

        private void Start(object sender, RoutedEventArgs args)
        {
            try
            {
                var display = LayoutMath.Primary(Native.Displays());
                for (int i = 0; i < 2; i++)
                {
                    var area = new Bounds(display.Work.Right - display.Px(284),
                        display.Work.Y + display.Px(24 + i * 136), display.Px(260), display.Px(120));
                    CreateTarget(i, area.Fit(display.Work));
                }
                Record("開始");
                timer.Start();
            }
            catch (Exception ex)
            {
                records.Text = "表示テストを開始できません。\n" + ex.Message;
            }
        }

        private void CreateTarget(int i, Bounds area)
        {
            string id = i == 0 ? "A" : "B";
            var name = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
                FontSize = 16, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Center };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(name);
            var button = ActionButton("クリックを記録", () =>
            {
                clicks[i]++;
                Record(id + " クリック");
            });
            button.MinWidth = 168;
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.Click += (s, e) => button.Content = "記録しました  ·  " + clicks[i] + " 回";
            stack.Children.Add(button);
            var border = new Border
            {
                Background = new SolidColorBrush(i == 0 ? Color.FromRgb(20, 95, 92) : Color.FromRgb(45, 55, 81)),
                CornerRadius = new CornerRadius(16), Child = stack,
            };
            TextElementSetFont(border);
            var target = targets[i] = new DesktopSurface(border, area, i == 0, false);
            name.Text = id + "    " + target.Mode + (target.FallbackReason == null ? "" : "（代替）");
            if (target.FallbackReason != null) lines.Enqueue("A   " + target.FallbackReason);
        }

        private static void TextElementSetFont(Border target)
        {
            System.Windows.Documents.TextElement.SetFontFamily(target, new FontFamily("Yu Gothic UI"));
            System.Windows.Documents.TextElement.SetFontSize(target, 14);
        }

        private void Record(string reason)
        {
            string state = WindowState == WindowState.Minimized ? "確認画面は最小化" : "確認画面は通常";
            string fg = Native.ClassName(Native.GetForegroundWindow());
            if (fg == "Progman" || fg == "WorkerW") state += "  デスクトップが前面";
            for (int i = 0; i < targets.Length; i++)
            {
                var t = targets[i];
                state += "\r\n" + (i == 0 ? "A " : "B ");
                if (t == null || !t.Alive) { state += "接続なし"; continue; }
                state += t.Mode + "  " + (t.Visible ? "表示状態" : "非表示状態") +
                    (Native.Cloaked(t.Handle) ? "  DWM 非表示" : "") +
                    (t.HitCenter() ? "  中央に到達" : "  中央に未到達") +
                    "  " + clicks[i] + " 回  " + Native.GetDpiForWindow(t.Handle) + " dpi";
            }
            if (state == last && reason == null) return;
            last = state;
            lines.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  " + reason + "  " + state);
            while (lines.Count > 80) lines.Dequeue();
            records.Text = version + "\r\n" + string.Join("\r\n\r\n", lines);
            records.ScrollToEnd();
        }

        private void Save()
        {
            var dialog = new SaveFileDialog { FileName = "WinD.txt", Filter = "テキスト|*.txt" };
            if (dialog.ShowDialog(this) != true) return;
            try { File.WriteAllText(dialog.FileName, records.Text, Encoding.UTF8); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Title); }
        }
    }
}
