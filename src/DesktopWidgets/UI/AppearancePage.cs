using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopWidgets.Api;
using DesktopWidgets.Core;

namespace DesktopWidgets.UI
{
    internal sealed partial class SettingsWindow
    {
        private void AppearancePage()
        {
            var choices = new List<string> { "全体設定" };
            var ids = new List<string> { null };
            foreach (var p in manager.Layout.Items)
            {
                choices.Add(choices.Count.ToString("00") + "    " + manager.Title(p));
                ids.Add(p.InstanceId);
            }
            var scope = Ui.Choice(choices, Math.Max(0, ids.IndexOf(selectedId)), "外観の対象");
            scope.SelectionChanged += (s, e) =>
            {
                if (scope.SelectedIndex >= 0) Navigate(2, ids[scope.SelectedIndex]);
            };
            var item = manager.Layout.Find(selectedId);
            bool local = item != null;
            var current = manager.Layout.Look.Resolve(item?.Look);
            var custom = local ? item.Look : manager.Layout.Look;

            var previewTitle = Ui.Text("プレビュー", 17, Ui.Ink, true);
            previewTitle.SetResourceReference(TextBlock.ForegroundProperty, WidgetResources.Foreground);
            var previewButton = Ui.Button("アクセント", () => { }, true);
            previewButton.SetResourceReference(BackgroundProperty, WidgetResources.Accent);
            previewButton.SetResourceReference(ForegroundProperty, WidgetResources.OnAccent);
            previewButton.BorderThickness = new Thickness(0);
            previewButton.IsHitTestVisible = false;
            previewButton.Focusable = false;
            var sample = new Border
            {
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(12), Padding = new Thickness(18, 16, 18, 16),
                Child = Ui.Row(previewTitle, previewButton), Width = 260, MinHeight = 86
            };
            var preview = new Border
            {
                CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 12, 0, 12),
                Background = new LinearGradientBrush(Color.FromRgb(136, 202, 197), Color.FromRgb(116, 139, 181), 34),
                Child = sample
            };
            body.Children.Add(scope);
            body.Children.Add(preview);
            if (local)
                body.Children.Add(Ui.Note("「個別」を選んだ項目だけ、このウィジェットの設定を使います。"));
            var changes = new List<Action<Appearance>>();
            var editorPanel = Ui.Stack();
            Action refreshPreview = () => { };
            void Row(string title, FrameworkElement editor, bool hasValue, Action<Appearance> read)
            {
                var label = Ui.Text(title, 14, Ui.Ink, true);
                var line = new Grid { Margin = new Thickness(0, 6, 0, 6) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(106) });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.Children.Add(label);
                Grid.SetColumn(editor, 1);
                line.Children.Add(editor);
                var enabled = !local || hasValue;
                editor.IsEnabled = enabled;
                if (local)
                {
                    var individual = Ui.Check("個別", enabled, value =>
                    {
                        enabled = editor.IsEnabled = value;
                        refreshPreview();
                    });
                    individual.Margin = new Thickness(12, 0, 0, 0);
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Grid.SetColumn(individual, 2);
                    line.Children.Add(individual);
                }
                changes.Add(result => { if (enabled) read(result); });
                editorPanel.Children.Add(line);
            }
            ComboBox Select(string title, string[] labels, int index)
            {
                var combo = Ui.Choice(labels, index, title);
                combo.SelectionChanged += (s, e) => refreshPreview();
                return combo;
            }
            void SliderRow(string title, int value, int max, string suffix, bool has, Action<Appearance, int> set)
            {
                var report = Ui.Text(value + suffix, 13, Ui.Muted);
                report.Width = 52;
                report.TextAlignment = TextAlignment.Right;
                var slider = new Slider
                {
                    Value = 0, Minimum = 0, Maximum = max, TickFrequency = 1, IsSnapToTickEnabled = true,
                    VerticalAlignment = VerticalAlignment.Center, ToolTip = title
                };
                slider.Value = value;
                slider.ValueChanged += (s, e) =>
                {
                    report.Text = ((int)slider.Value) + suffix;
                    refreshPreview();
                };
                Row(title, Ui.Row(slider, report), has, result => set(result, (int)slider.Value));
            }
            void Toggle(string name, bool value, bool has, Action<Appearance, bool> set)
            {
                var box = Ui.Check("有効", value, _ => refreshPreview());
                Row(name, box, has, result => set(result, box.IsChecked == true));
            }

