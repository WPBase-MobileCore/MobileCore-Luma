using System;
using System.Text.RegularExpressions;

namespace LumiaLightroom.MobileCore
{
    public enum LumaShareKind { Photo, Preset }

    /// <summary>Strict, closed allowlist for Luma-originated deep links and web fallbacks.</summary>
    public static class LumaSharePolicy
    {
        public const string Protocol = "luma";
        public const string PhotoCardType = "luma.photo";
        public const string PresetCardType = "luma.preset";
        private const string ShareRefPattern = @"\A[A-Za-z0-9_-]{32,128}\z";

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
            return TryBuildDeepLink(kind, contentId, null, out deepLink);
        }

        public static bool TryBuildDeepLink(LumaShareKind kind, string contentId, string shareRef, out string deepLink)
        {
            deepLink = null;
            Guid id;
            if (!Guid.TryParseExact(contentId ?? "", "D", out id) || id == Guid.Empty) return false;
            if (shareRef != null && !Regex.IsMatch(shareRef, ShareRefPattern, RegexOptions.CultureInvariant)) return false;
            deepLink = "luma://" + (kind == LumaShareKind.Photo ? "photo/" : "preset/") + id.ToString("D");
            if (shareRef != null) deepLink += "?share_ref=" + Uri.EscapeDataString(shareRef);
            return true;
        }

        public static bool IsAllowedDeepLink(string value, LumaShareKind kind, string contentId)
        {
            Uri uri;
            LumaShareKind parsedKind;
            string parsedId;
            string shareRef;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) &&
                TryParseContentDeepLink(uri, out parsedKind, out parsedId, out shareRef) &&
                parsedKind == kind && string.Equals(parsedId, contentId, StringComparison.OrdinalIgnoreCase);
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
            LumaShareKind kind;
            string contentId;
            string shareRef;
            if (!TryParseContentDeepLink(uri, out kind, out contentId, out shareRef))
                return false;
            section = kind == LumaShareKind.Preset ? "presets" : "library";
            return true;
        }

        public static bool TryParseContentDeepLink(Uri uri, out LumaShareKind kind, out string contentId, out string shareRef)
        {
            kind = LumaShareKind.Photo;
            contentId = null;
            shareRef = null;
            if (uri == null || !string.Equals(uri.Scheme, Protocol, StringComparison.OrdinalIgnoreCase) ||
                uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || !uri.IsDefaultPort || uri.Segments.Length != 2)
                return false;
            if (string.Equals(uri.Host, "preset", StringComparison.OrdinalIgnoreCase)) kind = LumaShareKind.Preset;
            else if (!string.Equals(uri.Host, "photo", StringComparison.OrdinalIgnoreCase)) return false;
            Guid id;
            if (!Guid.TryParseExact(Uri.UnescapeDataString(uri.Segments[1]).TrimStart('/'), "D", out id) || id == Guid.Empty)
                return false;
            contentId = id.ToString("D");
            if (uri.Query.Length == 0) return true;
            string[] parts = uri.Query.TrimStart('?').Split('&');
            if (parts.Length != 1 || !parts[0].StartsWith("share_ref=", StringComparison.Ordinal)) return false;
            shareRef = Uri.UnescapeDataString(parts[0].Substring("share_ref=".Length));
            return Regex.IsMatch(shareRef, ShareRefPattern, RegexOptions.CultureInvariant);
        }

        public static string CardType(LumaShareKind kind)
        {
            return kind == LumaShareKind.Photo ? PhotoCardType : PresetCardType;
        }
    }
}
