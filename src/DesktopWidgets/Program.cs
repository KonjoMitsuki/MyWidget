using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using DesktopWidgets.Core;
using DesktopWidgets.Desktop;
using DesktopWidgets.UI;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("WindowsTests")]

namespace DesktopWidgets
{
    internal sealed class Program : IDisposable
    {
        private readonly Application application;
        private WidgetManager manager;
        private Tray tray;
        private SettingsWindow settings;
        private ProbeWindow probe;
        private bool stopping;

        private Program(Application application) { this.application = application; }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Contains("--probe"))
                    return new Application().Run(new ProbeWindow());

                using (var guard = new Mutex(true, @"Local\DesktopWidgets.49383A93-B15F-4D34-8F8E", out bool first))
                {
                    if (!first) { Native.OpenExisting(); return 0; }
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    using (var host = new Program(app))
                    {
                        app.Startup += (s, e) => host.Start(args.Contains("--settings"));
                        app.DispatcherUnhandledException += host.Unhandled;
                        app.SessionEnding += (s, e) => host.Dispose();
                        return app.Run();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("起動できませんでした。\n" + ex.Message, "Desktop Widgets",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        private void Start(bool showSettings)
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            manager = new WidgetManager(root, SettingsStore.Open(root));
            tray = new Tray();
            tray.Invoked += Execute;
            manager.Changed += UpdateTray;
            manager.Warning += Warn;
            manager.ShowAppearance += id => ShowSettings(2, id);
            manager.Idle.Finished += () => ShowSettings(4);
            if (manager.Preferences.Shortcuts && !tray.SetShortcuts(true))
            {
                manager.Preferences.Shortcuts = false;
                manager.Store.Warnings.Add("他のアプリで使用中のキーがあるため、ショートカットをオフにしました。");
            }
            manager.Start();
            if (showSettings || manager.Count == 0 || !tray.Registered || manager.Store.Warnings.Count > 0)
                ShowSettings();
        }

        private void Execute(TrayCommand command)
        {
            if (stopping) return;
            switch (command)
            {
                case TrayCommand.Settings: ShowSettings(); break;
                case TrayCommand.Edit: manager.ToggleEdit(); break;
                case TrayCommand.Hide: manager.ToggleHidden(); break;
                case TrayCommand.Undo: manager.Step(false); break;
                case TrayCommand.Redo: manager.Step(true); break;
                case TrayCommand.Probe: ShowProbe(); break;
                case TrayCommand.Quit: Quit(); break;
                case TrayCommand.Shell:
                case TrayCommand.Theme:
                case TrayCommand.Display: manager.RequestReconnect(); break;
                case TrayCommand.Power: manager.Schedule(); manager.RequestReconnect(); break;
            }
        }

        private void UpdateTray()
        {
            tray.CanUndo = manager.History.CanUndo;
            tray.CanRedo = manager.History.CanRedo;
            tray.Hidden = manager.Hidden;
            tray.Editing = manager.Editing;
        }

        private void ShowSettings(int? page = null, string id = null)
        {
            if (stopping) return;
            manager.Idle.Cancel();
            if (settings == null)
            {
                settings = new SettingsWindow(manager, tray.SetShortcuts, ShowProbe, Quit);
                settings.Closed += (s, e) => settings = null;
                settings.Show();
            }
            if (page.HasValue) settings.Navigate(page.Value, id);
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Activate();
        }

        private void ShowProbe()
        {
            manager.Idle.Cancel();
            if (probe == null)
            {
                bool restore = !manager.Hidden, editing = manager.Editing;
                if (restore) manager.ToggleHidden();
                probe = new ProbeWindow();
                probe.Closed += (s, e) =>
                {
                    probe = null;
                    if (restore && !stopping && manager.Hidden)
                    {
                        if (editing) manager.ToggleEdit();
                        else manager.ToggleHidden();
                    }
                };
                probe.Show();
            }
            if (probe.WindowState == WindowState.Minimized) probe.WindowState = WindowState.Normal;
            probe.Activate();
        }

        private void Warn(string warning)
        {
            if (!stopping) MessageBox.Show(warning, "Desktop Widgets", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void Unhandled(object sender, DispatcherUnhandledExceptionEventArgs args)
        {
            if (stopping) return;
            args.Handled = true;
            manager?.Log.Write("dispatcher", args.Exception);
            Warn("処理を続けられないため終了します。\n" + args.Exception.GetType().Name +
                "\n設定とウィジェットを確認してください。");
            Quit(1);
        }

        private void Quit() => Quit(0);
        private void Quit(int code)
        {
            Dispose();
            application.Shutdown(code);
        }

        public void Dispose()
        {
            if (stopping) return;
            stopping = true;
            tray?.Dispose();
            manager?.Dispose();
        }
    }
}
