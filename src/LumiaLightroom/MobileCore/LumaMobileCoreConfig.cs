using System;

namespace LumiaLightroom.MobileCore
{
    /// <summary>Portable configuration contract. Missing credentials disable only online features.</summary>
    public sealed class LumaMobileCoreConfig
    {
        public string ClientId { get; set; }
        public string RedirectUri { get; set; }
        public string ApiBaseUrl { get; set; }
        public string DeviceId { get; set; }
        public bool IsEnabled { get; set; }
        public string DisabledReason { get; set; }

        public static LumaMobileCoreConfig Disabled(string reason)
        {
            return new LumaMobileCoreConfig
            {
                ClientId = "",
                RedirectUri = "",
                ApiBaseUrl = "https://api.mobilecore.win",
                DeviceId = "luma-uwp",
                IsEnabled = false,
                DisabledReason = reason
            };
        }

        public void Validate()
        {
            IsEnabled = false;
            if (string.IsNullOrWhiteSpace(ClientId) || string.IsNullOrWhiteSpace(RedirectUri))
            {
                DisabledReason = "未配置 MobileCore ClientId/RedirectUri；在线账户与 Social 分享已禁用，本地编辑不受影响。";
                return;
            }
            if (ClientId != ClientId.Trim() || ClientId.Length > 64)
            {
                DisabledReason = "MobileCore ClientId 格式无效。";
                return;
            }
            foreach (var c in ClientId)
            {
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_'))
                {
                    DisabledReason = "MobileCore ClientId 只能包含小写字母、数字、点、横线和下划线。";
                    return;
                }
            }
            if (!LumaSharePolicy.IsAllowedRedirectUri(RedirectUri))
            {
                DisabledReason = "MobileCore RedirectUri 必须是 luma://auth/callback 或白名单 HTTPS 地址。";
                return;
            }
            Uri api;
            if (string.IsNullOrWhiteSpace(ApiBaseUrl))
            {
                ApiBaseUrl = "https://api.mobilecore.win";
            }
            if (!Uri.TryCreate(ApiBaseUrl, UriKind.Absolute, out api) || api.Scheme != "https" ||
                api.UserInfo.Length != 0 || api.Query.Length != 0 || api.Fragment.Length != 0 ||
                !api.IsDefaultPort || api.AbsolutePath != "/")
            {
                DisabledReason = "MobileCore ApiBaseUrl 必须是无路径、无凭据的 HTTPS 源。";
                return;
            }
            if (string.IsNullOrWhiteSpace(DeviceId)) DeviceId = "luma-uwp";
            if (DeviceId.Length > 64)
            {
                DisabledReason = "MobileCore DeviceId 超过 64 字符。";
                return;
            }
            DisabledReason = null;
            IsEnabled = true;
        }
    }
}
