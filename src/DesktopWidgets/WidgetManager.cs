using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using DesktopWidgets.Api;
using DesktopWidgets.Core;
using DesktopWidgets.Desktop;
using DesktopWidgets.Services;
using DesktopWidgets.UI;

namespace DesktopWidgets
{
    internal sealed class WidgetManager : IDisposable
    {
        private const string LayoutFile = "layout.json", PreferencesFile = "settings.json";
        private readonly Dictionary<string, WidgetSession> live = new Dictionary<string, WidgetSession>();
        internal PluginFactory Factory { get; } = new PluginFactory();
        private readonly Dictionary<string, string> errors = new Dictionary<string, string>();
        private readonly DispatcherTimer save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        private readonly DispatcherTimer refresh = new DispatcherTimer();
        private readonly DispatcherTimer reconnect = new DispatcherTimer();
        private readonly DispatcherTimer maintenance = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        private bool dirtyLayout, dirtyPreferences, disposed, forceReconnect;
        private int retries;

        internal SettingsStore Store { get; }
        internal CacheStore Cache { get; }
        internal IdleMeasurement Idle { get; }
        internal Network Network { get; } = new Network();
        internal Services.EventLog Log { get; }
        internal LayoutHistory History { get; }
        internal Layout Layout => History.Current;
        internal Preferences Preferences { get; }
        internal string WidgetsPath { get; }
        internal List<PluginEntry> Catalog { get; private set; }
        internal List<Display> Displays { get; private set; }
        internal bool Editing { get; private set; }
        internal bool Hidden { get; private set; }
        internal bool Battery => Preferences.BatterySaver && Native.OnBattery;
        internal int Count => live.Count;
        internal event Action Changed;
        internal event Action<string> Warning;
        internal event Action<string> ShowAppearance;

        internal WidgetManager(string root, SettingsStore store)
        {
            Store = store;
            Log = new Services.EventLog(store.DirectoryPath);
            Cache = new CacheStore(Path.Combine(store.DirectoryPath, "Cache"));
            Idle = new IdleMeasurement(store.DirectoryPath);
            Idle.Failed += ex =>
            {
                Log.Write("measure", ex);
                Warning?.Invoke("待機時の測定結果を保存できませんでした。");
            };
            // An old backup must not silently re-authorize a revoked DLL.
            Preferences = store.Load<Preferences>(PreferencesFile, Validation.CheckPreferences, false);
            History = new LayoutHistory(store.Load<Layout>(LayoutFile, Validation.CheckLayout));
            WidgetsPath = Path.Combine(root, "Widgets");
            Catalog = PluginEntry.Scan(WidgetsPath, WidgetResources.ApiVersion);
            Displays = Native.Displays();
            save.Tick += (s, e) => Flush();
            refresh.Tick += (s, e) => Tick();
            reconnect.Tick += (s, e) => Reconnect();
            maintenance.Tick += (s, e) => Clean();
        }

        internal void Start()
        {
            Log.Write("start");
            Clean();
            maintenance.Start();
            Sync();
        }

        private void Clean()
        {
            try { Cache.Prune(); }
            catch (Exception ex) { Log.Write("cache cleanup", ex); }
        }

        internal void Rescan()
        {
            Catalog = PluginEntry.Scan(WidgetsPath, WidgetResources.ApiVersion);
            errors.Clear();
            Sync();
        }

        internal PluginEntry Plugin(string id) => Catalog.FirstOrDefault(p => p.Valid && p.Info.Id == id);
        internal WidgetSession Session(string id) => live.TryGetValue(id, out var value) ? value : null;
        internal string Title(Placement item) => string.IsNullOrWhiteSpace(item.Label)
            ? Plugin(item.PluginId)?.DisplayName ?? item.PluginId : item.Label;
        internal string Status(Placement item)
        {
            if (errors.TryGetValue(item.InstanceId, out string failure)) return failure;
            var plugin = Plugin(item.PluginId);
            if (plugin == null) return "DLL が見つからないか、読み込めません";
            if (!plugin.Trusted(Preferences)) return "信頼の確認が必要です";
            if (!plugin.Active(Preferences)) return "種類ごと無効";
            if (!item.Enabled) return "停止中";
            if (Hidden) return "非表示";
            return Session(item.InstanceId)?.Mode ?? "待機中";
        }

