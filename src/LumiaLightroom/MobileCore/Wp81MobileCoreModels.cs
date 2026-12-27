// WP8.1 port of MobileCore-SDK MegaApiModels.cs (only fields used by the Luma adapter).
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    public sealed class MegaApiException : Exception
    {
        public int StatusCode { get; private set; }
        public string Code { get; private set; }
        public MegaApiException(int statusCode, string code, string message) : base(message)
        { StatusCode = statusCode; Code = code; }
    }

    public sealed class MegaContentRef
    {
        public MegaContentRef() { }
        public MegaContentRef(string appId, string contentTypeId, string providerContentId, Guid? ownerUserId = null)
        { AppId = appId; ContentTypeId = contentTypeId; ProviderContentId = providerContentId; OwnerUserId = ownerUserId; }
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("content_type_id")] public string ContentTypeId { get; set; }
        [JsonProperty("provider_content_id")] public string ProviderContentId { get; set; }
        [JsonProperty("owner_user_id", NullValueHandling = NullValueHandling.Ignore)] public Guid? OwnerUserId { get; set; }
    }

    public sealed class MegaCardAction
    {
        [JsonProperty("action_id")] public string ActionId { get; set; }
        [JsonProperty("label")] public string Label { get; set; }
        [JsonProperty("uri")] public string Uri { get; set; }
        [JsonProperty("requires_installed_app")] public bool RequiresInstalledApp { get; set; }
        [JsonProperty("kind", NullValueHandling = NullValueHandling.Ignore)] public string Kind { get; set; }
        [JsonProperty("fallback_url", NullValueHandling = NullValueHandling.Ignore)] public string FallbackUrl { get; set; }
    }

    public sealed class MegaCardEnvelope
    {
        [JsonProperty("schema_version")] public string SchemaVersion { get; set; }
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("template_version")] public string TemplateVersion { get; set; }
        [JsonProperty("template_hash")] public string TemplateHash { get; set; }
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
        [JsonProperty("fallback_title")] public string FallbackTitle { get; set; }
        [JsonProperty("fallback_url")] public string FallbackUrl { get; set; }
        [JsonProperty("actions")] public List<MegaCardAction> Actions { get; set; }
        [JsonProperty("issued_at")] public DateTimeOffset IssuedAtUtc { get; set; }
        [JsonProperty("expires_at")] public DateTimeOffset? ExpiresAtUtc { get; set; }
    }

    public sealed class MegaContentRegistration
    {
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("payload")] public JObject Payload { get; set; }
        [JsonProperty("fallback_title")] public string FallbackTitle { get; set; }
        [JsonProperty("fallback_url")] public string FallbackUrl { get; set; }
        [JsonProperty("actions")] public List<MegaCardAction> Actions { get; set; }
        [JsonProperty("audience")] public string Audience { get; set; }
    }

    public sealed class MegaShareCreateRequest
    {
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("channel")] public string Channel { get; set; }
        [JsonProperty("audience")] public string Audience { get; set; }
        [JsonProperty("recipient_user_ids", NullValueHandling = NullValueHandling.Ignore)] public Guid[] RecipientUserIds { get; set; }
        [JsonProperty("message", NullValueHandling = NullValueHandling.Ignore)] public string Message { get; set; }
        [JsonProperty("actions")] public List<MegaCardAction> Actions { get; set; }
    }

    public sealed class MegaShareRecord
    {
        [JsonProperty("share_ref")] public string ShareRef { get; set; }
        [JsonProperty("owner_user_id")] public Guid OwnerUserId { get; set; }
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("content_ref")] public MegaContentRef ContentRef { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("channel")] public string Channel { get; set; }
        [JsonProperty("audience")] public string Audience { get; set; }
        [JsonProperty("created_at")] public DateTimeOffset CreatedAtUtc { get; set; }
        [JsonProperty("revoked_at")] public DateTimeOffset? RevokedAtUtc { get; set; }
    }

    public sealed class MegaPublishedCardShare
    {
        public MegaContentRef ContentRef { get; set; }
        public MegaShareRecord Share { get; set; }
        public string ShareEnvelopeJson { get; set; }
        public string WireCard { get; set; }
    }

    public sealed class MegaCardActionPolicy
    {
        [JsonProperty("action_id")] public string ActionId { get; set; }
        [JsonProperty("kind")] public string Kind { get; set; }
        [JsonProperty("fallback_web")] public bool? FallbackWeb { get; set; }
        [JsonProperty("allowed_schemes", NullValueHandling = NullValueHandling.Ignore)] public string[] AllowedSchemes { get; set; }
        [JsonProperty("allowed_domains", NullValueHandling = NullValueHandling.Ignore)] public string[] AllowedDomains { get; set; }
    }

    // Mechanical equivalent of SDK MegaCardActionPolicyListConverter: registry accepts
    // legacy string kinds and v2 policy objects. Preserve both shapes on round trip.
    public sealed class MegaCardActionPolicyListConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) { return objectType == typeof(MegaCardActionPolicy[]); }
        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            var array = JArray.Load(reader);
            var policies = new List<MegaCardActionPolicy>();
            foreach (var token in array)
                policies.Add(token.Type == JTokenType.String ? new MegaCardActionPolicy { Kind = (string)token } : token.ToObject<MegaCardActionPolicy>(serializer));
            return policies.ToArray();
        }
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            var policies = (MegaCardActionPolicy[])value;
            if (policies == null) { writer.WriteNull(); return; }
            writer.WriteStartArray();
            foreach (var policy in policies)
            {
                if (policy == null) { writer.WriteNull(); continue; }
                if (string.IsNullOrEmpty(policy.ActionId) && !policy.FallbackWeb.HasValue && policy.AllowedSchemes == null && policy.AllowedDomains == null)
                    writer.WriteValue(policy.Kind);
                else JObject.FromObject(policy, serializer).WriteTo(writer);
            }
            writer.WriteEndArray();
        }
    }

    public sealed class MegaCardType
    {
        [JsonProperty("app_id")] public string AppId { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("icon_url")] public string IconUrl { get; set; }
        [JsonProperty("card_type_id")] public string CardTypeId { get; set; }
        [JsonProperty("content_type_id")] public string ContentTypeId { get; set; }
        [JsonProperty("display_name")] public string DisplayName { get; set; }
        [JsonProperty("template_version")] public string TemplateVersion { get; set; }
        [JsonProperty("template_hash")] public string TemplateHash { get; set; }
        [JsonProperty("template")] public JObject Template { get; set; }
        [JsonProperty("cache_ttl_seconds")] public int CacheTtlSeconds { get; set; }
        [JsonProperty("protocol_version")] public int ProtocolVersion { get; set; }
        [JsonProperty("status")] public string Status { get; set; }
        [JsonProperty("description", NullValueHandling = NullValueHandling.Ignore)] public string Description { get; set; }
        [JsonProperty("protocol_uris", NullValueHandling = NullValueHandling.Ignore)] public string[] ProtocolUris { get; set; }
        [JsonProperty("allowed_domains", NullValueHandling = NullValueHandling.Ignore)] public string[] AllowedDomains { get; set; }
        [JsonProperty("allowed_actions", NullValueHandling = NullValueHandling.Ignore)]
        [JsonConverter(typeof(MegaCardActionPolicyListConverter))] public MegaCardActionPolicy[] ActionPolicies { get; set; }
        [JsonIgnore] public string RawTemplateJson { get; set; }
    }

    // Exact SDK registry action discovery logic needed by DynamicCardProtocol.
    public static class StoreCard
    {
        internal const string SlugPattern = @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z";
        internal static bool TemplateContainsAction(JObject template, string actionId)
        {
            if (template == null || !System.Text.RegularExpressions.Regex.IsMatch(actionId ?? "", @"\A[a-z0-9][a-z0-9._-]{0,63}\z")) return false;
            var nodes = template["nodes"] as JArray;
            return nodes != null && NodesContainAction(nodes, actionId, 0);
        }
        private static bool NodesContainAction(JArray nodes, string actionId, int depth)
        {
            if (depth > 16) return false;
            foreach (var node in nodes)
            {
                var item = node as JObject;
                if (item == null) continue;
                if ((string)item["type"] == "action" && (string)item["action_id"] == actionId) return true;
                var children = item["children"] as JArray;
                if (children != null && NodesContainAction(children, actionId, depth + 1)) return true;
            }
            return false;
        }
    }
}
