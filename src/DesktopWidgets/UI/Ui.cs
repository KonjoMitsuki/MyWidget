using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopWidgets.UI
{
    internal static class Ui
    {
        internal static readonly Brush Ink = Theme.Brush("#172838");
        internal static readonly Brush Muted = Theme.Brush("#516277");
        internal static readonly Brush Outline = Theme.Brush("#DDE4EB");
        internal static readonly Brush Paper = Theme.Brush("#F4F7FA");
        internal static readonly Brush Teal = Theme.Brush("#056F68");
        internal static readonly Brush Tint = Theme.Brush("#DFF3EF");
        internal static readonly Brush Danger = Theme.Brush("#AD343D");
        internal static readonly FontFamily Font = new FontFamily("Yu Gothic UI, Meiryo UI");
        private static readonly ControlTemplate ButtonStyle = MakeButtonStyle();

        internal static TextBlock Text(string value, double size = 14, Brush color = null, bool strong = false)
        {
            return new TextBlock { Text = value, FontSize = size, Foreground = color ?? Ink,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center };
        }

        internal static TextBlock Note(string text)
        {
            var note = Text(text, 13, Muted);
            note.Margin = new Thickness(0, 4, 0, 0);
            return note;
        }

        internal static TextBlock Icon(string glyph, Brush ink, double size = 16)
        {
            var text = Text(glyph, size, ink);
            text.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            text.Margin = new Thickness(0, 0, 11, 0);
            return text;
        }

        private static ControlTemplate MakeButtonStyle()
        {
            var root = new FrameworkElementFactory(typeof(Border), "Chrome");
            root.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            root.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            root.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            root.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            root.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty,
                new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            root.AppendChild(content);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = root };
            foreach (var p in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
            {
                var hover = new Trigger { Property = p, Value = true };
                hover.Setters.Add(new Setter(Border.BorderBrushProperty, Theme.Brush("#53A59E"), "Chrome"));
                template.Triggers.Add(hover);
            }
            var down = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            down.Setters.Add(new Setter(UIElement.OpacityProperty, .72));
            template.Triggers.Add(down);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .46));
            template.Triggers.Add(disabled);
            return template;
        }

        internal static Button Button(string title, Action onClick, bool primary = false, bool danger = false)
        {
            var button = new Button
            {
                Content = title, FontSize = 13, FontWeight = FontWeights.SemiBold,
                Foreground = primary ? Brushes.White : danger ? Danger : Ink,
                Background = primary ? Teal : Brushes.White,
                BorderBrush = primary ? Teal : Outline, BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 6, 12, 6), MinHeight = 34, Template = ButtonStyle,
                HorizontalContentAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand
            };
            AutomationProperties.SetName(button, title);
            button.Click += (s, e) => onClick();
            return button;
        }

        internal static Button Nav(string label, string glyph, bool selected, Action click)
        {
            var b = Button(label, click);
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var color = selected ? Teal : Ink;
            line.Children.Add(Icon(glyph, color));
            line.Children.Add(Text(label, 14, color, selected));
            b.Content = line;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Background = selected ? Tint : Brushes.Transparent;
            b.BorderBrush = Brushes.Transparent;
            b.MinHeight = 40;
            b.Margin = new Thickness(0, 1, 0, 1);
            return b;
        }

        internal static StackPanel Stack(params UIElement[] children)
        {
            var panel = new StackPanel();
            foreach (var child in children) if (child != null) panel.Children.Add(child);
            return panel;
        }

        internal static WrapPanel Actions(params FrameworkElement[] buttons)
        {
            var panel = new WrapPanel { Margin = new Thickness(0, 8, 0, -2) };
            foreach (var button in buttons)
            {
                if (button == null) continue;
                button.Margin = new Thickness(0, 3, 8, 3);
                panel.Children.Add(button);
            }
            return panel;
        }

        internal static Grid Row(UIElement content, FrameworkElement right)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(content);
            if (right != null)
            {
                Grid.SetColumn(right, 1);
                right.Margin = new Thickness(12, 0, 0, 0);
                right.VerticalAlignment = VerticalAlignment.Center;
                grid.Children.Add(right);
            }
            return grid;
        }

        internal static Border Card(params UIElement[] children)
        {
            return new Border { Background = Brushes.White, BorderBrush = Outline, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 15, 18, 15),
                Margin = new Thickness(0, 0, 0, 10), Child = Stack(children) };
        }

        internal static Border Badge(string value, bool active)
        {
            return new Border { Background = active ? Tint : Paper, CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 4, 9, 4), Child = Text(value, 12, active ? Teal : Muted, true) };
        }

        internal static TextBlock Heading(string text)
        {
            var label = Text(text, 15, Ink, true);
            label.Margin = new Thickness(0, 12, 0, 9);
            return label;
        }

        internal static CheckBox Check(string label, bool value, Action<bool> change = null)
        {
            var check = new CheckBox { Content = label, IsChecked = value, FontSize = 14, Foreground = Ink,
                Cursor = Cursors.Hand, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(5, 0, 0, 0), MinHeight = 30, VerticalAlignment = VerticalAlignment.Center };
            check.Click += (s, e) => change?.Invoke(check.IsChecked == true);
            return check;
        }

        internal static ComboBox Choice(IEnumerable<string> labels, int index, string name)
        {
            var control = new ComboBox { ItemsSource = labels, SelectedIndex = index, Padding = new Thickness(8, 5, 8, 5),
                MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, MaxDropDownHeight = 360 };
            AutomationProperties.SetName(control, name);
            return control;
        }

        internal static TextBox Input(string value, int length, string name)
        {
            var input = new TextBox { Text = value, Padding = new Thickness(7, 5, 7, 5), BorderBrush = Outline,
                VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 32, MaxLength = length };
            AutomationProperties.SetName(input, name);
            return input;
        }

        internal static void StartFile(string path)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Desktop Widgets"); }
        }

        internal static string Size(long bytes) => bytes < 1000 ? bytes + " B" :
            bytes < 1_000_000 ? (bytes / 1000.0).ToString("0.#") + " KB" :
            (bytes / 1_000_000.0).ToString("0.0") + " MB";
    }
}