        internal void Trust(PluginEntry entry, bool trust)
        {
            if (!entry.Valid) return;
            if (trust) Preferences.Trusted[entry.Info.Id] = entry.Fingerprint;
            else Preferences.Trusted.Remove(entry.Info.Id);
            Preferences.Disabled.Remove(entry.Info.Id);
            SavePreferences();
            Sync();
        }

        internal void EnableType(PluginEntry entry, bool enabled)
        {
            Preferences.Disabled.Remove(entry.Info.Id);
            if (!enabled) Preferences.Disabled.Add(entry.Info.Id);
            SavePreferences();
            Sync();
        }

        internal void Add(PluginEntry entry)
        {
            if (!entry.Active(Preferences) || Displays.Count == 0) return;
            var display = LayoutMath.Primary(Displays);
            var info = entry.Info;
            int offset = (Layout.Items.Count % 9) * 28;
            var item = new Placement
            {
                PluginId = info.Id,
                Position = new Position
                {
                    Monitor = display.Id, Width = info.Width, Height = info.Height,
                    X = Math.Max(0, display.Work.Width / display.Scale - info.Width - 24 - offset),
                    Y = 24 + offset
                }
            };
            Hidden = false;
            Change(layout => layout.Items.Add(item));
        }

        internal void Command(string id, EditAction command)
        {
            if (Layout.Find(id) == null) return;
            switch (command)
            {
                case EditAction.Duplicate: Change(l => l.Items.Add(l.Find(id).Copy(true))); break;
                case EditAction.Remove: Change(l => l.Items.Remove(l.Find(id))); break;
                case EditAction.Lock: Change(l => l.Find(id).Locked = !l.Find(id).Locked); break;
                case EditAction.PassThrough: Change(l => l.Find(id).ClickThrough = !l.Find(id).ClickThrough); break;
                case EditAction.Appearance: ShowAppearance?.Invoke(id); break;
                case EditAction.Undo: Step(false); break;
                case EditAction.Redo: Step(true); break;
                case EditAction.Finish: ToggleEdit(); break;
            }
        }

        internal void Rescue()
        {
            if (Displays.Count == 0) return;
            var primary = LayoutMath.Primary(Displays);
            Change(layout =>
            {
                int index = 0;
                foreach (var item in layout.Items)
                {
                    var pos = item.Position;
                    pos.Monitor = primary.Id;
                    pos.X = 24 + (index % 9) * 28;
                    pos.Y = 24 + (index % 9) * 28;
                    index++;
                }
            });
        }

        internal IEnumerable<Bounds> Neighbors(string id) =>
            live.Values.Where(v => v.Id != id && v.Area.HasValue).Select(v => v.Area.Value);

        internal void ToggleEdit()
        {
            Editing = !Editing;
            Hidden = false;
            Sync();
        }

        internal void ToggleHidden()
        {
            Hidden = !Hidden;
            Editing = false;
            Sync();
        }

        internal void Change(Action<Layout> action)
        {
            var before = Layout;
            try
            {
                History.Change(next => { action(next); JsonFiles.Encode(next); });
                SaveLayout();
            }
            catch (InvalidDataException ex) { Warning?.Invoke(ex.Message); return; }
            Sync(before);
        }

        internal void Import(Layout next)
        {
            JsonFiles.Encode(next);
            var before = Layout;
            History.Replace(next);
            errors.Clear();
            SaveLayout();
            Sync(before);
        }

        internal void Step(bool forward)
        {
            var before = Layout;
            if (!History.Step(forward)) return;
            SaveLayout();
            Sync(before);
        }

        internal void SetSettings(string id, Dictionary<string, string> settings)
        {
            var item = Layout.Find(id);
            if (item == null) return;
            var prior = item.Settings;
            item.Settings = settings;
            try { JsonFiles.Encode(Layout); }
            catch { item.Settings = prior; throw; }
            SaveLayout();
        }

        private void SaveLayout()
        {
            dirtyLayout = true;
            save.Stop();
            save.Start();
        }

        internal void SavePreferences()
        {
            dirtyPreferences = true;
            Flush();
        }

