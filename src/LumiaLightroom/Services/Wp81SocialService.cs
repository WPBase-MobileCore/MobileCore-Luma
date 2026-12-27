// WP8.1/C#6 port of the current UwpSocialService two-phase resolver/draft flow.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using LumiaLightroom.Models;
using MegaApp.Sdk.Uwp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LumiaLightroom.Services
{
    /// <summary>Preparation never publishes; confirmation creates one resolver and one Social draft.</summary>
    public sealed class Wp81SocialService : ILumaSocialService
    {
        private readonly LumaMobileCoreConfig _config;
        private readonly ILumaMediaUploader _uploader;
        private Wp81MobileCoreClient _client;
        private readonly Dictionary<Guid, PreparedShare> _prepared = new Dictionary<Guid, PreparedShare>();
        public Wp81SocialService(LumaMobileCoreConfig config, ILumaMediaUploader uploader)
        {
            _config = config;
            _uploader = uploader;
        }
        public void Attach(Wp81MobileCoreClient client) { _client = client; }

        public async Task<LumaPreparedShare> PrepareAsync(LumaShareContent content,
            IProgress<int> uploadProgress, CancellationToken cancellationToken)
        {
            RequireEnabled();
            if (content == null) throw new ArgumentNullException("content");
            if (content.Kind != LumaShareKind.Photo && content.Kind != LumaShareKind.Preset)
                throw new ArgumentException("不支持的分享内容类型。");
            if (string.IsNullOrWhiteSpace(content.Title) || content.Title.Length > 200 ||
                (content.Description ?? "").Length > 2000 || (content.Message ?? "").Length > 2000)
                throw new ArgumentException("分享标题或说明超出长度限制。");
            if ((content.DetailsJson ?? "").Length > 12000)
                throw new ArgumentException("分享 details 超过 12000 字符。");
            if ((content.Author ?? "").Length > 200 || (content.ParameterSummary ?? "").Length > 1000 ||
                (content.OptionalPresetName ?? "").Length > 200 || (content.Resolution ?? "").Length > 64)
                throw new ArgumentException("分享元数据超出长度限制。");
            string deepLink;
            if (!LumaSharePolicy.TryBuildDeepLink(content.Kind, content.ContentId, out deepLink))
                throw new ArgumentException("分享内容 id 必须是非空 GUID。");
            var cardType = LumaSharePolicy.CardType(content.Kind);
            var registration = await _client.GetCardTypeAsync(_config.ClientId, cardType,
                DynamicCardProtocol.SupportedProtocolVersion, null, cancellationToken);
            if (registration == null || registration.AppId != _config.ClientId || registration.CardTypeId != cardType)
                throw new InvalidOperationException("服务端未注册 " + cardType + "，请先完成开发者平台登记。");
            if (content.Kind == LumaShareKind.Photo)
            {
                // The preview image URL must come from the selected upload, not caller-supplied arbitrary URLs.
                content.PreviewImageUrl = null;
                content.FullImageUrl = null;
            }
            else content.FullImageUrl = null;
            var payload = new JObject
            {
                ["title"] = content.Title,
                ["description"] = content.Description ?? "",
                ["details"] = content.DetailsJson ?? ""
            };
            if (!string.IsNullOrWhiteSpace(content.Author)) payload["author"] = content.Author;
            if (!string.IsNullOrWhiteSpace(content.ParameterSummary)) payload["parameter_summary"] = content.ParameterSummary;
            if (!string.IsNullOrWhiteSpace(content.OptionalPresetName)) payload["optional_preset"] = content.OptionalPresetName;
            if (!string.IsNullOrWhiteSpace(content.Resolution)) payload["resolution"] = content.Resolution;
            if (content.Kind == LumaShareKind.Preset)
            {
                if (string.IsNullOrWhiteSpace(content.DetailsJson) || content.PhotoSource != null ||
                    string.IsNullOrWhiteSpace(content.Author) || string.IsNullOrWhiteSpace(content.ParameterSummary))
                    throw new ArgumentException("预设分享需要经过 PresetCodec 验证的 JSON、作者和参数摘要，且不能携带照片。");
                try
                {
                    JObject.Parse(content.DetailsJson, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                }
                catch (JsonReaderException)
                {
                    throw new ArgumentException("预设 DetailsJson 不是有效 JSON 对象。");
                }
            }
            if (content.Kind == LumaShareKind.Photo)
            {
                var source = content.PhotoSource;
                if (source == null) throw new InvalidOperationException("尚未选择照片。");
                if (!source.MetadataStripped)
                    throw new InvalidOperationException("为保护 EXIF 隐私，只能上传 Luma 重渲染并剥离敏感元数据的成品 JPEG，不能直接上传原图。");
                var media = await _uploader.UploadPhotoAsync(source, uploadProgress, cancellationToken);
                content.PreviewImageUrl = string.IsNullOrWhiteSpace(media.ThumbnailUrl) ? media.Url : media.ThumbnailUrl;
                content.FullImageUrl = media.Url;
                payload["preview_image_url"] = content.PreviewImageUrl;
                payload["full_image_url"] = media.Url;
                if (string.IsNullOrWhiteSpace(content.Resolution))
                    content.Resolution = source.Width > 0 && source.Height > 0 ?
                        source.Width + " × " + source.Height : "Luma 成品";
                payload["resolution"] = content.Resolution;
                payload["source"] = "Luma";
            }
            else if (content.PreviewSource != null)
            {
                if (!content.PreviewSource.MetadataStripped)
                    throw new InvalidOperationException("预设预览必须来自 Luma 重渲染的成品。");
                var media = await _uploader.UploadPhotoAsync(content.PreviewSource, uploadProgress, cancellationToken);
                content.PreviewImageUrl = media.Url;
                payload["preview_image_url"] = media.Url;
            }
            if (!string.IsNullOrWhiteSpace(content.PreviewImageUrl) &&
                !DynamicCardProtocol.IsSafeHttpsUrl(content.PreviewImageUrl, registration.AllowedDomains))
                throw new InvalidOperationException("预览图片不是注册策略允许的 HTTPS 地址。");
            var builder = DynamicCardBuilder.ForRegistration(registration, content.ContentId)
                .WithPayload(payload)
                .WithFallback(content.Title, content.FullImageUrl)
                .WithAudience("self")
                .WithAction("open", "在 Luma 打开", deepLink, "open_app", true);
            if (content.Kind == LumaShareKind.Preset)
                builder.WithAction("import", "导入 Luma 预设", deepLink, "open_app", true);
            if (!string.IsNullOrWhiteSpace(content.FullImageUrl))
            {
                if (!DynamicCardProtocol.IsSafeHttpsUrl(content.FullImageUrl, registration.AllowedDomains))
                    throw new InvalidOperationException("高清照片地址未通过注册策略校验。");
                builder.WithAction("web", "查看高清", content.FullImageUrl, "open_url", false);
            }
            var wire = builder.BuildWire();
            PortableCard portable;
            MegaCardEnvelope envelope;
            string error;
            if (!PortableCard.TryParse(wire, registration, out portable) || portable.Link != deepLink ||
                !DynamicCardProtocol.TryParseCardEnvelope(wire, registration, out envelope, out error))
                throw new InvalidOperationException("动态卡片校验失败：" + (error ?? "深链不匹配。"));
            var id = Guid.NewGuid();
            _prepared.Clear();
            _prepared[id] = new PreparedShare { Builder = builder, Registration = registration };
            return new LumaPreparedShare
            {
                PreparationId = id,
                Content = CloneContent(content),
                WireCard = wire,
                CardTypeId = cardType,
                TemplateVersion = registration.TemplateVersion,
                TemplateHash = registration.TemplateHash
            };
        }

        public Task<LumaShareDraft> CreateConfirmedDraftAsync(LumaPreparedShare preview, bool userConfirmed,
            CancellationToken cancellationToken)
        {
            RequireEnabled();
            if (!userConfirmed) throw new InvalidOperationException("用户尚未在分享预览中确认。");
            if (preview == null) throw new ArgumentNullException("preview");
            PreparedShare prepared;
            if (!_prepared.TryGetValue(preview.PreparationId, out prepared))
                throw new InvalidOperationException("分享预览已失效，请重新预览。");
            _prepared.Remove(preview.PreparationId);
            return CreateCoreAsync(prepared, preview.Content, cancellationToken);
        }

        private async Task<LumaShareDraft> CreateCoreAsync(PreparedShare prepared, LumaShareContent content,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var registration = prepared.Registration;
            var publicContent = prepared.Builder.BuildContentRegistration();
            publicContent.Audience = "public";
            await _client.RegisterContentAsync(publicContent, cancellationToken);
            string resolverRef = null;
            bool finalPublished = false;
            try
            {
                var resolver = await _client.CreateShareAsync(new MegaShareCreateRequest
                {
                    ContentRef = publicContent.ContentRef,
                    CardTypeId = publicContent.CardTypeId,
                    Channel = "system",
                    Audience = "public",
                    Actions = publicContent.Actions
                }, cancellationToken);
                if (resolver == null || !IsValidShareRef(resolver.ShareRef))
                    throw new InvalidOperationException("服务端内容解析 share 回执无效。");
                resolverRef = resolver.ShareRef;
                if (resolver.AppId != _config.ClientId || resolver.ContentRef == null ||
                    resolver.ContentRef.AppId != _config.ClientId ||
                    resolver.ContentRef.ProviderContentId != content.ContentId ||
                    resolver.CardTypeId != registration.CardTypeId || resolver.RevokedAtUtc.HasValue ||
                    !string.Equals(resolver.Channel, "system", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(resolver.Audience, "public", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("服务端内容解析 share 回执无效。");
                string resolverDeepLink;
                if (!LumaSharePolicy.TryBuildDeepLink(content.Kind, content.ContentId, resolverRef, out resolverDeepLink))
                    throw new InvalidOperationException("分享内容 id 无效。");
                var finalBuilder = DynamicCardBuilder.ForRegistration(registration, content.ContentId)
                    .WithPayload(publicContent.Payload)
                    .WithFallback(publicContent.FallbackTitle, publicContent.FallbackUrl)
                    .WithAudience("self")
                    .WithAction("open", "在 Luma 打开", resolverDeepLink, "open_app", true);
                if (content.Kind == LumaShareKind.Preset)
                    finalBuilder.WithAction("import", "导入 Luma 预设", resolverDeepLink, "open_app", true);
                if (!string.IsNullOrWhiteSpace(content.FullImageUrl))
                    finalBuilder.WithAction("web", "查看高清", content.FullImageUrl, "open_url", false);
                var finalWire = finalBuilder.BuildWire();
                MegaCardEnvelope finalCanonical;
                string finalError;
                if (!DynamicCardProtocol.TryParseCardEnvelope(finalWire, registration, out finalCanonical, out finalError))
                    throw new InvalidOperationException("最终分享卡片校验失败：" + (finalError ?? "无效卡片。"));
                var published = await _client.PublishDynamicCardShareAsync(finalBuilder, "draft", "self",
                    string.IsNullOrWhiteSpace(content.Message) ? null : content.Message, cancellationToken);
                ValidatePublishedShare(published, finalCanonical, registration);
                finalPublished = true;
                // PublishDynamicCardShareAsync registers the content as self. Restore the
                // public content snapshot so the system resolver remains usable cross-device;
                // the final share record itself stays draft/self.
                string warning = null;
                try
                {
                    var publicFinalContent = finalBuilder.BuildContentRegistration();
                    publicFinalContent.Audience = "public";
                    await _client.RegisterContentAsync(publicFinalContent, cancellationToken);
                }
                catch (Exception error)
                {
                    warning = "分享草稿已创建，但跨设备解析内容的公开快照恢复失败；本次分享可能无法跨设备打开。";
                    System.Diagnostics.Debug.WriteLine("Luma resolver snapshot restore failed: " + error.Message);
                }
                return new LumaShareDraft { ShareRef = published.Share.ShareRef,
                    ShareEnvelopeJson = published.ShareEnvelopeJson, WireCard = published.WireCard, Warning = warning };
            }
            catch
            {
                if (!finalPublished && resolverRef != null) await RevokeResolverBestEffortAsync(resolverRef);
                throw;
            }
        }

        private void ValidatePublishedShare(MegaPublishedCardShare published, MegaCardEnvelope expected,
            MegaCardType registration)
        {
            ShareEnvelope envelope;
            MegaCardEnvelope actual;
            string error;
            if (published == null || published.Share == null ||
                !Regex.IsMatch(published.Share.ShareRef ?? "", @"\A[A-Za-z0-9_-]{32,128}\z", RegexOptions.CultureInvariant) ||
                !ShareEnvelope.TryParse(published.ShareEnvelopeJson, out envelope) ||
                envelope.SourceAppId != _config.ClientId || envelope.ShareRef != published.Share.ShareRef ||
                published.Share.AppId != _config.ClientId || published.Share.RevokedAtUtc.HasValue ||
                !string.Equals(published.Share.Channel, "draft", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(published.Share.Audience, "self", StringComparison.OrdinalIgnoreCase) ||
                published.Share.ContentRef == null || published.Share.ContentRef.AppId != _config.ClientId ||
                published.Share.ContentRef.ProviderContentId != expected.ContentRef.ProviderContentId ||
                published.Share.ContentRef.ContentTypeId != expected.ContentRef.ContentTypeId ||
                published.Share.CardTypeId != expected.CardTypeId || published.ContentRef == null ||
                published.ContentRef.AppId != expected.ContentRef.AppId ||
                published.ContentRef.ProviderContentId != expected.ContentRef.ProviderContentId ||
                published.ContentRef.ContentTypeId != expected.ContentRef.ContentTypeId ||
                !DynamicCardProtocol.TryParseCardEnvelope(published.WireCard, registration, out actual, out error) ||
                !SameCanonicalContent(expected, actual))
                throw new InvalidOperationException("服务端分享回执无效。");
            // The SDK issued this envelope from the server share_ref; no local success is invented.
        }

        private static bool SameCanonicalContent(MegaCardEnvelope expected, MegaCardEnvelope actual)
        {
            if (expected == null || actual == null || expected.SchemaVersion != actual.SchemaVersion ||
                expected.AppId != actual.AppId || expected.CardTypeId != actual.CardTypeId ||
                expected.TemplateVersion != actual.TemplateVersion || expected.TemplateHash != actual.TemplateHash ||
                expected.FallbackTitle != actual.FallbackTitle || expected.FallbackUrl != actual.FallbackUrl ||
                expected.ContentRef == null || actual.ContentRef == null ||
                expected.ContentRef.AppId != actual.ContentRef.AppId ||
                expected.ContentRef.ContentTypeId != actual.ContentRef.ContentTypeId ||
                expected.ContentRef.ProviderContentId != actual.ContentRef.ProviderContentId ||
                !JToken.DeepEquals(expected.Payload, actual.Payload) ||
                expected.Actions == null || actual.Actions == null || expected.Actions.Count != actual.Actions.Count)
                return false;
            for (int i = 0; i < expected.Actions.Count; i++)
            {
                var left = expected.Actions[i];
                var right = actual.Actions[i];
                if (left == null || right == null || left.ActionId != right.ActionId || left.Label != right.Label ||
                    left.Kind != right.Kind || left.Uri != right.Uri ||
                    left.RequiresInstalledApp != right.RequiresInstalledApp || left.FallbackUrl != right.FallbackUrl) return false;
            }
            return true;
        }

        private async Task RevokeResolverBestEffortAsync(string resolverRef)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
            {
                try { await _client.RevokeShareAsync(resolverRef, timeout.Token); }
                catch (Exception) { /* Never replace the original publishing failure with cleanup failure. */ }
            }
        }

        public async Task<LumaResolvedContent> ResolveSharedContentAsync(string shareRef,
            CancellationToken cancellationToken)
        {
            RequireEnabled();
            if (!IsValidShareRef(shareRef)) throw new ArgumentException("share_ref 格式无效。", "shareRef");
            var raw = await _client.SendRawAsync("GET",
                "/api/v2/shares/" + Uri.EscapeDataString(shareRef) + "?protocol_version=" +
                DynamicCardProtocol.SupportedProtocolVersion.ToString(CultureInfo.InvariantCulture), null, cancellationToken);
            if (string.IsNullOrWhiteSpace(raw)) throw new InvalidOperationException("服务端分享响应为空。");
            JObject root;
            try { root = ParseRawObject(raw); }
            catch (JsonReaderException) { throw new InvalidOperationException("服务端分享响应不是有效 JSON。"); }
            var resolved = root.ToObject<MegaShareEnvelope>();
            var rawCard = root["card"] as JObject;
            if (resolved == null || !resolved.Available || resolved.Share == null || resolved.Card == null ||
                resolved.ProtocolVersion != DynamicCardProtocol.SupportedProtocolVersion ||
                !string.Equals(resolved.Share.ShareRef, shareRef, StringComparison.Ordinal) ||
                resolved.Share.AppId != _config.ClientId || resolved.Share.RevokedAtUtc.HasValue ||
                resolved.Share.ContentRef == null || resolved.Card.ContentRef == null ||
                resolved.Share.ContentRef.AppId != _config.ClientId ||
                resolved.Card.ContentRef.AppId != _config.ClientId ||
                resolved.Share.ContentRef.ProviderContentId != resolved.Card.ContentRef.ProviderContentId ||
                resolved.Share.ContentRef.ContentTypeId != resolved.Card.ContentRef.ContentTypeId ||
                resolved.Card.AppId != _config.ClientId)
                throw new InvalidOperationException("分享不存在、已撤销或应用身份不匹配。");
            bool systemResolver = string.Equals(resolved.Share.Channel, "system", StringComparison.OrdinalIgnoreCase);
            if (systemResolver ? !string.Equals(resolved.Share.Audience, "public", StringComparison.OrdinalIgnoreCase) :
                !(string.Equals(resolved.Share.Channel, "draft", StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(resolved.Share.Audience, "self", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("分享 channel/audience 不受支持。");
            var cardTypeId = resolved.Card.CardTypeId;
            LumaShareKind kind;
            if (cardTypeId == LumaSharePolicy.PhotoCardType) kind = LumaShareKind.Photo;
            else if (cardTypeId == LumaSharePolicy.PresetCardType) kind = LumaShareKind.Preset;
            else throw new InvalidOperationException("不是 Luma 支持的内容类型。");
            if (resolved.Share.CardTypeId != cardTypeId ||
                string.IsNullOrWhiteSpace(resolved.Card.ContentRef.ContentTypeId))
                throw new InvalidOperationException("分享的卡片或内容类型不匹配。");
            Guid contentId;
            if (!Guid.TryParseExact(resolved.Card.ContentRef.ProviderContentId ?? "", "D", out contentId) || contentId == Guid.Empty)
                throw new InvalidOperationException("分享内容 id 无效。");
            var registration = await _client.GetCardTypeAsync(_config.ClientId, cardTypeId,
                DynamicCardProtocol.SupportedProtocolVersion, resolved.Card.TemplateVersion, cancellationToken);
            if (registration == null || registration.AppId != _config.ClientId ||
                registration.CardTypeId != cardTypeId ||
                registration.TemplateVersion != resolved.Card.TemplateVersion ||
                registration.TemplateHash != resolved.Card.TemplateHash ||
                registration.ContentTypeId != resolved.Card.ContentRef.ContentTypeId)
                throw new InvalidOperationException("分享模板与服务端注册元数据不匹配。");
            if (rawCard == null) throw new InvalidOperationException("分享响应缺少原始 card 对象。");
            var canonicalJson = rawCard.ToString(Formatting.None);
            MegaCardEnvelope canonical;
            string error;
            if (!DynamicCardProtocol.TryParseCardEnvelope(canonicalJson, registration, out canonical, out error))
                throw new InvalidOperationException("分享卡片校验失败：" + (error ?? "无效卡片。"));
            var payload = canonical.Payload;
            if (payload == null) throw new InvalidOperationException("分享卡片缺少 payload。");
            string title = StringValue(payload, "title", 200, true);
            string description = StringValue(payload, "description", 2000, false);
            var actions = canonical.Actions ?? new List<MegaCardAction>();
            string expectedWebUrl = kind == LumaShareKind.Photo ?
                SafeContentUrl(payload, "full_image_url", registration, true) : null;
            ValidateResolvedActions(actions, kind, contentId.ToString("D"), registration, expectedWebUrl, !systemResolver);
            var result = new LumaResolvedContent
            {
                Kind = kind,
                ContentId = contentId.ToString("D"),
                ShareRef = shareRef,
                Title = title,
                Description = description,
                Resolution = StringValue(payload, "resolution", 64, false),
                Author = StringValue(payload, "author", 200, false),
                ParameterSummary = StringValue(payload, "parameter_summary", 1000, false),
                OptionalPresetName = StringValue(payload, "optional_preset", 200, false)
            };
            if (kind == LumaShareKind.Preset)
            {
                if (string.IsNullOrWhiteSpace(result.Author) || string.IsNullOrWhiteSpace(result.ParameterSummary))
                    throw new InvalidOperationException("预设分享缺少作者或参数摘要。");
                string details = StringValue(payload, "details", 12000, true);
                PresetDocument preset = PresetCodec.Deserialize(details);
                if (preset.Id != result.ContentId)
                    throw new InvalidOperationException("预设 details.id 与分享内容 id 不匹配。");
                result.DetailsJson = details;
                result.PreviewImageUrl = SafeContentUrl(payload, "preview_image_url", registration, false);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(result.Resolution))
                    throw new InvalidOperationException("照片分享缺少分辨率。");
                result.DetailsJson = StringValue(payload, "details", 12000, false);
                result.PreviewImageUrl = SafeContentUrl(payload, "preview_image_url", registration, true);
                result.FullImageUrl = SafeContentUrl(payload, "full_image_url", registration, true);
                if (!string.Equals(StringValue(payload, "source", 16, true), "Luma", StringComparison.Ordinal))
                    throw new InvalidOperationException("照片来源不是 Luma。");
            }
            return result;
        }

        private static void ValidateResolvedActions(IEnumerable<MegaCardAction> actions, LumaShareKind kind,
            string contentId, MegaCardType registration, string expectedWebUrl, bool requireResolverRef)
        {
            bool open = false;
            bool import = false;
            bool web = false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var action in actions)
            {
                if (action == null) throw new InvalidOperationException("分享卡片包含空 action。");
                if (string.IsNullOrEmpty(action.ActionId) || !seen.Add(action.ActionId))
                    throw new InvalidOperationException("分享卡片包含重复或空 action_id。");
                if (action.ActionId == "open" || action.ActionId == "import")
                {
                    if (action.ActionId == "import" && kind != LumaShareKind.Preset)
                        throw new InvalidOperationException("照片分享包含无效的 import action。");
                    if (!string.Equals(action.Kind, "open_app", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Luma action 类型无效。");
                    ValidateResolverDeepLink(action.Uri, kind, contentId, requireResolverRef);
                    if (action.ActionId == "open") open = true; else import = true;
                }
                else if (action.ActionId == "web" && kind == LumaShareKind.Photo)
                {
                    if (!string.Equals(action.Kind, "open_url", StringComparison.OrdinalIgnoreCase) ||
                        !DynamicCardProtocol.IsSafeHttpsUrl(action.Uri, registration.AllowedDomains) ||
                        !string.Equals(action.Uri, expectedWebUrl, StringComparison.Ordinal))
                        throw new InvalidOperationException("照片网页 action 无效。");
                        web = true;
                    }
                    else throw new InvalidOperationException("分享包含未登记的动作。");
                }
            if (!open || (kind == LumaShareKind.Preset ? !import : !web))
                throw new InvalidOperationException("分享卡片缺少必要的 open/import/web action。");
        }

        private static void ValidateResolverDeepLink(string value, LumaShareKind kind, string contentId,
            bool requireResolverRef)
        {
            Uri uri;
            string expectedPath;
            if (!LumaSharePolicy.TryBuildDeepLink(kind, contentId, out expectedPath)) expectedPath = null;
            if (expectedPath == null || !Uri.TryCreate(value, UriKind.Absolute, out uri) ||
                uri.Scheme != "luma" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
                !string.Equals(uri.Host, kind == LumaShareKind.Photo ? "photo" : "preset", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath != "/" + contentId || (requireResolverRef && uri.Query.Length == 0))
                throw new InvalidOperationException("Luma 深链缺少有效的内容解析 share_ref。");
            if (uri.Query.Length == 0) return;
            if (!uri.Query.StartsWith("?share_ref=", StringComparison.Ordinal) || uri.Query.IndexOf('&') >= 0)
                throw new InvalidOperationException("Luma 深链的 share_ref 格式无效。");
            string nestedRef;
            try { nestedRef = Uri.UnescapeDataString(uri.Query.Substring("?share_ref=".Length)); }
            catch (Exception) { throw new InvalidOperationException("Luma 深链的 share_ref 格式无效。"); }
            if (!IsValidShareRef(nestedRef))
                throw new InvalidOperationException("Luma 深链的 share_ref 格式无效。");
        }

        private static string SafeContentUrl(JObject payload, string field, MegaCardType registration, bool required)
        {
            JToken token;
            string value = null;
            if (payload.TryGetValue(field, out token) && token.Type == JTokenType.String) value = (string)token;
            if (string.IsNullOrWhiteSpace(value))
            {
                if (required) throw new InvalidOperationException("分享缺少 HTTPS 媒体地址：" + field);
                return null;
            }
            if (!DynamicCardProtocol.IsSafeHttpsUrl(value, registration.AllowedDomains))
                throw new InvalidOperationException("分享媒体地址未通过 HTTPS 白名单：" + field);
            return value;
        }

        private static string StringValue(JObject payload, string field, int maximumLength, bool required)
        {
            JToken token;
            if (!payload.TryGetValue(field, out token) || token.Type != JTokenType.String)
            {
                if (required) throw new InvalidOperationException("分享缺少字段：" + field);
                return null;
            }
            var value = (string)token;
            if ((required && string.IsNullOrWhiteSpace(value)) || value.Length > maximumLength)
                throw new InvalidOperationException("分享字段无效：" + field);
            return value;
        }

        private static bool IsValidShareRef(string value)
        {
            return !string.IsNullOrEmpty(value) && Regex.IsMatch(value,
                @"\A[A-Za-z0-9_-]{32,128}\z", RegexOptions.CultureInvariant);
        }

        private static JObject ParseRawObject(string raw)
        {
            using (var textReader = new StringReader(raw))
            using (var jsonReader = new JsonTextReader(textReader)
            {
                DateParseHandling = DateParseHandling.None,
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            })
            {
                return JObject.Load(jsonReader);
            }
        }

        private sealed class PreparedShare
        {
            public DynamicCardBuilder Builder { get; set; }
            public MegaCardType Registration { get; set; }
        }

        private void RequireEnabled()
        {
            if (!_config.IsEnabled || _client == null)
                throw new InvalidOperationException(_config.DisabledReason ?? "MobileCore 在线服务未初始化。");
        }
        private static LumaShareContent CloneContent(LumaShareContent content)
        {
            return new LumaShareContent { Kind = content.Kind, ContentId = content.ContentId,
                Title = content.Title, Description = content.Description, PreviewImageUrl = content.PreviewImageUrl,
                DetailsJson = content.DetailsJson, Message = content.Message, PhotoSource = content.PhotoSource,
                PreviewSource = content.PreviewSource, FullImageUrl = content.FullImageUrl, Resolution = content.Resolution,
                Author = content.Author, ParameterSummary = content.ParameterSummary, OptionalPresetName = content.OptionalPresetName };
        }
    }
}
