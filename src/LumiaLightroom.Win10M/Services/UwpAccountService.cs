using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;

namespace LumiaLightroom.Services
{
    public sealed class UwpAccountService : ILumaAccountService
    {
        private static readonly string[] Scopes = { "profile.read", "content.share", "offline_access" };
        private readonly LumaMobileCoreConfig _config;
        private MobileCoreClient _client;
        public bool IsEnabled { get { return _config.IsEnabled && _client != null; } }
        public string DisabledReason { get { return _config.DisabledReason; } }
        public UwpAccountService(LumaMobileCoreConfig config) { _config = config; }
        public void Attach(MobileCoreClient client) { _client = client; }

        public async Task<LumaAccountSnapshot> RestoreAsync(CancellationToken cancellationToken)
        {
            RequireEnabled();
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var user = await _client.GetUserInfoAsync();
                return Snapshot(user);
            }
            catch (OAuthClientException error) when (error.Code == "not_authenticated")
            {
                return new LumaAccountSnapshot();
            }
        }

        public async Task LaunchSignInAsync(CancellationToken cancellationToken)
        {
            RequireEnabled();
            cancellationToken.ThrowIfCancellationRequested();
            await _client.OAuth.CancelAuthorizationAsync();
            await _client.LaunchSignInAsync(Scopes);
        }

        public async Task<LumaAccountSnapshot> CompleteCallbackAsync(Uri callback, CancellationToken cancellationToken)
        {
            RequireEnabled();
            cancellationToken.ThrowIfCancellationRequested();
            // Reject unrelated activations before they can reach token exchange.
            if (!LumaSharePolicy.IsAllowedRedirectUri(_config.RedirectUri) || callback == null ||
                callback.Scheme != new Uri(_config.RedirectUri).Scheme ||
                !string.Equals(callback.Host, new Uri(_config.RedirectUri).Host, StringComparison.OrdinalIgnoreCase) ||
                callback.Port != new Uri(_config.RedirectUri).Port || callback.AbsolutePath != new Uri(_config.RedirectUri).AbsolutePath ||
                callback.Fragment.Length != 0 || callback.UserInfo.Length != 0)
                throw new InvalidOperationException("不是 Luma 授权的 MobileCore 登录回调。");
            await _client.CompleteSignInAsync(callback);
            return await RestoreAsync(cancellationToken);
        }

        public async Task SignOutAsync(CancellationToken cancellationToken)
        {
            RequireEnabled();
            cancellationToken.ThrowIfCancellationRequested();
            try { await _client.SignOutAsync(); }
            finally { /* RevokeAsync always clears durable credentials even when offline. */ }
        }

        public async Task<bool> RefreshServicesAsync(CancellationToken cancellationToken)
        {
            RequireEnabled();
            return await ServiceDirectory.RefreshAsync(cancellationToken);
        }

        public async Task<string> OpenAccountCenterAsync(string page, CancellationToken cancellationToken)
        {
            RequireEnabled();
            AccountPage selected;
            if (!Enum.TryParse(page ?? "", true, out selected)) selected = AccountPage.Overview;
            var result = await _client.Account.TryOpenAsync(selected, cancellationToken);
            return result == AccountOpenResult.Opened ? "已打开系统浏览器中的 MobileCore 账户中心。" :
                result == AccountOpenResult.NotPublished ? "该部署尚未发布账户中心页面。" :
                result == AccountOpenResult.BrowserUnavailable ? "系统浏览器不可用。" : "账户中心当前不可达。";
        }

        private void RequireEnabled()
        {
            if (!IsEnabled) throw new InvalidOperationException(_config.DisabledReason ?? "MobileCore 在线服务未初始化。");
        }

        private static LumaAccountSnapshot Snapshot(OAuthUserInfo user)
        {
            return new LumaAccountSnapshot
            {
                IsSignedIn = true,
                DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.UserName : user.DisplayName,
                UserName = user.UserName,
                Subject = user.Subject
            };
        }
    }
}
