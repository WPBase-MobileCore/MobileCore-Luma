using System.Threading;
using System.Threading.Tasks;
using System;

namespace LumiaLightroom.MobileCore
{
    public sealed class LumaShareContent
    {
        public LumaShareKind Kind { get; set; }
        public string ContentId { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string PreviewImageUrl { get; set; }
        public string FullImageUrl { get; set; }
        public string Resolution { get; set; }
        public string Author { get; set; }
        public string ParameterSummary { get; set; }
        public string OptionalPresetName { get; set; }
        /// <summary>For presets this is the validated PresetCodec JSON; never a local path.</summary>
        public string DetailsJson { get; set; }
        public string Message { get; set; }
        /// <summary>Portable photo upload input; null for preset shares. Never persisted in the card.</summary>
        public LumaMediaSource PhotoSource { get; set; }
        /// <summary>Optional rendered preset preview; never a raw camera original.</summary>
        public LumaMediaSource PreviewSource { get; set; }
    }

    public sealed class LumaPreparedShare
    {
        public Guid PreparationId { get; set; }
        public LumaShareContent Content { get; set; }
        public string WireCard { get; set; }
        public string CardTypeId { get; set; }
        public string TemplateVersion { get; set; }
        public string TemplateHash { get; set; }
    }

    public sealed class LumaShareDraft
    {
        public string ShareRef { get; set; }
        public string ShareEnvelopeJson { get; set; }
        public string WireCard { get; set; }
        public string Warning { get; set; }
    }

    public interface ILumaSocialService
    {
        /// <summary>Resolves registration, uploads a selected photo and builds a preview. Does not create a share.</summary>
        Task<LumaPreparedShare> PrepareAsync(LumaShareContent content, IProgress<int> uploadProgress,
            CancellationToken cancellationToken);
        /// <summary>Creates only a Social draft. Must be called from the explicit confirmation handler.</summary>
        Task<LumaShareDraft> CreateConfirmedDraftAsync(LumaPreparedShare preview, bool userConfirmed,
            CancellationToken cancellationToken);

        Task<LumaResolvedContent> ResolveSharedContentAsync(string shareRef, CancellationToken cancellationToken);
    }
}
