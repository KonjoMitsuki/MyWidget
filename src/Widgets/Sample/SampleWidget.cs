using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DesktopWidgets.Api;

namespace DesktopWidgets.Sample
{
    // This sample only uses the public contract. It has no clock, polling or network traffic.
    public sealed class SampleWidget : IWidget, IWidgetSettings
    {
        private IWidgetContext context;
        private int count;
        private TextBlock number, title;
        private Action releaseView;

        public string Id => "sample";
        public string Name => "動作サンプル";

        public Task InitializeAsync(IWidgetContext widgetContext)
        {
            context = widgetContext;
            if (!int.TryParse(context.GetSetting("count", "0"), NumberStyles.None,
                CultureInfo.InvariantCulture, out count)) count = 0;
            return Task.CompletedTask;
        }

        public FrameworkElement CreateView()
        {
            var body = new Grid { Width = 254, Height = 126 };
            title = new TextBlock { Text = context.GetSetting("heading", Name),
                FontWeight = FontWeights.SemiBold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 63, 0), VerticalAlignment = VerticalAlignment.Top };
            var tag = new TextBlock { Text = "SAMPLE", FontSize = 11, FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0) };
            tag.SetResourceReference(TextBlock.ForegroundProperty, WidgetResources.Muted);
            body.Children.Add(title);
            body.Children.Add(tag);
            var digits = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 0) };
            number = new TextBlock { Text = count.ToString("N0"), FontSize = 40, FontWeight = FontWeights.SemiBold };
            digits.Children.Add(number);
            var unit = new TextBlock { Text = "回", FontSize = 14, Margin = new Thickness(8, 20, 0, 0) };
            unit.SetResourceReference(TextBlock.ForegroundProperty, WidgetResources.Muted);
            digits.Children.Add(unit);
            body.Children.Add(new Viewbox { Width = 245, Height = 62, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, StretchDirection = StretchDirection.DownOnly, Child = digits });
            var bar = new Grid { Height = 34, VerticalAlignment = VerticalAlignment.Bottom };
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            var add = MakeButton("＋ 1", "カウントを増やす", true);
            var reset = MakeButton("リセット", "カウントをリセット", false);
            reset.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(reset, 1);
            add.Click += Increment;
            reset.Click += Reset;
            releaseView = () =>
            {
                add.Click -= Increment;
                reset.Click -= Reset;
                number = title = null;
            };
            bar.Children.Add(add);
            bar.Children.Add(reset);
            body.Children.Add(bar);
            return new Viewbox { Child = body, Margin = new Thickness(16, 10, 16, 10) };
        }

        public FrameworkElement CreateSettingsView()
        {
            var input = new TextBox { MaxLength = 32, Padding = new Thickness(6), Text = title.Text };
            AutomationProperties.SetName(input, "カードの見出し");
            var save = new Button { Content = "見出しを変更", Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(8, 0, 0, 0) };
            save.Click += (s, e) =>
            {
                if (context == null || context.Lifetime.IsCancellationRequested) return;
                string value = string.IsNullOrWhiteSpace(input.Text) ? Name : input.Text.Trim();
                context.SetSetting("heading", value);
                title.Text = input.Text = value;
            };
            var row = new DockPanel();
            DockPanel.SetDock(save, Dock.Right);
            row.Children.Add(save);
            row.Children.Add(input);
            return row;
        }

        private static Button MakeButton(string label, string hint, bool primary)
        {
            var button = new Button { Content = label, Cursor = Cursors.Hand, FontSize = 13,
                FontWeight = FontWeights.SemiBold, ToolTip = hint };
            AutomationProperties.SetName(button, hint);
            button.SetResourceReference(Control.BackgroundProperty,
                primary ? WidgetResources.Accent : WidgetResources.AccentTint);
            button.SetResourceReference(Control.ForegroundProperty,
                primary ? WidgetResources.OnAccent : WidgetResources.Foreground);
            var shell = new FrameworkElementFactory(typeof(Border));
            shell.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            shell.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            var text = new FrameworkElementFactory(typeof(ContentPresenter));
            text.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            shell.AppendChild(text);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = shell };
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.68));
            template.Triggers.Add(pressed);
            button.Template = template;
            return button;
        }

        private void Increment(object sender, RoutedEventArgs args) { SetCount(count == int.MaxValue ? count : count + 1); }
        private void Reset(object sender, RoutedEventArgs args) { SetCount(0); }
        private void SetCount(int value)
        {
            if (count == value) return;
            context.SetSetting("count", value.ToString(CultureInfo.InvariantCulture));
            count = value;
            number.Text = value.ToString("N0");
        }

        public Task RefreshAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            releaseView?.Invoke();
            releaseView = null;
            context = null;
        }
    }
}
