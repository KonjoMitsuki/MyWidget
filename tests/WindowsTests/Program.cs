using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopWidgets;
using DesktopWidgets.Api;
using DesktopWidgets.Core;
using DesktopWidgets.Desktop;
using DesktopWidgets.Services;
using DesktopWidgets.UI;

// The test assembly also acts as an independently supplied, non-shipping plugin.
public sealed class Fixture : IWidget
{
    private IWidgetContext context;
    private readonly TextBlock view = new TextBlock { Text = "test" };
    public string Id => "fixture";
    public string Name => "Fixture";
    public Task InitializeAsync(IWidgetContext value) { context = value; return Task.CompletedTask; }
    public FrameworkElement CreateView() => view;
    public async Task RefreshAsync(CancellationToken token)
    {
        int count = int.Parse(context.GetSetting("calls", "0"));
        context.SetSetting("calls", (count + 1).ToString());
        await Task.Delay(200, token);
        context.SetSetting("completed", "1");
    }
    public void Dispose() { }
}

public sealed class Faulty : IWidget
{
    public string Id => "faulty";
    public string Name => "Faulty";
    public Task InitializeAsync(IWidgetContext value) => throw new InvalidOperationException("intentional");
    public FrameworkElement CreateView() => null;
    public Task RefreshAsync(CancellationToken token) => Task.CompletedTask;
    public void Dispose() { }
}

internal static class WindowsChecks
{
    private static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly string Temp = Path.Combine(Path.GetTempPath(), "DwChecks-" + Guid.NewGuid().ToString("N"));
    private static readonly string Report = Path.Combine(Root, "Results.txt");
    private static bool render;
    private static int exitCode = 1;

    [STAThread]
    public static int Main(string[] args)
    {
        render = args.Contains("--render") || args.Length == 0;
        File.WriteAllText(Report, "Windows " + Environment.OSVersion.Version + " x64=" + Environment.Is64BitProcess +
            Environment.NewLine, Encoding.UTF8);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (s, e) =>
        {
            e.Handled = true;
            Record("FAIL " + e.Exception);
            app.Shutdown(1);
        };
        app.Startup += async (s, e) =>
        {
            try
            {
                await Run(args);
                Record("PASS Windows integration");
                exitCode = 0;
            }
            catch (Exception error) { Record("FAIL " + error); }
            finally
            {
                if (Directory.Exists(Temp)) Directory.Delete(Temp, true);
                app.Shutdown(exitCode);
            }
        };
        return app.Run();
    }

    private static void Record(string line)
    {
        Console.WriteLine(line);
        File.AppendAllText(Report, line + Environment.NewLine, Encoding.UTF8);
    }

    private static void Check(bool pass, string name)
    {
        if (!pass) throw new InvalidOperationException(name);
        Record("ok " + name);
    }

