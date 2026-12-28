using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopWidgets.Core;
using DesktopWidgets.Desktop;
using DesktopWidgets.Services;
using Microsoft.Win32;

namespace DesktopWidgets.UI
{
    internal sealed partial class SettingsWindow : Window
    {
        private static readonly string[] Pages =
        {
            "ウィジェット管理", "レイアウト", "外観", "アカウント・連携", "パフォーマンス", "ショートカット", "全般", "アプリについて"
        };
        private static readonly string[] Icons =
        {
            "\uECA5", "\uE8A9", "\uE790", "\uE77B", "\uE9D9", "\uE765", "\uE713", "\uE946"
        };

        private readonly WidgetManager manager;
        private readonly Func<bool, bool> hotkeys;
        private readonly Action probe, exit;
        private readonly StackPanel nav = new StackPanel();
        private readonly StackPanel body = new StackPanel();
        private readonly ScrollViewer scroll;
        private readonly DispatcherTimer metrics = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        private bool needsUpdate, closed;
        private int page;
        private string selectedId;
        private string details;

        internal SettingsWindow(WidgetManager manager, Func<bool, bool> hotkeys, Action probe, Action exit)
        {
            this.manager = manager;
            this.hotkeys = hotkeys;
            this.probe = probe;
            this.exit = exit;
            Title = "Desktop Widgets";
            FontFamily = Ui.Font; FontSize = 14; Foreground = Ui.Ink;
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("ja-JP");
            Background = Ui.Paper;
            UseLayoutRounding = true;
            var work = SystemParameters.WorkArea;
            MinWidth = Math.Min(680, work.Width); MinHeight = Math.Min(450, work.Height);
            Width = Math.Min(930, work.Width); Height = Math.Min(700, work.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(212) });
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            var sidebar = new Border
            {
                Background = Brushes.White, BorderBrush = Ui.Outline, BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(12, 12, 12, 12), Child = new ScrollViewer
                { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
            };
            layout.Children.Add(sidebar);
            body.Margin = new Thickness(28, 24, 28, 28);
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body };
            Grid.SetColumn(scroll, 1);
            layout.Children.Add(scroll);
            Content = layout;
            metrics.Tick += (s, e) => { if (page == 4 && WindowState != WindowState.Minimized) UpdateMetrics(); };
            manager.Changed += RefreshPage;
            PreviewKeyDown += OnKey;
            Closed += (s, e) =>
            {
                closed = true;
                metrics.Stop();
                manager.Changed -= RefreshPage;
                manager.Flush();
            };
            Navigate(0);
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBoxBase ||
                Keyboard.FocusedElement is PasswordBox || (e.Key != Key.Z && e.Key != Key.Y)) return;
            manager.Step(e.Key == Key.Y);
            e.Handled = true;
        }

        private void RefreshPage()
        {
            if (needsUpdate || closed) return;
            needsUpdate = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                needsUpdate = false;
                if (closed) return;
                if (page == 2 && selectedId != null && manager.Layout.Find(selectedId) == null) selectedId = null;
                if (page == 3) { Sidebar(); return; }
                Render();
            }), DispatcherPriority.Background);
        }

        internal void Navigate(int index, string id = null)
        {
            page = index;
            selectedId = id;
            Render();
            scroll.ScrollToTop();
        }

        private void Render()
        {
            metrics.Stop();
            Sidebar();
            body.Children.Clear();
            var title = Ui.Text(Pages[page], 25, Ui.Ink, true);
            title.Margin = new Thickness(0, 0, 0, 16);
            body.Children.Add(title);
            switch (page)
            {
                case 0: Widgets(); break;
                case 1: LayoutPage(); break;
                case 2: AppearancePage(); break;
                case 3: Accounts(); break;
                case 4: Performance(); break;
                case 5: Shortcuts(); break;
                case 6: General(); break;
                case 7: About(); break;
            }
        }

        private void Sidebar()
        {
            nav.Children.Clear();
            var brand = Ui.Stack(Ui.Text("Desktop Widgets", 18, Ui.Ink, true),
                Ui.Text(manager.Hidden ? "非表示" : manager.Editing ? "編集中" : manager.Count + " 個を表示中",
                    12, Ui.Teal, true));
            brand.Margin = new Thickness(12, 8, 4, 22);
            nav.Children.Add(brand);
            for (int i = 0; i < Pages.Length; i++)
            {
                int index = i;
                nav.Children.Add(Ui.Nav(Pages[i], Icons[i], page == i, () => Navigate(index)));
            }
            nav.Children.Add(new Border { Height = 1, Background = Ui.Outline, Margin = new Thickness(10, 18, 10, 12) });
            nav.Children.Add(Ui.Nav(manager.Editing ? "編集を終了" : "編集モード", "\uE70F", manager.Editing, () =>
            {
                manager.ToggleEdit();
                if (manager.Editing) Close();
            }));
            nav.Children.Add(Ui.Nav(manager.Hidden ? "すべて表示" : "すべて非表示", manager.Hidden ? "\uE7B3" : "\uED1A",
                false, manager.ToggleHidden));
            nav.Children.Add(Ui.Nav("終了", "\uE7E8", false, exit));
        }

        private void Error(string warning) => MessageBox.Show(this, warning, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        private bool Confirm(string message) => MessageBox.Show(this, message, Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        private void Widgets()
        {
            if (manager.Store.Warnings.Count > 0)
                body.Children.Add(Ui.Card(Ui.Text(string.Join("\n", manager.Store.Warnings), 13, Ui.Danger)));
            if (manager.Hidden)
                body.Children.Add(Ui.Card(Ui.Row(Ui.Text("すべてのウィジェットを非表示にしています。"),
                    Ui.Button("表示する", manager.ToggleHidden))));
            if (manager.Layout.Items.Count > 0)
            {
                body.Children.Add(Ui.Heading("配置したウィジェット"));
                for (int i = 0; i < manager.Layout.Items.Count; i++)
                    PlacementCard(manager.Layout.Items[i], i + 1);
            }
            var folder = Ui.Button("フォルダーを開く", () =>
            {
                try { Directory.CreateDirectory(manager.WidgetsPath); Ui.StartFile(manager.WidgetsPath); }
                catch (Exception ex) { Error(ex.Message); }
            });
            var head = Ui.Row(Ui.Heading("追加できるウィジェット"), Ui.Button("再読み込み", manager.Rescan));
            head.Margin = new Thickness(0, 0, 0, 8);
            body.Children.Add(head);
            foreach (var entry in manager.Catalog)
            {
                if (!entry.Valid)
                {
                    body.Children.Add(Ui.Card(Ui.Text(entry.DisplayName, 15, Ui.Ink, true),
                        Ui.Text(entry.Error, 13, Ui.Danger), Ui.Note(Path.GetFileName(entry.Folder))));
                    continue;
                }
                bool trusted = entry.Trusted(manager.Preferences);
                bool active = entry.Active(manager.Preferences);
                bool placed = manager.Layout.Items.Any(i => i.PluginId == entry.Info.Id);
                var add = Ui.Button(!trusted ? (placed ? "信頼して有効化" : "信頼して追加") :
                    active ? "追加" : "有効にする", () =>
                {
                    if (!trusted)
                    {
                        if (!Confirm(entry.DisplayName + " を信頼しますか？\n\n" +
                            "DLL はこのアプリと同じ権限で動きます。出所を確認できた場合だけ「はい」を選んでください。\n\n" +
                            Path.Combine(entry.Folder, entry.Info.Assembly) + "\n\n確認用 SHA-256（定義と DLL）\n" +
                            entry.Fingerprint)) return;
                        manager.Trust(entry, true);
                        if (!placed) manager.Add(entry);
                    }
                    else if (active) manager.Add(entry);
                    else manager.EnableType(entry, true);
                }, true);
                var info = Ui.Stack(Ui.Text(entry.DisplayName, 16, Ui.Ink, true),
                    Ui.Note(entry.Info.Id + "   ·   API v" + entry.Info.ApiVersion + "   ·   " +
                        (active ? "有効" : trusted ? "無効" : "未承認")));
                body.Children.Add(Ui.Card(Ui.Row(info, add),
                    !trusted ? (UIElement)Ui.Note("初回とファイルを変更したときに、実行の許可を確認します。") :
                    Ui.Actions(active ? Ui.Button("この種類を無効にする", () => manager.EnableType(entry, false)) : null,
                        Ui.Button("信頼を取り消す", () =>
                        {
                            if (Confirm("この種類のウィジェットを停止し、信頼を取り消しますか？"))
                                manager.Trust(entry, false);
                        }))));
            }
            body.Children.Add(Ui.Card(Ui.Text("新しいウィジェットを追加する", 14, Ui.Ink, true),
                Ui.Note("manifest.json と DLL をまとめたフォルダーを Widgets に置き、「再読み込み」を押します。"),
                Ui.Actions(folder)));
        }

        private void PlacementCard(Placement item, int index)
        {
            string id = item.InstanceId;
            var title = Ui.Text(index.ToString("00") + "    " + manager.Title(item), 16, Ui.Ink, true);
            var pos = item.Position;
            var panel = Ui.Stack(Ui.Row(title, Ui.Badge(manager.Status(item), manager.Session(id)?.Active == true)),
                Ui.Note($"{pos.Width:0} × {pos.Height:0}  ·  " +
                    (item.Locked ? "配置ロック中" : "移動可") + (item.ClickThrough ? "  ·  クリック透過" : "")));
            panel.Children.Add(Ui.Actions(
                Ui.Button(item.Enabled ? "停止" : "再開", () => manager.Change(l => l.Find(id).Enabled = !item.Enabled)),
                Ui.Button(details == id ? "詳細を閉じる" : "詳細", () => { details = details == id ? null : id; Render(); }),
                Ui.Button("外観", () => Navigate(2, id)),
                Ui.Button("複製", () => manager.Command(id, EditAction.Duplicate)),
                Ui.Button("削除", () => manager.Command(id, EditAction.Remove), false, true)));
            if (details == id)
            {
                var name = Ui.Input(item.Label, 80, "表示名");
                panel.Children.Add(Ui.Heading("表示名"));
                panel.Children.Add(Ui.Row(name, Ui.Button("保存", () => manager.Change(l => l.Find(id).Label = name.Text.Trim()))));
                panel.Children.Add(Ui.Check("配置をロック", item.Locked, value => manager.Command(id, EditAction.Lock)));
                panel.Children.Add(Ui.Check("クリックを背面に通す", item.ClickThrough,
                    value => manager.Command(id, EditAction.PassThrough)));
                var editor = manager.Session(id)?.CreateEditor();
                if (editor != null)
                {
                    panel.Children.Add(Ui.Heading("ウィジェット固有の設定"));
                    panel.Children.Add(editor);
                }
                panel.Children.Add(Ui.Note("ID   " + id));
            }
            body.Children.Add(Ui.Card(panel));
        }

        private void LayoutPage()
        {
            var undo = Ui.Button("元に戻す", () => manager.Step(false));
            undo.IsEnabled = manager.History.CanUndo;
            var redo = Ui.Button("やり直す", () => manager.Step(true));
            redo.IsEnabled = manager.History.CanRedo;
            body.Children.Add(Ui.Card(Ui.Text("デスクトップで配置を編集", 16, Ui.Ink, true),
                Ui.Note("カードをドラッグして移動し、四隅を引いて大きさを変えます。右クリックで複製、削除、ロックができます。"),
                Ui.Actions(Ui.Button(manager.Editing ? "編集を終了" : "編集を始める", () =>
                {
                    manager.ToggleEdit();
                    if (manager.Editing) Close();
                }, true), undo, redo)));
            var grids = new[] { 0, 4, 8, 12, 16, 24, 32, manager.Layout.Grid }.Distinct().OrderBy(n => n).ToArray();
            var grid = Ui.Choice(grids.Select(n => n == 0 ? "なし" : n + " DIP"), Array.IndexOf(grids, manager.Layout.Grid), "グリッド");
            grid.Width = 112;
            grid.SelectionChanged += (s, e) =>
            {
                if (grid.SelectedIndex >= 0) manager.Change(l => l.Grid = grids[grid.SelectedIndex]);
            };
            body.Children.Add(Ui.Card(Ui.Row(Ui.Text("グリッドの間隔", 14, Ui.Ink, true), grid),
                Ui.Check("画面や他のカードの端にそろえる", manager.Layout.Align, value => manager.Change(l => l.Align = value)),
                Ui.Note("Shift キーを押しながらドラッグすると、自由に配置できます。")));
            body.Children.Add(Ui.Heading("接続中のディスプレイ"));
            var monitors = Ui.Stack();
            foreach (var d in manager.Displays)
                monitors.Children.Add(Ui.Text($"{d.Device}    {d.Work.Width} × {d.Work.Height}    {d.Scale:P0}" +
                    (d.Primary ? "    主画面" : "")));
            monitors.Children.Add(Ui.Note("外部モニターを外すと一時的に主画面に移ります。接続し直すと元の位置に戻ります。"));
            monitors.Children.Add(Ui.Actions(Ui.Button("すべて主画面に集める", manager.Rescue)));
            body.Children.Add(Ui.Card(monitors));
            body.Children.Add(Ui.Heading("レイアウトの移行"));
            body.Children.Add(Ui.Card(Ui.Text("配置、外観、各ウィジェットの設定を JSON に保存します。"),
                Ui.Note("資格情報と DLL の信頼設定は含みません。読み込み後は「元に戻す」で以前の配置に戻せます。"),
                Ui.Actions(Ui.Button("書き出す", Export), Ui.Button("読み込む", Import))));
        }

        private void Export()
        {
            var dialog = new SaveFileDialog { Filter = "レイアウト (*.json)|*.json", FileName = "DesktopWidgets-layout.json" };
            if (dialog.ShowDialog(this) != true) return;
            try { JsonFiles.Write(dialog.FileName, manager.Layout, false); }
            catch (Exception ex) { Error(ex.Message); }
        }

        private void Import()
        {
            var dialog = new OpenFileDialog { Filter = "レイアウト (*.json)|*.json" };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                var layout = JsonFiles.Read<Layout>(dialog.FileName, Core.Validation.CheckLayout);
                if (Confirm(layout.Items.Count + " 個の配置と外観を読み込みますか？\n信頼できるファイルを選んでください。"))
                    manager.Import(layout);
            }
            catch (Exception ex) { Error(ex.Message); }
        }
    }
}
