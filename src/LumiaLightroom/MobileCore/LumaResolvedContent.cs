namespace LumiaLightroom.MobileCore
{
    /// <summary>Server-validated content resolved from a share_ref for cross-device open/import.</summary>
    public sealed class LumaResolvedContent
    {
        public LumaShareKind Kind { get; set; }
        public string ContentId { get; set; }
        public string ShareRef { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string DetailsJson { get; set; }
        public string PreviewImageUrl { get; set; }
        public string FullImageUrl { get; set; }
        public string Resolution { get; set; }
        public string Author { get; set; }
        public string ParameterSummary { get; set; }
        public string OptionalPresetName { get; set; }
    }
}
