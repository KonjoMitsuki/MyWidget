using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopWidgets.Services
{
    internal sealed class Network : IDisposable
    {
        internal const int MaxBytes = 4 * 1024 * 1024;
        private readonly Lazy<HttpClient> client;

        internal Network(HttpMessageHandler handler = null)
        {
            client = new Lazy<HttpClient>(() => new HttpClient(handler ??
                new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
                { Timeout = Timeout.InfiniteTimeSpan });
        }

        internal async Task<byte[]> GetAsync(Uri address, CancellationToken token, string bearer)
        {
            if (address == null || !address.IsAbsoluteUri || address.Scheme != Uri.UriSchemeHttps ||
                address.UserInfo.Length != 0)
                throw new ArgumentException("HTTPS の URL を指定してください。", nameof(address));
            using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var request = new HttpRequestMessage(HttpMethod.Get, address))
            {
                cancel.CancelAfter(TimeSpan.FromSeconds(25));
                if (!string.IsNullOrEmpty(bearer))
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                using (var response = await client.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    cancel.Token).ConfigureAwait(false))
                using (cancel.Token.Register(response.Dispose))
                {
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength > MaxBytes)
                        throw new InvalidDataException("応答が 4 MiB を超えました。");
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new MemoryStream())
                    {
                        var chunk = new byte[16384];
                        while (true)
                        {
                            int count = await stream.ReadAsync(chunk, 0, chunk.Length, cancel.Token).ConfigureAwait(false);
                            if (count == 0) break;
                            if (output.Length + count > MaxBytes)
                                throw new InvalidDataException("応答が 4 MiB を超えました。");
                            output.Write(chunk, 0, count);
                        }
                        cancel.Token.ThrowIfCancellationRequested();
                        return output.ToArray();
                    }
                }
            }
        }

        public void Dispose() { if (client.IsValueCreated) client.Value.Dispose(); }
    }
}
