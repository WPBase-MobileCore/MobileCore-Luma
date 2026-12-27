using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Security.Cryptography;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;
using Newtonsoft.Json;
using Windows.Storage.Streams;
using Windows.Web.Http;
using Windows.Web.Http.Headers;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// MobileCore Social resumable protocol: raw binary chunks, X-Chunk-Sha256,
    /// server-authoritative offset recovery and complete receipt. No Base64 payloads.
    /// </summary>
    public sealed class UwpResumableMediaUploader : ILumaMediaUploader
    {
        private const int MaximumChunk = 256 * 1024;
        private readonly HttpClient _http = new HttpClient(new Windows.Web.Http.Filters.HttpBaseProtocolFilter
        {
            AllowAutoRedirect = false,
            AllowUI = false
        });

        public async Task<LumaMediaUploadResult> UploadPhotoAsync(LumaMediaSource source,
            IProgress<int> progress, CancellationToken cancellationToken)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (progress != null) progress.Report(0);
            using (var stream = await source.OpenReadAsync(cancellationToken))
            {
                if (!stream.CanSeek || stream.Length != source.Length)
                    throw new InvalidDataException("Selected photo is not a stable seekable stream.");
                string digest;
                using (var sha = SHA256.Create()) digest = Hash(sha.ComputeHash(stream));
                stream.Position = 0;
                var runtime = MobileCoreRuntime.Current;
                await runtime.EnsureInitializedAsync();
                if (!runtime.Config.IsEnabled || runtime.Client == null)
                    throw new InvalidOperationException(runtime.Config.DisabledReason);
                var token = await runtime.Client.OAuth.GetValidAccessTokenAsync();
                var root = Endpoint("/api/v1/media/uploads");
                var state = await SendAsync<UploadState>(HttpMethod.Post, root, token,
                    JsonConvert.SerializeObject(new { kind = "image", fileName = source.FileName,
                        size = source.Length, sha256 = digest }), null, null, 0, cancellationToken);
                ValidateState(state, source.Length, null);
                var path = root + "/" + state.Id.ToString("D");
                try
                {
                    while (state.Offset < state.Size)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var offset = state.Offset;
                        var count = (int)Math.Min(state.ChunkBytes, state.Size - offset);
                        var bytes = new byte[count];
                        stream.Position = offset;
                        await ReadExactlyAsync(stream, bytes, count, cancellationToken);
                        string chunkHash;
                        using (var sha = SHA256.Create()) chunkHash = Hash(sha.ComputeHash(bytes));
                        try
                        {
                            var next = await SendAsync<UploadState>(HttpMethod.Put,
                                path + "?offset=" + offset.ToString(CultureInfo.InvariantCulture), token,
                                null, bytes, chunkHash, 0, cancellationToken);
                            ValidateState(next, source.Length, state.Id);
                            if (next.Offset < offset + count)
                                throw new InvalidDataException("Upload offset did not advance.");
                            state = next;
                        }
                        catch (LumaMediaHttpException error) when (error.StatusCode == 409)
                        {
                            state = await SendAsync<UploadState>(HttpMethod.Get, path, token, null, null, null, 0, cancellationToken);
                            ValidateState(state, source.Length, state.Id);
                        }
                        if (progress != null) progress.Report((int)(100L * state.Offset / state.Size));
                    }
                    var result = await SendAsync<MediaReceipt>(HttpMethod.Post, path + "/complete", token,
                        null, null, null, 0, cancellationToken);
                    if (result == null || result.Id == Guid.Empty || result.SizeBytes != source.Length ||
                        !string.Equals(result.Kind, "image", StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(result.ContentType, "image/jpeg", StringComparison.OrdinalIgnoreCase) ||
                        string.IsNullOrWhiteSpace(result.Url) || !DynamicCardProtocol.IsSafeHttpsUrl(result.Url, AllowedHosts))
                        throw new InvalidDataException("MobileCore 媒体完成回执无效。");
                    if (!string.IsNullOrWhiteSpace(result.ThumbnailUrl) &&
                        !DynamicCardProtocol.IsSafeHttpsUrl(result.ThumbnailUrl, AllowedHosts))
                        throw new InvalidDataException("MobileCore 缩略图地址无效。");
                    if (progress != null) progress.Report(100);
                    return new LumaMediaUploadResult { MediaId = result.Id.ToString("D"), Url = result.Url,
                        ThumbnailUrl = result.ThumbnailUrl, ContentType = result.ContentType, SizeBytes = result.SizeBytes };
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                    {
                        try { await SendAsync<object>(HttpMethod.Delete, path, token, null, null, null, 0, timeout.Token); }
                        catch (Exception) { /* Expiry cleans abandoned sessions; never retry a cancelled action. */ }
                    }
                    throw;
                }
            }
        }

        private async Task<T> SendAsync<T>(HttpMethod method, string url, string token, string json,
            byte[] bytes, string chunkHash, int attempt, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!DynamicCardProtocol.IsSafeHttpsUrl(url, AllowedHosts))
                throw new InvalidOperationException("MobileCore 上传地址未通过 HTTPS 白名单。");
            try
            {
                using (var request = new HttpRequestMessage(method, new Uri(url)))
                {
                    request.Headers.Authorization = new HttpCredentialsHeaderValue("Bearer", token);
                    if (json != null) request.Content = new HttpStringContent(json, Windows.Storage.Streams.UnicodeEncoding.Utf8, "application/json");
                    if (bytes != null)
                    {
                        request.Headers.TryAppendWithoutValidation("X-Chunk-Sha256", chunkHash);
                        var content = new HttpBufferContent(CryptographicBuffer.CreateFromByteArray(bytes));
                        content.Headers.ContentType = new HttpMediaTypeHeaderValue("application/octet-stream");
                        request.Content = content;
                    }
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        timeout.CancelAfter(TimeSpan.FromSeconds(90));
                        using (var response = await _http.SendRequestAsync(request).AsTask(timeout.Token))
                        {
                            var text = response.Content == null ? "" :
                                await response.Content.ReadAsStringAsync().AsTask(timeout.Token);
                            if (!response.IsSuccessStatusCode)
                                throw new LumaMediaHttpException((int)response.StatusCode, GetRetryDelay(response.Headers), text);
                            if (text.Length > 65536) throw new InvalidDataException("上传响应超过 64 KiB。");
                            return string.IsNullOrWhiteSpace(text) ? default(T) : JsonConvert.DeserializeObject<T>(text);
                        }
                    }
                }
            }
            catch (LumaMediaHttpException error) when (attempt < 3 && CanRetry(method) && IsTransient(error))
            {
                await DelayAsync(error.RetryAfter, attempt, cancellationToken);
                return await SendAsync<T>(method, url, token, json, bytes, chunkHash, attempt + 1, cancellationToken);
            }
            catch (Exception error) when (!(error is LumaMediaHttpException) && !cancellationToken.IsCancellationRequested && CanRetry(method))
            {
                if (attempt >= 3) throw;
                await Task.Delay(500 << attempt, cancellationToken);
                return await SendAsync<T>(method, url, token, json, bytes, chunkHash, attempt + 1, cancellationToken);
            }
        }

        private static readonly string[] AllowedHosts = { "mobilecore.win" };
        private static string Endpoint(string path)
        {
            var value = ServiceDirectory.Current.Origin(MobileService.Storage) + path;
            if (!DynamicCardProtocol.IsSafeHttpsUrl(value, AllowedHosts))
                throw new InvalidOperationException("MobileCore Storage 服务未通过 HTTPS 白名单。");
            return value;
        }
        private static bool IsTransient(LumaMediaHttpException error)
        {
            return error.StatusCode == 408 || error.StatusCode == 429 || error.StatusCode >= 500;
        }
        private static bool CanRetry(HttpMethod method)
        {
            // Session creation and complete are not documented as idempotent. Never
            // automatically duplicate them after an ambiguous transport failure.
            return !method.Equals(HttpMethod.Post);
        }
        private static TimeSpan? GetRetryDelay(Windows.Web.Http.Headers.HttpResponseHeaderCollection headers)
        {
            string value;
            int seconds;
            if (headers.TryGetValue("Retry-After", out value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds))
                return TimeSpan.FromSeconds(Math.Max(0, seconds));
            return null;
        }

        private static async Task DelayAsync(TimeSpan? retryAfter, int attempt, CancellationToken ct)
        {
            var seconds = 0;
            if (retryAfter != null)
            {
                try { seconds = Math.Max(0, (int)retryAfter.Value.TotalSeconds); }
                catch (Exception) { }
            }
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, seconds > 0 ? seconds : (500 << attempt) / 1000.0)), ct);
        }
        private static void ValidateState(UploadState state, long size, Guid? expectedId)
        {
            if (state == null || state.Id == Guid.Empty || state.Size != size ||
                (expectedId.HasValue && state.Id != expectedId.Value) ||
                state.ChunkBytes <= 0 || state.ChunkBytes > MaximumChunk ||
                state.Offset < 0 || state.Offset > size ||
                (state.Offset != size && state.Offset % state.ChunkBytes != 0))
                throw new InvalidDataException("MobileCore 上传会话状态无效。");
        }
        private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, int count, CancellationToken ct)
        {
            int read = 0;
            while (read < count)
            {
                ct.ThrowIfCancellationRequested();
                var next = await stream.ReadAsync(buffer, read, count - read, ct);
                if (next <= 0) throw new IOException("Selected photo changed while being uploaded.");
                read += next;
            }
        }
        private static string Hash(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var value in bytes) builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        private sealed class UploadState
        {
            [JsonProperty("id")] public Guid Id { get; set; }
            [JsonProperty("offset")] public long Offset { get; set; }
            [JsonProperty("size")] public long Size { get; set; }
            [JsonProperty("chunkBytes")] public uint ChunkBytes { get; set; }
            [JsonProperty("complete")] public bool Complete { get; set; }
        }
        private sealed class MediaReceipt
        {
            [JsonProperty("id")] public Guid Id { get; set; }
            [JsonProperty("kind")] public string Kind { get; set; }
            [JsonProperty("contentType")] public string ContentType { get; set; }
            [JsonProperty("sizeBytes")] public long SizeBytes { get; set; }
            [JsonProperty("url")] public string Url { get; set; }
            [JsonProperty("thumbnailUrl")] public string ThumbnailUrl { get; set; }
        }
    }

    internal sealed class LumaMediaHttpException : Exception
    {
        public int StatusCode { get; private set; }
        public TimeSpan? RetryAfter { get; private set; }
        public LumaMediaHttpException(int statusCode, TimeSpan? retryAfter, string body)
            : base("MobileCore 媒体上传失败（HTTP " + statusCode + "）。") { StatusCode = statusCode; RetryAfter = retryAfter; }
    }
}
