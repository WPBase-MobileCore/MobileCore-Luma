using System;

namespace LumiaLightroom.MobileCore
{
    public enum LumaShareKind { Photo, Preset }

    /// <summary>Strict, closed allowlist for Luma-originated deep links and web fallbacks.</summary>
    public static class LumaSharePolicy
    {
        public const string Protocol = "luma";
        public const string PhotoCardType = "luma.photo";
        public const string PresetCardType = "luma.preset";

        public static bool IsAllowedRedirectUri(string value)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out uri) ||
                uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
                return false;
            if (uri.Scheme == "luma")
                return string.Equals(uri.Host, "auth", StringComparison.OrdinalIgnoreCase) &&
                    uri.AbsolutePath == "/callback" && uri.IsDefaultPort && uri.Query.Length == 0;
            return uri.Scheme == "https" && uri.IsDefaultPort && !uri.IsLoopback &&
                string.Equals(uri.Host, "luma.wpbase.org", StringComparison.OrdinalIgnoreCase) &&
                uri.AbsolutePath == "/auth/callback" && uri.Query.Length == 0;
        }

        public static bool TryBuildDeepLink(LumaShareKind kind, string contentId, out string deepLink)
        {
            deepLink = null;
            Guid id;
            if (!Guid.TryParseExact(contentId ?? "", "D", out id) || id == Guid.Empty) return false;
            deepLink = "luma://" + (kind == LumaShareKind.Photo ? "photo/" : "preset/") + id.ToString("D");
            return true;
        }

        public static bool IsAllowedDeepLink(string value, LumaShareKind kind, string contentId)
        {
            string expected;
            return TryBuildDeepLink(kind, contentId, out expected) &&
                string.Equals(value, expected, StringComparison.Ordinal);
        }

        public static bool TryGetActivationRoute(Uri uri, out string section, out bool isCallback)
        {
            section = null;
            isCallback = false;
            if (uri == null || !string.Equals(uri.Scheme, Protocol, StringComparison.OrdinalIgnoreCase) ||
                uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || !uri.IsDefaultPort)
                return false;
            if (string.Equals(uri.Host, "auth", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath == "/callback")
            {
                // OAuth code/state/error parameters are validated by OAuthPkce.ParseCallback,
                // including duplicate keys and exact state. Routing only fixes the endpoint.
                section = "account";
                isCallback = true;
                return true;
            }
            if (uri.Query.Length != 0) return false;
            if (uri.Segments.Length != 2) return false;
            Guid id;
            if (!Guid.TryParseExact(Uri.UnescapeDataString(uri.Segments[1]).TrimStart('/'), "D", out id) || id == Guid.Empty)
                return false;
            if (string.Equals(uri.Host, "preset", StringComparison.OrdinalIgnoreCase)) section = "presets";
            else if (string.Equals(uri.Host, "photo", StringComparison.OrdinalIgnoreCase)) section = "library";
            else return false;
            return true;
        }

        public static string CardType(LumaShareKind kind)
        {
            return kind == LumaShareKind.Photo ? PhotoCardType : PresetCardType;
        }
    }
}
