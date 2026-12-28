using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace DesktopWidgets.Api
{
    /// <summary>One object per placement. All lifecycle callbacks begin on the WPF UI thread.</summary>
    public interface IWidget : IDisposable
    {
        string Id { get; }
        string Name { get; }
        Task InitializeAsync(IWidgetContext context);
        FrameworkElement CreateView();
        Task RefreshAsync(CancellationToken token);
    }

    /// <summary>Optional. Return a fresh element each time the host opens the details panel.</summary>
    public interface IWidgetSettings
    {
        FrameworkElement CreateSettingsView();
    }

    public interface IWidgetContext
    {
        string InstanceId { get; }
        CancellationToken Lifetime { get; }
        string GetSetting(string key, string fallback = null);
        void SetSetting(string key, string value);
        IWidgetCache Cache { get; }
        IWidgetCredentials Credentials { get; }
        IWidgetHttp Http { get; }
    }

    public interface IWidgetCache
    {
        byte[] Read(string key);
        void Write(string key, byte[] data, TimeSpan lifetime);
        void Remove(string key);
    }

    public interface IWidgetCredentials
    {
        string Read(string key);
        void Write(string key, string secret);
        void Remove(string key);
    }

    public interface IWidgetHttp
    {
        Task<byte[]> GetAsync(Uri address, CancellationToken token, string bearerToken = null);
    }

    /// <summary>Brush keys for FrameworkElement.SetResourceReference.</summary>
    public static class WidgetResources
    {
        public const int ApiVersion = 1;
        public const string Foreground = "DesktopWidgets.Foreground";
        public const string Muted = "DesktopWidgets.Muted";
        public const string Accent = "DesktopWidgets.Accent";
        public const string OnAccent = "DesktopWidgets.OnAccent";
        public const string AccentTint = "DesktopWidgets.AccentTint";
    }
}
