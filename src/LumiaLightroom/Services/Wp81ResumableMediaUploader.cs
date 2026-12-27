using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;
using Newtonsoft.Json;

namespace LumiaLightroom.Services
{
    /// <summary>Official Social resumable media protocol: binary chunks, SHA256 and authoritative offsets.</summary>
    public sealed class Wp81ResumableMediaUploader : ILumaMediaUploader
    {
        private const int MaximumChunk = 256 * 1024;
        private readonly Wp81MobileCoreRuntime _runtime;
        private readonly HttpClient _http;
        public Wp81ResumableMediaUploader(Wp81MobileCoreRuntime runtime)
        {
            _runtime = runtime;
            _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        }

        public async Task<LumaMediaUploadResult> UploadPhotoAsync(LumaMediaSource source, IProgress<int> progress, CancellationToken cancellationToken)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (progress != null) progress.Report(0);
            using (var stream = await source.OpenReadAsync(cancellationToken))
            {
                if (!stream.CanSeek || stream.Length != source.Length) throw new InvalidDataException("Selected photo is not a stable seekable stream.");
                string digest;
                using (var sha = SHA256.Create()) digest = Hash(sha.ComputeHash(stream));
                stream.Position = 0;
                await _runtime.EnsureInitializedAsync();
                if (!_runtime.Config.IsEnabled || _runtime.Client == null) throw new InvalidOperationException(_runtime.Config.DisabledReason);
                var token = await _runtime.Client.OAuth.GetValidAccessTokenAsync();
                var root = Endpoint("/api/v1/media/uploads");
                var state = await SendAsync<UploadState>(HttpMethod.Post, root, token, JsonConvert.SerializeObject(new
                { kind = "image", fileName = source.FileName, size = source.Length, sha256 = digest }), null, null, 0, cancellationToken);
                ValidateState(state, source.Length, null);
                var path = root + "/" + state.Id.ToString("D");
                var uploadId = state.Id;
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
                            var next = await SendAsync<UploadState>(HttpMethod.Put, path + "?offset=" + offset.ToString(CultureInfo.InvariantCulture), token,
                                null, bytes, chunkHash, 0, cancellationToken);
                            ValidateState(next, source.Length, state.Id);
                            if (next.Offset < offset + count) throw new InvalidDataException("Upload offset did not advance.");
                            state = next;
                        }
                        catch (Wp81MediaHttpException error) when (error.StatusCode == 409)
                        {
                            state = await SendAsync<UploadState>(HttpMethod.Get, path, token, null, null, null, 0, cancellationToken);
                            ValidateState(state, source.Length, uploadId);
                        }
                        if (progress != null) progress.Report((int)(100L * state.Offset / state.Size));
                    }
                    var result = await SendAsync<MediaReceipt>(HttpMethod.Post, path + "/complete", token, null, null, null, 0, cancellationToken);
                    if (result == null || result.Id == Guid.Empty || result.SizeBytes != source.Length || string.IsNullOrWhiteSpace(result.Url) ||
                        !DynamicCardProtocol.IsSafeHttpsUrl(result.Url, AllowedHosts) ||
                        (!string.IsNullOrWhiteSpace(result.ThumbnailUrl) && !DynamicCardProtocol.IsSafeHttpsUrl(result.ThumbnailUrl, AllowedHosts)))
                        throw new InvalidDataException("MobileCore media receipt is invalid.");
                    if (progress != null) progress.Report(100);
                    return new LumaMediaUploadResult { MediaId = result.Id.ToString("D"), Url = result.Url, ThumbnailUrl = result.ThumbnailUrl,
                        ContentType = result.ContentType, SizeBytes = result.SizeBytes };
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                    {
                        try { await SendAsync<object>(HttpMethod.Delete, path, token, null, null, null, 0, timeout.Token); }
                        catch (Exception) { /* Session expiry cleans abandoned uploads. Never retry a cancelled user action. */ }
                    }
                    throw;
                }
            }
        }

        private async Task<T> SendAsync<T>(HttpMethod method, string url, string token, string json, byte[] bytes, string chunkHash, int attempt, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!DynamicCardProtocol.IsSafeHttpsUrl(url, AllowedHosts)) throw new InvalidOperationException("MobileCore upload URL failed HTTPS policy.");
            try
            {
                using (var request = new HttpRequestMessage(method, new Uri(url)))
                {
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                    if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                    if (bytes != null)
                    {
                        request.Headers.TryAddWithoutValidation("X-Chunk-Sha256", chunkHash);
                        request.Content = new ByteArrayContent(bytes);
                        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
                    }
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        timeout.CancelAfter(TimeSpan.FromSeconds(90));
                        using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                        {
                            var text = response.Content == null ? "" : await response.Content.ReadAsStringAsync();
                            if (!response.IsSuccessStatusCode) throw new Wp81MediaHttpException((int)response.StatusCode, response.Headers.RetryAfter, text);
                            if (text.Length > 65536) throw new InvalidDataException("Upload response exceeds 64 KiB.");
                            return string.IsNullOrWhiteSpace(text) ? default(T) : JsonConvert.DeserializeObject<T>(text);
                        }
                    }
                }
            }
            catch (Wp81MediaHttpException error) when (attempt < 3 && IsTransient(error))
            {
                await DelayAsync(error.RetryAfter, attempt, cancellationToken);
                return await SendAsync<T>(method, url, token, json, bytes, chunkHash, attempt + 1, cancellationToken);
            }
            catch (Exception error) when (!(error is Wp81MediaHttpException) && !cancellationToken.IsCancellationRequested)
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
            if (!DynamicCardProtocol.IsSafeHttpsUrl(value, AllowedHosts)) throw new InvalidOperationException("MobileCore Storage failed HTTPS policy.");
            return value;
        }
        private static bool IsTransient(Wp81MediaHttpException error) { return error.StatusCode == 408 || error.StatusCode == 429 || error.StatusCode >= 500; }
        private static async Task DelayAsync(HttpResponseHeaders headers, int attempt, CancellationToken ct)
        {
            var seconds = 0;
            if (headers != null && headers.RetryAfter != null)
            {
                var delta = headers.RetryAfter.Delta;
                if (delta.HasValue) seconds = Math.Max(0, (int)delta.Value.TotalSeconds);
                else
                {
                    var date = headers.RetryAfter.Date;
                    if (date.HasValue) seconds = Math.Max(0, (int)(date.Value - DateTimeOffset.UtcNow).TotalSeconds);
                }
            }
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, seconds > 0 ? seconds : (500 << attempt) / 1000.0)), ct);
        }
        private static void ValidateState(UploadState state, long size, Guid? expectedId)
        {
            if (state == null || state.Id == Guid.Empty || state.Size != size || (expectedId.HasValue && state.Id != expectedId.Value) ||
                state.ChunkBytes <= 0 || state.ChunkBytes > MaximumChunk || state.Offset < 0 || state.Offset > size ||
                (state.Offset != size && state.Offset % state.ChunkBytes != 0)) throw new InvalidDataException("MobileCore upload session is invalid.");
        }
        private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, int count, CancellationToken ct)
        {
            int read = 0;
            while (read < count)
            {
                ct.ThrowIfCancellationRequested();
                var next = await stream.ReadAsync(buffer, read, count - read, ct);
                if (next <= 0) throw new IOException("Selected photo changed while uploading.");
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
            [JsonProperty("contentType")] public string ContentType { get; set; }
            [JsonProperty("sizeBytes")] public long SizeBytes { get; set; }
            [JsonProperty("url")] public string Url { get; set; }
            [JsonProperty("thumbnailUrl")] public string ThumbnailUrl { get; set; }
        }
    }

    internal sealed class Wp81MediaHttpException : Exception
    {
        public int StatusCode { get; private set; }
        public System.Net.Http.Headers.HttpResponseHeaders RetryAfter { get; private set; }
        public Wp81MediaHttpException(int statusCode, System.Net.Http.Headers.HttpResponseHeaders retryAfter, string body)
            : base("MobileCore media upload failed (HTTP " + statusCode + ").") { StatusCode = statusCode; RetryAfter = retryAfter; }
    }
}
