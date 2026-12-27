using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LumiaLightroom.Services
{
    /// <summary>Social drafts only: preparation never publishes and confirmation creates one share_ref.</summary>
    public sealed class UwpSocialService : ILumaSocialService
    {
        private readonly LumaMobileCoreConfig _config;
        private readonly ILumaMediaUploader _uploader;
        private MobileCoreClient _client;
        private readonly Dictionary<Guid, DynamicCardBuilder> _prepared = new Dictionary<Guid, DynamicCardBuilder>();
        public UwpSocialService(LumaMobileCoreConfig config, ILumaMediaUploader uploader)
        {
            _config = config;
            _uploader = uploader;
        }
        public void Attach(MobileCoreClient client) { _client = client; }

        public async Task<LumaPreparedShare> PrepareAsync(LumaShareContent content,
            IProgress<int> uploadProgress, CancellationToken cancellationToken)
        {
            RequireEnabled();
            if (content == null) throw new ArgumentNullException("content");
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
            _prepared[id] = builder;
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
            DynamicCardBuilder builder;
            if (!_prepared.TryGetValue(preview.PreparationId, out builder))
                throw new InvalidOperationException("分享预览已失效，请重新预览。");
            _prepared.Remove(preview.PreparationId);
            return CreateCoreAsync(builder, preview.Content, preview.WireCard, cancellationToken);
        }

        private async Task<LumaShareDraft> CreateCoreAsync(DynamicCardBuilder builder, LumaShareContent content, string previewWire,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var published = await _client.PublishDynamicCardShareAsync(builder, "draft", "self",
                string.IsNullOrWhiteSpace(content.Message) ? null : content.Message, cancellationToken);
            ShareEnvelope envelope;
            if (published == null || published.Share == null ||
                !Regex.IsMatch(published.Share.ShareRef ?? "", @"\A[A-Za-z0-9_-]{32,128}\z", RegexOptions.CultureInvariant) ||
                !ShareEnvelope.TryParse(published.ShareEnvelopeJson, out envelope) ||
                envelope.SourceAppId != _config.ClientId || envelope.ShareRef != published.Share.ShareRef ||
                !string.Equals(published.WireCard, previewWire, StringComparison.Ordinal))
                throw new InvalidOperationException("服务端分享回执无效。");
            // This envelope was issued by PublishDynamicCardShareAsync from the server share_ref.
            // It is not a locally fabricated canonical 2.1 envelope.
            return new LumaShareDraft { ShareRef = envelope.ShareRef,
                ShareEnvelopeJson = published.ShareEnvelopeJson, WireCard = published.WireCard };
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
