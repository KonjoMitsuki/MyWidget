using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DesktopWidgets;
using DesktopWidgets.Api;
using DesktopWidgets.Core;
using DesktopWidgets.Services;

internal static class Program
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "WidgetsTest-" + Guid.NewGuid().ToString("N"));
    private static int assertions;

    private static void Check(bool condition, string note)
    {
        if (!condition) throw new Exception(note);
        assertions++;
    }

    private static void Fails<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { assertions++; return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static int Main(string[] args)
    {
        Directory.CreateDirectory(Root);
        try
        {
            TestDisplays();
            TestHistory();
            TestFiles();
            TestDiscovery();
            if (args.Length > 0) TestSample(args[0]);
            TestQuotas();
            TestStorageBoundaries();
            TestRefresh();
            TestNetwork().GetAwaiter().GetResult();
            Console.WriteLine("Core tests passed (" + assertions + " assertions)");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(Root, true); }
    }

    private static void TestDisplays()
    {
        var screen = new Display("surface", new Bounds(0, 60, 2400, 1500), 2, true);
        var left = new Display("desk", new Bounds(-1920, -40, 1920, 1080), 1, false);
        var both = new[] { left, screen };
        var pos = new Position { Monitor = "desk", X = 100, Y = 55, Width = 300, Height = 150 };
        var restored = pos.Restore(both);
        Check(restored.X == -1820 && restored.Y == 15 && restored.Height == 150, "negative monitor");
        Check(LayoutMath.Nearest(restored, both) == left, "best intersection");
        var rescued = pos.Restore(new[] { screen });
        Check(rescued.X == 200 && rescued.Y == 170 && rescued.Width == 600, "unplug and DPI");
        Check(pos.Restore(both).X == -1820 && pos.Monitor == "desk", "reconnect preserves preferred monitor");
        var changed = new Display("desk", left.Work, 1, false, "DISPLAY3");
        Check(pos.Restore(new[] { screen, changed }).X == -1820, "device number changed");
        var resize = new Bounds(-400, -300, 940, 460).ClipResize(screen.Work);
        Check(resize.X == 0 && resize.Y == 60 && resize.Right == 540 && resize.Bottom == 160,
            "resize at work-area edge preserves opposite corner");
        var outside = new Position { X = 1e6, Y = -1e6, Width = 3000 };
        var fit = outside.Restore(both);
        Check(fit.X == 0 && fit.Width == 2400 && fit.Y == 60, "rescue off-screen");
        var original = new Bounds(10, 25, 250, 201);
        var other = new Bounds(300, 400, 240, 160);
        Bounds Drag(Edges e, int dx, int dy, int grid = 0, bool align = false) =>
            LayoutMath.Drag(original, e, dx, dy, left, new[] { other }, grid, align);
        var snapped = Drag(Edges.Move, 38, 170, 8, true);
        Check(snapped.Right == 300 && snapped.Bottom == 400, "alignment wins over grid");
        snapped = Drag(Edges.Move, 10, 4, 8);
        Check((snapped.X - left.Work.X) % 8 == 0 && (snapped.Y - left.Work.Y) % 8 == 0, "grid origin");
        foreach (var h in new[] { Edges.Left, Edges.Right })
            foreach (var v in new[] { Edges.Top, Edges.Bottom })
            {
                var r = Drag(h | v, h == Edges.Left ? 900 : -900, v == Edges.Top ? 900 : -900);
                Check(r.Width == LayoutMath.MinWidth && r.Height == LayoutMath.MinHeight, "minimum");
                Check(h == Edges.Left ? r.Right == original.Right : r.X == original.X, "fixed x");
                Check(v == Edges.Top ? r.Bottom == original.Bottom : r.Y == original.Y, "fixed y");
            }
        var scaled = new Display("scaled", new Bounds(-300, 50, 1273, 897), 1.25, true);
        var random = new Random(72);
        for (int i = 0; i < 500; i++)
        {
            var raw = new Bounds(random.Next(-2000, 2000), random.Next(-2000, 2000),
                random.Next(240, 2000), random.Next(160, 1600));
            var rect = raw.Fit(scaled.Work);
            var back = Position.Save(raw, scaled).Restore(new[] { scaled });
            Check(rect.ToString() == back.ToString(), "fractional DPI round trip");
        }
    }

    private static Layout NewLayout() => new Layout { Items = { new Placement { PluginId = "sample" } } };

    private static void TestHistory()
    {
        var history = new LayoutHistory(NewLayout());
        history.Change(l => l.Items.Add(l.Items[0].Copy(true)));
        var list = history.Current.Items;
        list[0].Settings["count"] = "7";
        Check(list[0].InstanceId != list[1].InstanceId && list[1].Settings.Count == 0, "independent duplicate");
        Check(history.Step(false) && history.Current.Items.Count == 1 && history.CanRedo, "undo");
        Check(history.Current.Items[0].Settings["count"] == "7", "layout undo keeps new widget data");
        Check(history.Step(true) && history.Current.Items.Count == 2, "redo");
        var imported = history.Current.Copy();
        imported.Items[0].Settings["count"] = "44";
        history.Replace(imported);
        Check(history.Step(false) && history.Current.Items[0].Settings["count"] == "7", "undo import restores data");
        Check(history.Step(true) && history.Current.Items[0].Settings["count"] == "44", "redo import restores data");
        history.Step(false);
        history.Step(false);
        history.Change(l => l.Items[0].Locked = true);
        Check(!history.CanRedo && history.Current.Items[0].Locked, "new branch");
        Fails<InvalidDataException>(() => history.Change(l => l.Items[0].Position.X = double.NaN));
        Check(!double.IsNaN(history.Current.Items[0].Position.X), "atomic validation");
        Fails<InvalidDataException>(() => history.Change(l => l.Items.Add(l.Items[0])));
        Fails<InvalidDataException>(() => history.Change(l => l.Items[0].PluginId = "../file"));
        Fails<InvalidDataException>(() => history.Change(l => l.Look.Accent = "red"));
        Fails<InvalidDataException>(() => history.Change(l => l.Look.Radius = 33));
        Fails<InvalidDataException>(() => history.Change(l => l.Look.Font = "file:///external"));
        Fails<InvalidDataException>(() => history.Change(l => l.Items[0].Settings["a"] = new string('x', 8193)));
        var look = new Appearance { Theme = "Dark", Border = true, Radius = 11 };
        var resolved = look.Resolve(new Appearance { Border = false, Radius = 0 });
        Check(resolved.Theme == "Dark" && resolved.Border == false && resolved.Radius == 0, "partial override");
        for (int i = 0; i < 40; i++) history.Change(l => l.Grid = i);
        int steps = 0;
        while (history.Step(false)) steps++;
        Check(steps == 32, "bounded history");
    }

    private static void TestFiles()
    {
        var store = new SettingsStore(Root);
        var model = NewLayout();
        var item = model.Items[0];
        item.Settings["title"] = "サンプル\n\"1\"";
        item.ClickThrough = true;
        item.Look.Shadow = false;
        item.Look.Transparency = 100;
        store.Save("layout.json", model);
        var first = store.Load<Layout>("layout.json", Validation.CheckLayout);
        Check(first.Find(item.InstanceId).Settings["title"] == item.Settings["title"] &&
            first.Items[0].Look.Shadow == false && first.Items[0].Look.Transparency == 100 &&
            first.Items[0].ClickThrough, "UTF-8 layout round trip");
        var settings = new Preferences { BottomOnly = true, Shortcuts = true };
        settings.Trusted.Add("sample", new string('F', 64));
        store.Save("settings.json", settings);
        Check(store.Load<Preferences>("settings.json", Validation.CheckPreferences).Trusted.Count == 1,
            "preference round trip");
        var bom = Encoding.UTF8.GetPreamble().Concat(JsonFiles.Encode(settings)).ToArray();
        Check(JsonFiles.Parse<Preferences>(bom).Trusted.Count == 1, "Windows UTF-8 BOM");
        var path = Path.Combine(Root, "layout.json");
        Check(!File.ReadAllText(path).Contains("Trusted"), "trust never exported");
        model.Grid = 32;
        store.Save("layout.json", model);
        File.WriteAllText(path, "{oops");
        Fails<InvalidDataException>(() => JsonFiles.Read<Layout>(path, Validation.CheckLayout));
        var backup = store.Load<Layout>("layout.json", Validation.CheckLayout);
        Check(backup.Grid == 8 && store.Warnings.Count == 1, "backup recovery");
        store.Save("layout.json", backup);
        Check(JsonFiles.Read<Layout>(path + ".bak", Validation.CheckLayout).Grid == 8, "preserve last good backup");
        File.WriteAllText(path, "null");
        File.WriteAllText(path + ".bak", "{}");
        Check(store.Load<Layout>("layout.json", Validation.CheckLayout).Items.Count == 0, "both invalid");
        settings.Trusted.Clear();
        store.Save("settings.json", settings);
        File.WriteAllText(Path.Combine(Root, "settings.json"), "{oops");
        Check(store.Load<Preferences>("settings.json", Validation.CheckPreferences, false).Trusted.Count == 0,
            "corruption cannot restore a revoked approval");
        Fails<InvalidDataException>(() => JsonFiles.ReadBytes(path, 1));
        Fails<InvalidDataException>(() => Validation.CheckLayout(new Layout { Version = 2 }));
        Fails<InvalidDataException>(() => Validation.CheckLayout(new Layout { Grid = -7 }));
        Check(!Directory.EnumerateFiles(Root, "*.tmp").Any(), "no orphan temps");
    }

    private static void TestDiscovery()
    {
        var root = Path.Combine(Root, "Widgets");
        string Create(string name, string id, int api = 1, string dll = "Example.dll")
        {
            var path = Path.Combine(root, name);
            Directory.CreateDirectory(path);
            var info = new Manifest { Id = id, Name = "Example", Assembly = dll, ApiVersion = api, EntryType = "Foo" };
            JsonFiles.Write(Path.Combine(path, "manifest.json"), info, false);
            File.WriteAllBytes(Path.Combine(path, "Example.dll"), new byte[] { 42 });
            return path;
        }
        var good = Create("First", "example");
        Create("Other", "other", 2);
        Create("Escape", "escape", 1, "../Example.dll");
        Create("Device", "device", 1, "CON.dll");
        Create("Duplicate1", "dup");
        Create("Duplicate2", "dup");
        Directory.CreateDirectory(Path.Combine(root, "NoManifest"));
        var plugins = PluginEntry.Scan(root, 1);
        Check(plugins.Count == 7 && plugins.Count(p => p.Valid) == 1, "isolate invalid manifests");
        var plugin = plugins.Single(e => e.Valid);
        var prefs = new Preferences();
        Fails<InvalidDataException>(() => plugin.ApprovedImage(prefs));
        prefs.Trusted[plugin.Info.Id] = plugin.Fingerprint;
        Check(plugin.ApprovedImage(prefs)[0] == 42, "approval");
        prefs.Disabled.Add(plugin.Info.Id);
        Check(!plugin.Active(prefs), "type disabled");
        prefs.Disabled.Clear();
        File.WriteAllBytes(Path.Combine(good, "Example.dll"), new byte[] { 43 });
        Fails<InvalidDataException>(() => plugin.ApprovedImage(prefs));
        Check(!PluginEntry.Scan(root, 1).Single(p => p.Valid).Trusted(prefs), "DLL change revokes approval");
        File.WriteAllBytes(Path.Combine(good, "Example.dll"), new byte[] { 42 });
        File.AppendAllText(Path.Combine(good, "manifest.json"), "\n");
        Check(!PluginEntry.Scan(root, 1).Single(p => p.Valid).Trusted(prefs), "manifest change revokes approval");
        File.WriteAllText(Path.Combine(good, "manifest.json"), "{");
        Check(PluginEntry.Scan(root, 1).All(p => !p.Valid), "broken manifest isolated");
    }

    private sealed class SampleContext : IWidgetContext
    {
        public string InstanceId { get; } = Guid.NewGuid().ToString("N");
        public CancellationToken Lifetime => CancellationToken.None;
        public string GetSetting(string key, string fallback = null) => key == "count" ? "37" : fallback;
        public void SetSetting(string key, string value) => throw new NotSupportedException();
        public IWidgetCache Cache => throw new NotSupportedException();
        public IWidgetCredentials Credentials => throw new NotSupportedException();
        public IWidgetHttp Http => throw new NotSupportedException();
    }

    // Use the exact built DLL. No reference to Sample and no GUI initialization is needed.
    private static void TestSample(string sample)
    {
        var root = Path.Combine(Root, "Package");
        var copy = Directory.CreateDirectory(Path.Combine(root, "Sample")).FullName;
        foreach (var name in new[] { "Sample.dll", "manifest.json" })
            File.Copy(Path.Combine(sample, name), Path.Combine(copy, name));
        var entry = PluginEntry.Scan(root, WidgetResources.ApiVersion).Single();
        Check(entry.Valid && entry.Info.Id == "sample", "real manifest");
        var factory = new PluginFactory();
        var prefs = new Preferences();
        Fails<InvalidDataException>(() => factory.Create(entry, prefs));
        prefs.Trusted[entry.Info.Id] = entry.Fingerprint;
        using (var first = factory.Create(entry, prefs))
        using (var second = factory.Create(entry, prefs))
        {
            Check(first.Id == entry.Info.Id && first.Name == entry.Info.Name, "real plugin identity");
            Check(first is IWidgetSettings && first != second, "separate contracts");
            first.InitializeAsync(new SampleContext()).GetAwaiter().GetResult();
            first.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
            Fails<OperationCanceledException>(() => first.RefreshAsync(new CancellationToken(true)).GetAwaiter().GetResult());
            prefs.Trusted.Clear();
            Fails<InvalidDataException>(() => factory.Create(entry, prefs));
        }
        File.WriteAllBytes(Path.Combine(copy, "Sample.dll"), new byte[] { 1, 2, 3 });
        var broken = PluginEntry.Scan(root, WidgetResources.ApiVersion).Single();
        prefs.Trusted[broken.Info.Id] = broken.Fingerprint;
        Fails<BadImageFormatException>(() => factory.Create(broken, prefs));
        Check(!broken.Valid && entry.Valid, "isolate damaged binary");
    }

    private static void TestQuotas()
    {
        var time = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        string folder = Path.Combine(Root, "cache");
        var cache = new CacheStore(folder, 48, () => time);
        var minute = TimeSpan.FromMinutes(1);
        cache.Put("a", "k", new byte[] { 1 }, minute);
        cache.Put("b", "k", new byte[] { 2 }, minute);
        Check(cache.Get("a", "k")[0] == 1 && cache.Get("b", "k")[0] == 2, "scoped cache");
        cache.Put("c", "k", new byte[32], minute);
        Check(cache.Bytes <= 48 && cache.Get("a", "k") == null, "eviction counts headers");
        Fails<ArgumentOutOfRangeException>(() => cache.Put("x", "k", new byte[41], minute));
        Fails<InvalidDataException>(() => cache.Put("x", "../key", new byte[1], minute));
        time = time.AddMinutes(1);
        Check(cache.Get("c", "k") == null && cache.Bytes == 0, "cache expiry");
        cache.Put("c", "k", new byte[12], minute);
        time = time.AddDays(2);
        cache.Prune();
        Check(cache.Bytes == 0, "idle expiry");
        cache.Put("c", "k", new byte[12], minute);
        File.WriteAllText(Path.Combine(folder, "other.bin"), "keep");
        cache.Clear();
        Check(cache.Bytes == 0 && File.Exists(Path.Combine(folder, "other.bin")), "clear owned files only");
        var log = new EventLog(Root, 160);
        for (int i = 0; i < 25; i++) log.Write("test", new Exception("do not log this"));
        Check(log.Bytes > 160 && log.Bytes <= 320 && !File.ReadAllText(Path.Combine(Root, "events.log"))
            .Contains("do not log"), "bounded logs, no secrets");
    }

    private static void TestRefresh()
    {
        var now = DateTime.UtcNow;
        var policy = new RefreshPolicy(60);
        Check(policy.Due(false) == null, "not yet started");
        policy.Finish(now, true);
        Check(policy.Due(false) == now.AddMinutes(1) && policy.Due(true) == now.AddMinutes(3), "battery");
        policy.Finish(now, false);
        Check(policy.Due(false) == now.AddMinutes(2) && policy.LastSuccess == now, "backoff");
        policy.Finish(now, false);
        Check(policy.Due(false) == now.AddMinutes(4), "exponential backoff");
        policy.Finish(now, true);
        Check(policy.Failures == 0 && policy.Due(false) == now.AddMinutes(1), "reset");
        policy = new RefreshPolicy(0);
        policy.Finish(now, false);
        Check(policy.Due(true) == null, "manual only");
    }

    private static void TestStorageBoundaries()
    {
        var root = Directory.CreateDirectory(Path.Combine(Root, "boundaries")).FullName;
        var folder = Path.Combine(root, "Cache");
        var cache = new CacheStore(folder);
        var hour = TimeSpan.FromHours(1);
        cache.Put("a", "large", new byte[20_000_000 - sizeof(long)], hour);
        Check(cache.Bytes == 20_000_000, "production cache at limit");
        cache.Put("b", "new", new byte[120], hour);
        Check(cache.Bytes == 128 && cache.Get("a", "large") == null, "production cache evicts before writing");
        cache.Clear();
        var log = new EventLog(root);
        string current = Path.Combine(root, "events.log");
        for (int i = 0; i < 3; i++)
        {
            using (var full = File.Create(current)) full.SetLength(1_000_000);
            log.Write("rotate");
            Check(new FileInfo(current + ".1").Length == 1_000_000 && log.Bytes <= 2_000_000,
                "production log rollover");
        }
        Check(Directory.GetFiles(root, "events.log*").Length == 2, "two log generations");
    }

    private sealed class MockHttp : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Respond(request));
        }
    }

    private sealed class NonSeekable : MemoryStream
    {
        public override bool CanSeek => false;
        internal NonSeekable(int length) : base(new byte[length]) { }
    }

    private static async Task TestNetwork()
    {
        var uri = new Uri("https://example.invalid/test");
        var handler = new MockHttp();
        using (var client = new Network(handler))
        {
            handler.Respond = r =>
            {
                Check(r.Headers.Authorization?.Parameter == "test", "per-request token");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") };
            };
            var bytes = await client.GetAsync(uri, CancellationToken.None, "test");
            Check(Encoding.UTF8.GetString(bytes) == "ok", "HTTP success");
            Fails<ArgumentException>(() => client.GetAsync(new Uri("http://localhost/"),
                CancellationToken.None, null).GetAwaiter().GetResult());
            handler.Respond = r =>
            {
                Check(r.Headers.Authorization == null, "token not reused");
                return new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new ByteArrayContent(new byte[Network.MaxBytes + 1]) };
            };
            Fails<InvalidDataException>(() => client.GetAsync(uri, CancellationToken.None, null).GetAwaiter().GetResult());
            handler.Respond = r => new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StreamContent(new NonSeekable(Network.MaxBytes + 1)) };
            Fails<InvalidDataException>(() => client.GetAsync(uri, CancellationToken.None, null).GetAwaiter().GetResult());
            handler.Respond = r => new HttpResponseMessage(HttpStatusCode.Redirect);
            Fails<HttpRequestException>(() => client.GetAsync(uri, CancellationToken.None, null).GetAwaiter().GetResult());
            Fails<OperationCanceledException>(() => client.GetAsync(uri, new CancellationToken(true), null)
                .GetAwaiter().GetResult());
        }
    }
}
