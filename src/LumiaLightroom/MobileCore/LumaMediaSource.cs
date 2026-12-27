using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace LumiaLightroom.MobileCore
{
    /// <summary>Portable upload input. UWP adapts StorageFile with AsStreamForRead.</summary>
    public sealed class LumaMediaSource
    {
        private readonly Func<Task<Stream>> _open;
        public string FileName { get; private set; }
        public long Length { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        /// <summary>True only for a Luma-rendered output whose sensitive metadata was not copied.</summary>
        public bool MetadataStripped { get; private set; }
        public LumaMediaSource(string fileName, long length, Func<Task<Stream>> open,
            int width = 0, int height = 0, bool metadataStripped = false)
        {
            if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255 ||
                fileName.IndexOf('/') >= 0 || fileName.IndexOf('\\') >= 0 ||
                length <= 0 || length > 10 * 1024 * 1024 || open == null)
                throw new ArgumentException("Invalid photo source.", "fileName");
            FileName = fileName;
            Length = length;
            _open = open;
            Width = width;
            Height = height;
            MetadataStripped = metadataStripped;
        }
        public Task<Stream> OpenReadAsync(CancellationToken cancellationToken) { return _open(); }
    }
}
