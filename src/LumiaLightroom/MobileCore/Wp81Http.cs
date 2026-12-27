// WP8.1 System.Net.Http adapters for the unchanged MegaApp.Sdk.Uwp OAuth contracts.
using System;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Windows.System;

namespace MegaApp.Sdk.Uwp
{
    public sealed class Wp81OAuthBrowserLauncher : IOAuthBrowserLauncher
    {
        public async Task<bool> LaunchAsync(Uri authorizationUri)
        {
            if (authorizationUri == null) throw new ArgumentNullException("authorizationUri");
            if (authorizationUri.Scheme != Uri.UriSchemeHttps || authorizationUri.UserInfo.Length != 0 || authorizationUri.Fragment.Length != 0)
                throw new ArgumentException("OAuth authorization must use HTTPS.", "authorizationUri");
            return await Launcher.LaunchUriAsync(authorizationUri);
        }
    }

    public sealed class Wp81OAuthHttpTransport : IOAuthHttpTransport, IDisposable
    {
        private readonly HttpClient _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        public Wp81OAuthHttpTransport() { _http.Timeout = TimeSpan.FromSeconds(16); }
        public async Task<string> PostJsonAsync(string url, string json) { return await SendAsync(HttpMethod.Post, url, json, null); }
        public async Task<string> GetJsonAsync(string url, string accessToken) { return await SendAsync(HttpMethod.Get, url, null, accessToken); }
        private async Task<string> SendAsync(HttpMethod method, string url, string json, string token)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
                throw new InvalidOperationException("OAuth endpoint is not an HTTPS origin.");
            using (var request = new HttpRequestMessage(method, uri))
            {
                if (token != null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead))
                {
                    var body = await response.Content.ReadAsStringAsync();
                    if (!response.IsSuccessStatusCode)
                        throw new OAuthClientException("oauth_http_error:" + (int)response.StatusCode + ":" + ReadErrorCode(body), "The OAuth endpoint rejected the request.");
                    if (body.Length > 262144) throw new InvalidOperationException("OAuth response is too large.");
                    return body;
                }
            }
        }
        private static string ReadErrorCode(string body)
        {
            try
            {
                var json = JObject.Parse(body);
                var token = json["code"] ?? json["error"];
                var code = token == null ? null : token.ToString();
                return code != null && Regex.IsMatch(code, @"\A[a-zA-Z0-9_-]{1,80}\z") ? code : "unknown";
            }
            catch { return "unknown"; }
        }
        public void Dispose() { _http.Dispose(); }
    }
}
