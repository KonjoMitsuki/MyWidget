using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DesktopWidgets.Core;
using DesktopWidgets.Desktop;
using DesktopWidgets.Services;

namespace DesktopWidgets.UI
{
    internal sealed partial class SettingsWindow
    {
        private TextBlock ram, cpu, cacheSize, logSize;
        private readonly Dictionary<string, TextBlock> updates = new Dictionary<string, TextBlock>();
        private TimeSpan previousCpu;
        private long previousTime;

        private void Accounts()
        {
            body.Children.Add(Ui.Card(Ui.Text("Windows 資格情報マネージャー", 16, Ui.Ink, true),
                Ui.Note("値は Windows ユーザーごとに保存します。レイアウトを別の PC に移したときは、もう一度登録してください。"),
                Ui.Note("動作サンプルは認証情報を使いません。")));
            if (manager.Layout.Items.Count > 0)
            {
                var items = manager.Layout.Items.ToArray();
                var scope = Ui.Choice(items.Select((p, i) => (i + 1).ToString("00") + "    " + manager.Title(p)), 0, "対象");
                var key = Ui.Input("token", 64, "キー");
                var secret = new PasswordBox
                {
                    BorderBrush = Ui.Outline, Padding = new Thickness(7), MaxLength = 1280,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                var button = Ui.Button("保存", () =>
                {
                    try
                    {
                        var item = items[scope.SelectedIndex];
                        if (manager.Layout.Find(item.InstanceId) == null) { Render(); return; }
                        if (manager.Plugin(item.PluginId)?.Trusted(manager.Preferences) != true)
                        { Error("先にウィジェットを信頼してください。"); return; }
                        string target = Credentials.Target(item.PluginId + "/" + item.InstanceId, key.Text.Trim());
                        if (Credentials.ListTargets().Contains(target, StringComparer.OrdinalIgnoreCase) &&
                            !Confirm("保存済みの値を上書きしますか？")) return;
                        Credentials.Write(target, secret.Password);
                        Render();
                    }
                    catch (Exception ex) { Error(ex.Message); }
                    finally { secret.Clear(); }
                }, true);
                body.Children.Add(Ui.Card(Ui.Text("認証情報を登録", 15, Ui.Ink, true),
                    Ui.Note("ウィジェットの説明に従って、キーと値を入力してください。"),
                    Ui.Heading("対象"), scope, Ui.Heading("キー"), key,
                    Ui.Heading("値"), Ui.Row(secret, button)));
            }
            body.Children.Add(Ui.Heading("登録済みのキー"));
            try
            {
                var targets = Credentials.ListTargets();
                if (targets.Count == 0) body.Children.Add(Ui.Note("登録済みのキーはありません。"));
                foreach (string target in targets)
                {
                    string[] parts = target.Substring(Credentials.Prefix.Length).Split('/');
                    if (parts.Length != 3) continue;
                    var item = manager.Layout.Find(parts[1]);
                    string name = item == null ? parts[0] + "（未配置）" : manager.Title(item);
                    body.Children.Add(Ui.Card(Ui.Row(Ui.Stack(Ui.Text(name + "  ·  " + parts[2],
                        14, Ui.Ink, true), Ui.Note(parts[1])), Ui.Button("削除", () =>
                    {
                        if (!Confirm("この認証情報を Windows から削除しますか？")) return;
                        try { Credentials.Remove(target); Render(); }
                        catch (Win32Exception ex) { Error(ex.Message); }
                    }, false, true))));
                }
            }
            catch (Win32Exception ex) { body.Children.Add(Ui.Text(ex.Message, 13, Ui.Danger)); }
        }

        private void Performance()
        {
            previousTime = 0;
            var cards = new UniformGrid { Columns = 2 };
            TextBlock Metric(string title)
            {
                var label = Ui.Text("—", 21, Ui.Ink, true);
                var card = Ui.Card(Ui.Text(title, 13, Ui.Muted), label);
                card.Margin = new Thickness(0, 0, 8, 8);
                cards.Children.Add(card);
                return label;
            }
            ram = Metric("メモリ（ワーキングセット）");
            cpu = Metric("CPU 使用率（全コア）");
            cacheSize = Metric("キャッシュ");
            logSize = Metric("ログ");
            body.Children.Add(cards);
            body.Children.Add(Ui.Note("この画面を開いている間は 3 秒ごとに測定します。設定画面の使用量も含みます。"));
            body.Children.Add(Ui.Actions(Ui.Button("キャッシュを削除", () =>
            {
                if (!Confirm("全ウィジェットのキャッシュを削除しますか？")) return;
                try { manager.Cache.Clear(); UpdateMetrics(); }
                catch (Exception ex) { Error(ex.Message); }
            })));
            body.Children.Add(Ui.Heading("待機時の測定"));
            var measure = Ui.Button("測定を開始", () =>
            {
                manager.Idle.Begin(manager.Count, manager.Hidden, manager.Battery);
                Close();
            });
            var last = manager.Idle.Last;
            body.Children.Add(Ui.Card(Ui.Row(Ui.Text(last == null ? "まだ測定していません" :
                    $"平均 {Ui.Size(last.MeanWorkingSet)}    CPU {last.CpuPercent:0.00} %", 15, Ui.Ink, true), measure),
                last == null ? null : Ui.Note($"{last.Utc.ToLocalTime():yyyy/MM/dd HH:mm}    {last.Seconds:0} 秒    " +
                    $"最大 {Ui.Size(last.PeakWorkingSet)}    {last.Widgets} 個" + (last.Hidden ? "（非表示）" : "")),
                Ui.Note("設定画面を閉じ、10 秒後から 60 秒間測定します。終了時にこの画面が開きます。途中で設定画面や表示テストを開くと中止します。")));
            body.Children.Add(Ui.Heading("最終更新日時"));
            updates.Clear();
            if (manager.Layout.Items.Count == 0) body.Children.Add(Ui.Note("ウィジェットはまだありません。"));
            foreach (var item in manager.Layout.Items)
            {
                var text = Ui.Note("");
                updates[item.InstanceId] = text;
                var button = Ui.Button("今すぐ更新", () =>
                {
                    var session = manager.Session(item.InstanceId);
                    if (session != null) _ = session.RefreshAsync();
                    UpdateMetrics();
                });
                button.IsEnabled = manager.Session(item.InstanceId) != null && !manager.Hidden;
                body.Children.Add(Ui.Card(Ui.Row(Ui.Stack(Ui.Text(manager.Title(item), 15, Ui.Ink, true), text), button)));
            }
            UpdateMetrics();
            metrics.Start();
        }

        private void UpdateMetrics()
        {
            using (var process = Process.GetCurrentProcess())
            {
                ram.Text = Ui.Size(process.WorkingSet64);
                var now = Stopwatch.GetTimestamp();
                var tick = process.TotalProcessorTime;
                double elapsed = (now - previousTime) / (double)Stopwatch.Frequency;
                if (previousTime != 0 && elapsed > 0)
                    cpu.Text = ((tick - previousCpu).TotalSeconds * 100 / elapsed / Environment.ProcessorCount)
                        .ToString("0.00") + " %";
                previousTime = now;
                previousCpu = tick;
            }
            try
            {
                cacheSize.Text = Ui.Size(manager.Cache.Bytes) + " / 20 MB";
                logSize.Text = Ui.Size(manager.Log.Bytes) + " / 2 MB";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            { cacheSize.Text = logSize.Text = "取得できません"; }
            foreach (var p in updates)
            {
                var session = manager.Session(p.Key);
                if (session == null) { p.Value.Text = "停止中"; continue; }
                var policy = session.Policy;
                string latest = policy.LastSuccess?.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") ?? "未更新";
                var due = policy.Due(manager.Battery);
                p.Value.Text = latest + (manager.Hidden ? "  ·  非表示" : session.Refreshing ? "  ·  更新中" :
                    policy.Failures > 0 ? "  ·  更新失敗" + (due.HasValue ? "（再試行 " + due.Value.ToLocalTime().ToString("HH:mm:ss") + "）" : "") :
                    policy.Interval == 0 ? "  ·  手動更新" : "  ·  自動更新");
            }
        }

        private void Shortcuts()
        {
            var prefs = manager.Preferences;
            var enable = Ui.Check("他のアプリを使っている間も有効にする", prefs.Shortcuts);
            enable.Click += (s, e) =>
            {
                bool requested = enable.IsChecked == true;
                if (!hotkeys(requested))
                {
                    enable.IsChecked = false;
                    Error("他のアプリで使用中のキーがあります。ショートカットを登録できませんでした。");
                    return;
                }
                prefs.Shortcuts = requested;
                manager.SavePreferences();
            };
            body.Children.Add(Ui.Card(enable, Ui.Note("他のアプリとキーが重なる場合はオフにしてください。")));
            body.Children.Add(Ui.Card(Ui.Row(Ui.Text("編集モードの切り替え"), Ui.Badge("Ctrl + Alt + E", true))));
            body.Children.Add(Ui.Card(Ui.Row(Ui.Text("すべて表示・非表示"), Ui.Badge("Ctrl + Alt + H", true))));
            body.Children.Add(Ui.Heading("設定画面で使えるキー"));
            body.Children.Add(Ui.Card(Ui.Row(Ui.Text("元に戻す"), Ui.Badge("Ctrl + Z", false))));
            body.Children.Add(Ui.Card(Ui.Row(Ui.Text("やり直す"), Ui.Badge("Ctrl + Y", false))));
            body.Children.Add(Ui.Note("編集中に Shift キーを押すと、グリッドや端に吸着しません。"));
        }

        private void General()
        {
            var prefs = manager.Preferences;
            var mode = Ui.Choice(new[] { "デスクトップに配置（自動）", "最背面に配置" }, prefs.BottomOnly ? 1 : 0, "配置方式");
            mode.SelectionChanged += (s, e) =>
            {
                prefs.BottomOnly = mode.SelectedIndex == 1;
                manager.PlacementChanged();
            };
            body.Children.Add(Ui.Card(Ui.Text("配置方式", 15, Ui.Ink, true), new Border { Height = 10 },
                mode, Ui.Note("自動の場合、Explorer に接続できなければ最背面に表示します。Win＋D でカードが消える場合は両方の方式を比べてください。"),
                Ui.Actions(Ui.Button("Win＋D の確認", probe))));
            body.Children.Add(Ui.Card(Ui.Check("バッテリー駆動時は更新間隔を 3 倍にする", prefs.BatterySaver, value =>
            {
                prefs.BatterySaver = value;
                manager.SavePreferences();
                manager.Schedule();
            }), Ui.Note("すべて非表示にしたときは自動更新を止めます。")));
            body.Children.Add(Ui.Heading("保存先"));
            body.Children.Add(Ui.Card(Ui.Text(manager.Store.DirectoryPath),
                Ui.Actions(Ui.Button("フォルダーを開く", () => Ui.StartFile(manager.Store.DirectoryPath)))));
        }

        private void About()
        {
            body.Children.Add(Ui.Card(Ui.Text("Desktop Widgets", 22, Ui.Teal, true),
                Ui.Note("バージョン 0.1.0    ·    Windows x64    ·    .NET Framework 4.8"),
                Ui.Note("ウィジェット API v" + Api.WidgetResources.ApiVersion)));
            body.Children.Add(Ui.Card(Ui.Text("使い方", 16, Ui.Ink, true),
                Ui.Note("設定を閉じるとタスクトレイに常駐します。アイコンを右クリックすると、配置の編集や終了ができます。"),
                Ui.Note("ダウンロードした DLL はアプリと同じ権限で動くため、信頼できるものだけを追加してください。")));
            var root = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var file in new[] { "README.md", "docs/Plugin.md", "docs/Verification.md" })
            {
                var path = Path.Combine(root, file);
                if (File.Exists(path)) body.Children.Add(Ui.Actions(Ui.Button(file, () => Ui.StartFile(path))));
            }
        }
    }
}
