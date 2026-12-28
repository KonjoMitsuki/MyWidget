using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using DesktopWidgets.Api;
using DesktopWidgets.Core;

namespace DesktopWidgets.Services
{
    internal sealed class WidgetContext : IWidgetContext, IWidgetCache, IWidgetCredentials, IWidgetHttp
    {
        private readonly string scope;
        private readonly CacheStore cache;
        private readonly Network network;
        private readonly Dispatcher dispatcher;
        private readonly Func<Placement> current;
        private readonly Action<Dictionary<string, string>> commit;

        public string InstanceId { get; }
        public CancellationToken Lifetime { get; }
        public IWidgetCache Cache => this;
        public IWidgetCredentials Credentials => this;
        public IWidgetHttp Http => this;

        internal WidgetContext(Placement item, CancellationToken lifetime, CacheStore cache, Network network,
            Func<Placement> current, Action<Dictionary<string, string>> commit)
        {
            InstanceId = item.InstanceId;
            scope = item.PluginId + "/" + item.InstanceId;
            Lifetime = lifetime;
            dispatcher = Dispatcher.CurrentDispatcher;
            this.cache = cache;
            this.network = network;
            this.current = current;
            this.commit = commit;
        }

        public string GetSetting(string key, string fallback = null)
        {
            Validation.CheckKey(key);
            return dispatcher.Invoke(() =>
            {
                Lifetime.ThrowIfCancellationRequested();
                return current().Settings.TryGetValue(key, out string value) ? value : fallback;
            }, DispatcherPriority.Send, Lifetime);
        }

        public void SetSetting(string key, string value)
        {
            Validation.CheckKey(key);
            dispatcher.Invoke(() =>
            {
                Lifetime.ThrowIfCancellationRequested();
                var settings = new Dictionary<string, string>(current().Settings);
                if (value == null) settings.Remove(key);
                else settings[key] = value;
                Validation.CheckSettings(settings);
                commit(settings);
            }, DispatcherPriority.Send, Lifetime);
        }

        byte[] IWidgetCache.Read(string key) { Lifetime.ThrowIfCancellationRequested(); return cache.Get(scope, key); }
        void IWidgetCache.Write(string key, byte[] data, TimeSpan lifetime)
        {
            Lifetime.ThrowIfCancellationRequested();
            cache.Put(scope, key, data, lifetime);
        }
        void IWidgetCache.Remove(string key) { Lifetime.ThrowIfCancellationRequested(); cache.Remove(scope, key); }

        private string Target(string key)
        {
            Lifetime.ThrowIfCancellationRequested();
            return Services.Credentials.Target(scope, key);
        }
        string IWidgetCredentials.Read(string key) => Services.Credentials.Read(Target(key));
        void IWidgetCredentials.Write(string key, string secret) => Services.Credentials.Write(Target(key), secret);
        void IWidgetCredentials.Remove(string key) => Services.Credentials.Remove(Target(key));

        public async Task<byte[]> GetAsync(Uri address, CancellationToken token, string bearerToken = null)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(Lifetime, token))
                return await network.GetAsync(address, linked.Token, bearerToken).ConfigureAwait(false);
        }
    }
}