            string[] themes = { "System", "Light", "Dark" };
            string[] backgrounds = { "Solid", "Tinted", "Clear" };
            var theme = Select("テーマ", new[] { "Windows に合わせる", "ライト", "ダーク" }, Array.IndexOf(themes, current.Theme));
            var background = Select("背景", new[] { "単色", "半透明", "完全透過" }, Array.IndexOf(backgrounds, current.Background));
            Row("テーマ", theme, custom.Theme != null, result => result.Theme = themes[theme.SelectedIndex]);
            Row("背景", background, custom.Background != null, result => result.Background = backgrounds[background.SelectedIndex]);
            SliderRow("角丸", current.Radius.Value, 32, " px", custom.Radius.HasValue, (a, n) => a.Radius = n);
            SliderRow("透明度", current.Transparency.Value, 100, " %", custom.Transparency.HasValue, (a, n) => a.Transparency = n);
            var font = Ui.Input(current.Font, 100, "フォント名");
            font.TextChanged += (s, e) => refreshPreview();
            Row("フォント", Ui.Stack(font, Ui.Note("空欄でシステムフォントを使います。")), custom.Font != null,
                result => result.Font = font.Text.Trim());
            var accent = Ui.Input(current.Accent, 7, "アクセントカラー #RRGGBB");
            accent.TextChanged += (s, e) => refreshPreview();
            var swatches = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (string color in new[] { "#087E76", "#2764BC", "#6B4DC4", "#BC3F61", "#AC5419", "#374760" })
            {
                var option = Ui.Button(color, () => accent.Text = color);
                option.Content = ""; option.Width = 26; option.MinHeight = 26; option.Padding = new Thickness(0);
                option.ToolTip = color;
                option.Background = Theme.Brush(color);
                option.Margin = new Thickness(0, 0, 6, 0);
                swatches.Children.Add(option);
            }
            Row("アクセント", Ui.Stack(accent, swatches), custom.Accent != null,
                result => result.Accent = accent.Text.Trim().ToUpperInvariant());
            Toggle("枠線", current.Border.Value, custom.Border.HasValue, (a, b) => a.Border = b);
            Toggle("影", current.Shadow.Value, custom.Shadow.HasValue, (a, b) => a.Shadow = b);
            Toggle("アニメーション", current.Animate.Value, custom.Animate.HasValue, (a, b) => a.Animate = b);

            var notice = Ui.Text("", 13, Ui.Danger);
            var apply = Ui.Button("適用", () =>
            {
                var result = new Appearance();
                foreach (var write in changes) write(result);
                manager.Change(layout =>
                {
                    if (local) layout.Find(item.InstanceId).Look = result;
                    else layout.Look = result;
                });
                notice.Foreground = Ui.Teal;
                notice.Text = "適用しました。";
            }, true);
            var reset = Ui.Button(local ? "全体設定に戻す" : "初期値に戻す", () =>
            {
                manager.Change(layout =>
                {
                    if (local) layout.Find(item.InstanceId).Look = new Appearance();
                    else layout.Look = new Appearance();
                });
                Render();
            });
            refreshPreview = () =>
            {
                var draft = new Appearance();
                foreach (var write in changes) write(draft);
                var resolved = local ? manager.Layout.Look.Resolve(draft) : draft.Resolve();
                notice.Foreground = Ui.Danger;
                notice.Text = "";
                apply.IsEnabled = true;
                if (!Core.Validation.Color(resolved.Accent))
                {
                    notice.Text = "色は #087E76 のように指定してください。";
                    apply.IsEnabled = false;
                    return;
                }
                try
                {
                    Core.Validation.CheckLayout(new Layout { Look = resolved });
                    Theme.Apply(sample, resolved, false, false);
                }
                catch (Exception)
                {
                    notice.Text = "フォント名を確認してください。";
                    apply.IsEnabled = false;
                }
            };
            refreshPreview();
            editorPanel.Children.Add(notice);
            editorPanel.Children.Add(Ui.Actions(apply, reset));
            body.Children.Add(Ui.Card(editorPanel));
        }
    }
}
