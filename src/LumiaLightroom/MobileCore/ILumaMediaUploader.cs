using System;
using System.Threading;
using System.Threading.Tasks;

namespace LumiaLightroom.MobileCore
{
    public sealed class LumaMediaUploadResult
    {
        public string MediaId { get; set; }
        public string Url { get; set; }
        public string ThumbnailUrl { get; set; }
        public string ContentType { get; set; }
        public long SizeBytes { get; set; }
    }

    public interface ILumaMediaUploader
    {
        Task<LumaMediaUploadResult> UploadPhotoAsync(LumaMediaSource source,
            IProgress<int> progress, CancellationToken cancellationToken);
    }
}