        internal void Flush()
        {
            save.Stop();
            try
            {
                if (dirtyPreferences) { Store.Save(PreferencesFile, Preferences); dirtyPreferences = false; }
                if (dirtyLayout) { Store.Save(LayoutFile, Layout); dirtyLayout = false; }
            }
            catch (Exception ex)
            {
                Log.Write("save", ex);
                Warning?.Invoke("設定を保存できません。空き容量とフォルダーの書き込み権限を確認してください。");
            }
        }

        private void Sync(Layout before = null, bool reconnectAll = false)
        {
            if (disposed) return;
            foreach (var session in live.Values.ToArray())
            {
                var item = Layout.Find(session.Id);
                var old = before?.Find(session.Id);
                bool settingsChanged = old != null && item != null &&
                    (old.Settings.Count != item.Settings.Count || old.Settings.Except(item.Settings).Any());
                if (item == null || !item.Enabled || session.Plugin != Plugin(item.PluginId) ||
                    !session.Plugin.Active(Preferences) || settingsChanged)
                {
                    live.Remove(session.Id);
                    session.Dispose();
                }
            }
            foreach (var key in errors.Keys.Where(k => Layout.Find(k) == null).ToArray()) errors.Remove(key);
            if (Displays.Count == 0) RetryShell();
            else foreach (var item in Layout.Items.ToArray())
            {
                var plugin = Plugin(item.PluginId);
                if (!item.Enabled || plugin == null || !plugin.Active(Preferences)) continue;
                if (live.TryGetValue(item.InstanceId, out var session))
                {
                    try { session.Apply(reconnectAll); }
                    catch (Exception ex) { Failed(session, ex); }
                }
                else if (!Hidden)
                {
                    errors.Remove(item.InstanceId);
                    session = new WidgetSession(this, plugin, item.InstanceId);
                    live.Add(session.Id, session);
                    _ = session.StartAsync();
                }
            }
            Schedule();
            Changed?.Invoke();
        }

        internal void Failed(WidgetSession session, Exception error)
        {
            if (Session(session.Id) != session) return;
            Log.Write("disable " + session.Plugin.Info.Id, error);
            errors[session.Id] = "読み込みを停止しました（" + error.GetType().Name + "）";
            live.Remove(session.Id);
            session.Dispose();
            var item = Layout.Find(session.Id);
            if (item != null) item.Enabled = false;
            SaveLayout();
            Changed?.Invoke();
        }

        internal void Schedule()
        {
            refresh.Stop();
            if (disposed || Hidden) return;
            bool battery = Battery;
            DateTime? due = live.Values.Select(v => v.Due(battery)).Min();
            if (due == null) return;
            double delay = (due.Value - DateTime.UtcNow).TotalMilliseconds;
            refresh.Interval = TimeSpan.FromMilliseconds(Math.Max(20, Math.Min(delay, 3600000)));
            refresh.Start();
        }

        private void Tick()
        {
            refresh.Stop();
            bool battery = Battery;
            var now = DateTime.UtcNow;
            foreach (var session in live.Values.ToArray())
                if (session.Due(battery) <= now) _ = session.RefreshAsync();
            Schedule();
        }

        internal void RequestReconnect()
        {
            if (disposed) return;
            retries = 0;
            reconnect.Stop();
            reconnect.Interval = TimeSpan.FromMilliseconds(600);
            reconnect.Start();
        }

        internal void RetryShell()
        {
            if (disposed || retries >= 5 || reconnect.IsEnabled) return;
            reconnect.Interval = TimeSpan.FromSeconds(1 << retries++);
            reconnect.Start();
        }

        internal void PlacementChanged()
        {
            SavePreferences();
            forceReconnect = true;
            Reconnect();
        }

        private void Reconnect()
        {
            reconnect.Stop();
            var screens = Native.Displays();
            if (screens.Count == 0) { RetryShell(); return; }
            Displays = screens;
            var desktop = Preferences.BottomOnly ? IntPtr.Zero : Native.DesktopView();
            bool replace = forceReconnect || live.Values.Any(s => s.Active && s.Disconnected(desktop));
            forceReconnect = false;
            Sync(null, replace);
            if (desktop == IntPtr.Zero && !Preferences.BottomOnly) RetryShell();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            refresh.Stop();
            reconnect.Stop();
            maintenance.Stop();
            Idle.Dispose();
            foreach (var session in live.Values.ToArray()) session.Dispose();
            live.Clear();
            Flush();
            Network.Dispose();
            Log.Write("exit");
        }
    }
}
