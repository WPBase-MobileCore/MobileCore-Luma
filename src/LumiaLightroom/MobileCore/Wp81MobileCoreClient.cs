// WP8.1 subset of MobileCore-SDK MobileCoreClient/MegaClient used by Luma.
// Endpoint paths, OAuth retry semantics and service routing match the formal SDK.
using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    public sealed class Wp81MobileCoreClient : IDisposable
    {
        private readonly string _apiBase;
        private readonly HttpClient _http;
        public OAuthClient OAuth { get; private set; }
        public Wp81MobileCoreClient(string clientId, string redirectUri, string apiBaseUrl)
        {
            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(redirectUri) || string.IsNullOrWhiteSpace(apiBaseUrl))
                throw new ArgumentException("MobileCore client configuration is incomplete.");
            _apiBase = apiBaseUrl.TrimEnd('/');
            _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            _http.Timeout = TimeSpan.FromSeconds(30);
            OAuth = new OAuthClient(new OAuthSdkOptions
            {
                AuthorizationEndpoint = Origin(MobileService.OAuth, "/api/v2/oauth/authorize"),
                TokenEndpoint = Origin(MobileService.OAuth, "/api/v2/oauth/token"),
                RevokeEndpoint = Origin(MobileService.OAuth, "/api/v2/oauth/revoke"),
                UserInfoEndpoint = Origin(MobileService.OAuth, "/api/v2/oauth/userinfo"),
                ClientId = clientId,
                RedirectUri = redirectUri
            }, new Wp81OAuthHttpTransport(), new PasswordVaultTokenStore(clientId), new Wp81OAuthBrowserLauncher(), new PasswordVaultAuthorizationStore(clientId));
        }

        public Task LaunchSignInAsync(System.Collections.Generic.IEnumerable<string> scopes) { return OAuth.LaunchAuthorizationAsync(scopes); }
        public Task CompleteSignInAsync(Uri callback) { return OAuth.CompleteAuthorizationAsync(callback); }
        public Task SignOutAsync() { return OAuth.RevokeAsync(); }
        public Task<OAuthUserInfo> GetUserInfoAsync() { return OAuth.GetUserInfoAsync(); }

        public async Task<string> SendRawAsync(string method, string path, string body, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(path) || path[0] != '/' || path.StartsWith("//", StringComparison.Ordinal) ||
                path.IndexOf('\\') >= 0 || path.IndexOf('#') >= 0 || path.IndexOf('\r') >= 0 || path.IndexOf('\n') >= 0)
                throw new ArgumentException("Use a relative platform API path.", "path");
            var token = await OAuth.GetValidAccessTokenAsync();
            using (var response = await SendAsync(method, path, token, body, cancellationToken))
            {
                if ((int)response.StatusCode == 401)
                {
                    token = await OAuth.RetryUnauthorizedAsync(token);
                    using (var retried = await SendAsync(method, path, token, body, cancellationToken))
                        return await ReadResponseAsync(retried);
                }
                return await ReadResponseAsync(response);
            }
        }

        private static async Task<string> ReadResponseAsync(HttpResponseMessage response)
        {
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new MegaApiException((int)response.StatusCode, ReadErrorCode(text), "MobileCore API rejected the request.");
            if (text.Length > 262144) throw new InvalidOperationException("MobileCore response is too large.");
            return text;
        }

        private async Task<HttpResponseMessage> SendAsync(string method, string path, string token, string body, CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(new HttpMethod(method), new Uri(Origin(ServiceDirectory.Route(path), path))))
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            }
        }

        public async Task<T> SendAsync<T>(string method, string path, object body, CancellationToken cancellationToken)
        {
            var response = await SendRawAsync(method, path, body == null ? null : JsonConvert.SerializeObject(body), cancellationToken);
            return string.IsNullOrWhiteSpace(response) ? default(T) : JsonConvert.DeserializeObject<T>(response);
        }

        public async Task<MegaCardType> GetCardTypeAsync(string appId, string cardTypeId, CancellationToken cancellationToken)
        {
            return await GetCardTypeAsync(appId, cardTypeId, null, cancellationToken);
        }

        public async Task<MegaCardType> GetCardTypeAsync(string appId, string cardTypeId, string templateVersion, CancellationToken cancellationToken)
        {
            var path = "/api/v2/cards/" + Uri.EscapeDataString(appId) + "/" + Uri.EscapeDataString(cardTypeId) + "?protocol_version=2";
            if (!string.IsNullOrWhiteSpace(templateVersion)) path += "&template_version=" + Uri.EscapeDataString(templateVersion.Trim());
            var raw = await SendRawAsync("GET", path, null, cancellationToken);
            var registration = string.IsNullOrWhiteSpace(raw) ? null : JsonConvert.DeserializeObject<MegaCardType>(raw);
            if (registration != null) registration.RawTemplateJson = DynamicCardProtocol.ExtractRawJsonObjectProperty(raw, "template");
            return registration;
        }

        // Mechanical ports of MegaClient.RegisterContentAsync/CreateShareAsync/
        // ResolveShareAsync/RevokeShareAsync. Paths and protocol_version=2 are unchanged.
        public Task<JObject> RegisterContentAsync(MegaContentRegistration registration, CancellationToken cancellationToken)
        {
            if (registration == null) throw new ArgumentNullException("registration");
            return SendAsync<JObject>("PUT", "/api/v2/content", registration, cancellationToken);
        }

        public Task<MegaShareRecord> CreateShareAsync(MegaShareCreateRequest request, CancellationToken cancellationToken)
        {
            if (request == null) throw new ArgumentNullException("request");
            return SendAsync<MegaShareRecord>("POST", "/api/v2/shares", request, cancellationToken);
        }

        public async Task<MegaShareEnvelope> ResolveShareAsync(string shareRef, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(shareRef)) throw new ArgumentException("A share_ref is required.", "shareRef");
            var raw = await SendRawAsync("GET", "/api/v2/shares/" + Uri.EscapeDataString(shareRef) + "?protocol_version=2", null, cancellationToken);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var envelope = JsonConvert.DeserializeObject<MegaShareEnvelope>(raw);
            if (envelope != null) envelope.RawTemplateJson = DynamicCardProtocol.ExtractRawJsonObjectProperty(raw, "template");
            return envelope;
        }

        public Task RevokeShareAsync(string shareRef, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(shareRef)) throw new ArgumentException("A share_ref is required.", "shareRef");
            return SendRawAsync("DELETE", "/api/v2/shares/" + Uri.EscapeDataString(shareRef), null, cancellationToken);
        }

        public async Task<MegaPublishedCardShare> PublishDynamicCardShareAsync(DynamicCardBuilder builder, string channel, string audience, string message, CancellationToken cancellationToken)
        {
            var registration = builder.BuildContentRegistration();
            await SendAsync<JObject>("PUT", "/api/v2/content", registration, cancellationToken);
            var share = await SendAsync<MegaShareRecord>("POST", "/api/v2/shares", new MegaShareCreateRequest
            {
                ContentRef = registration.ContentRef, CardTypeId = registration.CardTypeId,
                Channel = string.IsNullOrWhiteSpace(channel) ? "draft" : channel,
                Audience = string.IsNullOrWhiteSpace(audience) ? registration.Audience : audience,
                Message = message, Actions = registration.Actions
            }, cancellationToken);
            if (share == null || string.IsNullOrWhiteSpace(share.ShareRef)) throw new InvalidOperationException("MobileCore did not return a share_ref.");
            var envelope = new JObject
            {
                ["schema_version"] = "2.0", ["source_app_id"] = registration.ContentRef.AppId,
                ["share_ref"] = share.ShareRef, ["fallback_title"] = registration.FallbackTitle,
                ["fallback_url"] = registration.FallbackUrl
            }.ToString(Formatting.None);
            return new MegaPublishedCardShare { ContentRef = registration.ContentRef, Share = share,
                ShareEnvelopeJson = envelope, WireCard = builder.BuildWire() };
        }

        private string Origin(MobileService service, string path)
        {
            return ServiceDirectory.Current.Origin(service, _apiBase) + path;
        }
        private static string ReadErrorCode(string body)
        {
            try
            {
                var json = JObject.Parse(body);
                var token = json["code"] ?? json["error"];
                var code = token == null ? null : token.ToString();
                return code != null && System.Text.RegularExpressions.Regex.IsMatch(code, @"\A[a-zA-Z0-9_-]{1,80}\z") ? code : "unknown";
            }
            catch { return "unknown"; }
        }
        public void Dispose() { OAuth.DisposeTransport(); _http.Dispose(); }
    }

    // Mechanical port of the SDK resolver envelope fields.
    public sealed class MegaShareDeepLink
    {
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("app_name")] public string AppName { get; set; }
        [JsonProperty("icon_url")] public string IconUrl { get; set; }
        [JsonProperty("protocol_uris")] public string[] ProtocolUris { get; set; }
        [JsonProperty("allowed_domains", NullValueHandling = NullValueHandling.Ignore)] public string[] AllowedDomains { get; set; }
        [JsonProperty("uri")] public string Uri { get; set; }
    }

    public sealed class MegaCardFallback
    {
        [JsonProperty("title")] public string Title { get; set; }
        [JsonProperty("source_app_id")] public string SourceAppId { get; set; }
        [JsonProperty("available")] public bool Available { get; set; }
        [JsonProperty("url")] public string Url { get; set; }
    }

    public sealed class MegaShareEnvelope
    {
        [JsonProperty("available")] public bool Available { get; set; }
        [JsonProperty("share")] public MegaShareRecord Share { get; set; }
        [JsonProperty("card")] public MegaCardEnvelope Card { get; set; }
        [JsonProperty("fallback")] public MegaCardFallback Fallback { get; set; }
        [JsonProperty("deep_link")] public MegaShareDeepLink DeepLink { get; set; }
        [JsonProperty("template", NullValueHandling = NullValueHandling.Ignore)] public JObject Template { get; set; }
        [JsonProperty("protocol_version", NullValueHandling = NullValueHandling.Ignore)] public int? ProtocolVersion { get; set; }
        [JsonProperty("cache_ttl_seconds", NullValueHandling = NullValueHandling.Ignore)] public int? CacheTtlSeconds { get; set; }
        [JsonIgnore] public string RawTemplateJson { get; set; }
    }
}
