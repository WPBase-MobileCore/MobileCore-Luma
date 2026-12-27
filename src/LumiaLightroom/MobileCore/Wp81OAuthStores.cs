// WP8.1 ports of SDK IOAuthTokenStore/IOAuthAuthorizationStore/PasswordVault stores.
// Credential resources and payload fields intentionally match the official SDK.
using System;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Windows.Security.Credentials;
using Windows.Storage;

namespace MegaApp.Sdk.Uwp
{
    public interface IOAuthTokenStoreLock { Task<IDisposable> AcquireAsync(); }
    public interface IOAuthTokenStore
    {
        Task<OAuthTokenSet> LoadAsync();
        Task SaveAsync(OAuthTokenSet tokens);
        Task ClearAsync();
    }
    public interface IOAuthBrowserLauncher { Task<bool> LaunchAsync(Uri authorizationUri); }
    public interface IOAuthHttpTransport
    {
        Task<string> PostJsonAsync(string url, string json);
        Task<string> GetJsonAsync(string url, string accessToken);
    }
    public interface IOAuthAuthorizationStore
    {
        Task SaveAsync(PendingAuthorization authorization);
        Task<PendingAuthorization> LoadAsync();
        Task ClearAsync();
    }
    public sealed class PendingAuthorization
    {
        public PendingAuthorization(string state, string codeVerifier, string redirectUri, DateTimeOffset createdAtUtc)
        { State = state; CodeVerifier = codeVerifier; RedirectUri = redirectUri; CreatedAtUtc = createdAtUtc; }
        public string State { get; private set; }
        public string CodeVerifier { get; private set; }
        public string RedirectUri { get; private set; }
        public DateTimeOffset CreatedAtUtc { get; private set; }
    }

    public sealed class PasswordVaultTokenStore : IOAuthTokenStore, IOAuthTokenStoreLock
    {
        private const string UserName = "current-user";
        private readonly string _resource;
        public PasswordVaultTokenStore(string clientId)
        {
            if (string.IsNullOrWhiteSpace(clientId)) throw new ArgumentException("A client id is required.", "clientId");
            _resource = "MegaApp.Sdk." + clientId;
        }
        public async Task<IDisposable> AcquireAsync()
        {
            var path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "mobilecore-oauth.lock");
            for (var attempt = 0; ; attempt++)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException error) when ((error.HResult & 0xffff) == 32 && attempt < 100) { await Task.Delay(100); }
            }
        }
        public Task<OAuthTokenSet> LoadAsync()
        {
            PasswordCredential credential;
            try { credential = new PasswordVault().Retrieve(_resource, UserName); }
            catch (Exception error) when (unchecked((uint)error.HResult) == 0x80070490) { return Task.FromResult<OAuthTokenSet>(null); }
            credential.RetrievePassword();
            var payload = JsonConvert.DeserializeObject<TokenPayload>(credential.Password);
            return Task.FromResult(payload == null ? null : payload.ToTokenSet());
        }
        public Task SaveAsync(OAuthTokenSet tokens)
        {
            if (tokens == null) throw new ArgumentNullException("tokens");
            RemoveExisting();
            new PasswordVault().Add(new PasswordCredential(_resource, UserName, JsonConvert.SerializeObject(TokenPayload.FromTokenSet(tokens))));
            return Task.FromResult(0);
        }
        public Task ClearAsync() { RemoveExisting(); return Task.FromResult(0); }
        private void RemoveExisting()
        {
            try { var vault = new PasswordVault(); vault.Remove(vault.Retrieve(_resource, UserName)); }
            catch (Exception error) when (unchecked((uint)error.HResult) == 0x80070490) { }
        }
        private sealed class TokenPayload
        {
            public string AccessToken { get; set; }
            public string TokenType { get; set; }
            public int ExpiresIn { get; set; }
            public string RefreshToken { get; set; }
            public string Scope { get; set; }
            public string ConsentId { get; set; }
            public DateTimeOffset ExpiresAtUtc { get; set; }
            public static TokenPayload FromTokenSet(OAuthTokenSet tokens)
            {
                return new TokenPayload { AccessToken = tokens.AccessToken, TokenType = tokens.TokenType,
                    ExpiresIn = tokens.ExpiresIn, RefreshToken = tokens.RefreshToken, Scope = tokens.Scope,
                    ConsentId = tokens.ConsentId, ExpiresAtUtc = tokens.ExpiresAtUtc };
            }
            public OAuthTokenSet ToTokenSet()
            { return new OAuthTokenSet(AccessToken, TokenType, ExpiresIn, RefreshToken, Scope, ConsentId, ExpiresAtUtc); }
        }
    }

    public sealed class PasswordVaultAuthorizationStore : IOAuthAuthorizationStore
    {
        private const string UserName = "pending-authorization";
        private readonly string _resource;
        public PasswordVaultAuthorizationStore(string clientId)
        {
            if (string.IsNullOrWhiteSpace(clientId)) throw new ArgumentException("A client id is required.", "clientId");
            _resource = "MegaApp.Sdk.Authorization." + clientId;
        }
        public Task SaveAsync(PendingAuthorization authorization)
        {
            if (authorization == null) throw new ArgumentNullException("authorization");
            RemoveExisting();
            new PasswordVault().Add(new PasswordCredential(_resource, UserName, JsonConvert.SerializeObject(authorization)));
            return Task.FromResult(0);
        }
        public Task<PendingAuthorization> LoadAsync()
        {
            try
            {
                var credential = new PasswordVault().Retrieve(_resource, UserName);
                credential.RetrievePassword();
                return Task.FromResult(JsonConvert.DeserializeObject<PendingAuthorization>(credential.Password));
            }
            catch (Exception error) when (unchecked((uint)error.HResult) == 0x80070490) { return Task.FromResult<PendingAuthorization>(null); }
        }
        public Task ClearAsync() { RemoveExisting(); return Task.FromResult(0); }
        private void RemoveExisting()
        {
            try { var vault = new PasswordVault(); vault.Remove(vault.Retrieve(_resource, UserName)); }
            catch (Exception error) when (unchecked((uint)error.HResult) == 0x80070490) { }
        }
    }
}
