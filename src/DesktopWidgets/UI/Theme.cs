using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Controls;
using DesktopWidgets.Api;
using DesktopWidgets.Core;
using Microsoft.Win32;

namespace DesktopWidgets.UI
{
    internal static class Theme
    {
        internal static SolidColorBrush Brush(string rgb)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(rgb));
            brush.Freeze();
            return brush;
        }

        internal static bool DarkSystem()
        {
            try
            {
                return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1) is int value && value == 0;
            }
            catch (System.Security.SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static double Linear(byte channel)
        {
            double v = channel / 255.0;
            return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        }

        internal static Brush OnAccent(Color color)
        {
            var luminance = .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
            return luminance > .179 ? Brushes.Black : Brushes.White;
        }

        internal static void Apply(Border shell, Appearance look, bool editing, bool enter)
        {
            bool dark = look.Theme == "Dark" || (look.Theme == "System" && DarkSystem());
            var accent = Brush(look.Accent);
            var fg = Brush(dark ? "#F1F5FA" : "#182735");
            var bg = dark ? "#182431" : "#FFFFFF";
            shell.Background = look.Background == "Clear" ? Brushes.Transparent :
                Brush(look.Background == "Solid" ? bg : "#EB" + bg.Substring(1));
            shell.BorderBrush = Brush(dark ? "#3DFFFFFF" : "#2200263F");
            shell.BorderThickness = new Thickness(look.Border.Value ? 1 : 0);
            shell.CornerRadius = new CornerRadius(look.Radius.Value);
            shell.Effect = look.Shadow.Value ? new DropShadowEffect
            {
                BlurRadius = 12, ShadowDepth = 2, Color = Colors.Black, Opacity = .25, Direction = 270
            } : null;
            TextElement.SetFontFamily(shell, string.IsNullOrWhiteSpace(look.Font)
                ? SystemFonts.MessageFontFamily : new FontFamily(look.Font));
            TextElement.SetForeground(shell, fg);
            shell.Resources[WidgetResources.Foreground] = fg;
            shell.Resources[WidgetResources.Muted] = Brush(dark ? "#B3C1D0" : "#546476");
            shell.Resources[WidgetResources.Accent] = accent;
            shell.Resources[WidgetResources.OnAccent] = OnAccent(accent.Color);
            shell.Resources[WidgetResources.AccentTint] = Brush("#29" + look.Accent.Substring(1));
            double opacity = editing ? 1 : 1 - look.Transparency.Value / 100.0;
            shell.BeginAnimation(UIElement.OpacityProperty, null);
            shell.Opacity = opacity;
            if (enter && !editing && look.Animate.Value && SystemParameters.ClientAreaAnimation)
                shell.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, opacity, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop });
        }
    }
}
