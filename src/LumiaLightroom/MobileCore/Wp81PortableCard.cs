// WP8.1 Luma projection of MobileCore-SDK PortableCard.cs.
// Only Luma's closed luma.photo/luma.preset types are accepted; canonical 2.1 is
// validated by the mechanically ported DynamicCardProtocol before projection.
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    public sealed class PortableCard
    {
        public const string Format = "MobileCore.Card.2.0";
        public const string Marker = "[MobileCore Card 2.0]\n";
        public string Title, Description, Type, Web, Link, Comment, Wire;
        public JObject Payload;

        public static bool TryParse(string text, MegaCardType expectedRegistration, out PortableCard result)
        {
            result = null;
            MegaCardEnvelope envelope;
            string error;
            if (!DynamicCardProtocol.TryParseCardEnvelope(text, expectedRegistration, out envelope, out error)) return false;
            if (expectedRegistration == null || envelope.SchemaVersion != "2.1" || envelope.AppId != expectedRegistration.AppId ||
                envelope.CardTypeId != expectedRegistration.CardTypeId || envelope.Payload == null ||
                envelope.Actions == null || envelope.Actions.Count == 0 || envelope.Actions.Count > 8)
                return false;
            if (envelope.CardTypeId != "luma.photo" && envelope.CardTypeId != "luma.preset") return false;
            var action = envelope.Actions[0];
            if (action == null || action.ActionId != "open" || action.Kind != "open_app" ||
                !LumiaLightroom.MobileCore.LumaSharePolicy.IsAllowedDeepLink(action.Uri,
                envelope.CardTypeId == "luma.photo" ? LumiaLightroom.MobileCore.LumaShareKind.Photo : LumiaLightroom.MobileCore.LumaShareKind.Preset,
                envelope.ContentRef == null ? null : envelope.ContentRef.ProviderContentId)) return false;
            result = new PortableCard
            {
                Wire = text, Title = envelope.FallbackTitle, Description = (string)envelope.Payload["description"] ?? "",
                Type = envelope.CardTypeId, Web = envelope.FallbackUrl, Link = action.Uri,
                Payload = envelope.Payload, Comment = ""
            };
            return true;
        }
    }
}