    private static void Render(FrameworkElement element, string filename)
    {
        if (!render) return;
        element.UpdateLayout();
        int w = (int)Math.Ceiling(element.ActualWidth), h = (int)Math.Ceiling(element.ActualHeight);
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(Root, filename + ".png"))) encoder.Save(file);
    }

    private static void InstallFixture(string id, string type)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Temp, "Widgets", id)).FullName;
        File.Copy(typeof(Fixture).Assembly.Location, Path.Combine(folder, "Separate.dll"));
        JsonFiles.Write(Path.Combine(folder, "manifest.json"), new Manifest
        {
            Id = id, Name = id, EntryType = type, Assembly = "Separate.dll", ApiVersion = 1, RefreshSeconds = 5
        }, false);
    }

    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(60);
    }

    private static HwndSource[] Frames() => PresentationSource.CurrentSources.OfType<HwndSource>()
        .Where(x => x.RootVisual is WidgetFrame).ToArray();

    private static async Task Run(string[] args)
    {
        var data = new SettingsStore(Path.Combine(Temp, "Data"));
        var folder = Directory.CreateDirectory(Path.Combine(Temp, "Widgets", "Sample")).FullName;
        var sample = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ??
            Path.Combine(Root, "Widgets", "Sample");
        foreach (var file in new[] { "Sample.dll", "manifest.json" })
            File.Copy(Path.Combine(sample, file), Path.Combine(folder, file));
        InstallFixture("fixture", "Fixture");
        InstallFixture("faulty", "Faulty");
        string first;
        using (var manager = new WidgetManager(Temp, data))
        {
            manager.Preferences.BottomOnly = true;
            manager.Start();
            Check(manager.Catalog.Count == 3 && manager.Count == 0, "discovery without execution");
            var plugin = manager.Plugin("sample");
            Check(plugin != null, "sample manifest");
            manager.Trust(plugin, true);
            manager.Add(plugin);
            first = manager.Layout.Items.Single().InstanceId;
            await Settle();
            Check(manager.Count == 1 && Frames().Length == 1, "load Sample.dll " + manager.Status(manager.Layout.Items[0]));
            var source = Frames().Single();
            var frame = (WidgetFrame)source.RootVisual;
            int style = Native.GetWindowLongPtr(source.Handle, Native.ExStyle).ToInt32();
            Check((style & Native.ToolWindow) != 0 && (style & Native.NoActivate) != 0, "tool window / no activate");
            var view = (Viewbox)((Border)frame.Children[0]).Child;
            var plus = ((Grid)view.Child).Children.OfType<Grid>().Single().Children.OfType<Button>().First();
            plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(manager.Layout.Find(first).Settings["count"] == "1", "sample button");
            var editor = (DockPanel)manager.Session(first).CreateEditor();
            editor.Children.OfType<TextBox>().Single().Text = "Test";
            editor.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(manager.Layout.Find(first).Settings["heading"] == "Test", "optional settings view");
            await Task.Delay(200);
            Render(frame, "sample");
            manager.Command(first, EditAction.PassThrough);
            Check((Native.GetWindowLongPtr(source.Handle, Native.ExStyle).ToInt32() & Native.Transparent) != 0, "pass through");
            manager.ToggleEdit();
            Check((Native.GetWindowLongPtr(source.Handle, Native.ExStyle).ToInt32() & Native.Transparent) == 0, "edit recovery");
            await Settle();
            Render(frame, "editing");
            manager.ToggleEdit();
            manager.Command(first, EditAction.PassThrough);
            manager.Command(first, EditAction.Duplicate);
            var second = manager.Layout.Items.Last().InstanceId;
            plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(manager.Layout.Find(first).Settings["count"] == "2" &&
                manager.Layout.Find(second).Settings["count"] == "1", "isolated instances");
            manager.Change(l => l.Find(second).Look.Theme = "Dark");
            manager.Command(second, EditAction.Remove);
            manager.Step(false);
            Check(manager.Count == 2, "undo removal");
            manager.Step(true);
            Check(manager.Count == 1, "redo removal");
            manager.ToggleHidden();
            Check(!Native.IsWindowVisible(source.Handle), "hide");
            manager.ToggleHidden();
            Check(Native.IsWindowVisible(source.Handle), "show");
            var settings = new SettingsWindow(manager, b => true, () => { }, () => { });
            settings.Show();
            for (int index = 0; index < 8; index++)
            {
                settings.Navigate(index);
                await Settle();
                settings.UpdateLayout();
                if (index < 3) Render((FrameworkElement)settings.Content, "page-" + index);
                Record("ok page " + index);
            }
            settings.Navigate(2, first);
            await Settle();
            settings.Close();
            var fixture = manager.Plugin("fixture");
            manager.Trust(fixture, true);
            manager.Add(fixture);
            var id = manager.Layout.Items.Last().InstanceId;
            var session = manager.Session(id);
            Check(session != null && session.Refreshing, "external DLL refresh");
            await session.RefreshAsync();
            Check(manager.Layout.Find(id).Settings["calls"] == "1", "no overlapping refresh");
            manager.ToggleHidden();
            await Task.Delay(260);
            Check(!session.Refreshing && !manager.Layout.Find(id).Settings.ContainsKey("completed"), "cancel while hidden");
            manager.ToggleHidden();
            await Task.Delay(500);
            Check(manager.Layout.Find(id).Settings["completed"] == "1" && session.Policy.LastSuccess.HasValue, "resume");
            manager.EnableType(fixture, false);
            Check(manager.Count == 1, "disable type");
            var faulty = manager.Plugin("faulty");
            manager.Trust(faulty, true);
            manager.Add(faulty);
            Check(!manager.Layout.Items.Last().Enabled && manager.Session(first).Active, "isolate init failure");
            manager.Flush();
        }
        Check(Frames().Length == 0, "no leaked surfaces");
        using (var next = new WidgetManager(Temp, data))
        {
            next.Start();
            await Settle();
            Check(next.Count == 1 && next.Layout.Find(first).Settings["count"] == "2", "restart restores sample");
            next.Trust(next.Plugin("sample"), false);
            Check(next.Count == 0, "revoke");
        }
        if (args.Contains("--credentials"))
        {
            string key = Credentials.Target("test/" + Guid.NewGuid().ToString("N"), "dummy");
            try
            {
                Credentials.Write(key, "test-検証");
                Check(Credentials.Read(key) == "test-検証" && Credentials.ListTargets().Contains(key), "credential round trip");
            }
            finally { Credentials.Remove(key); }
            Check(Credentials.Read(key) == null, "credential cleanup");
        }
    }
}
