using System;
using System.IO;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using Microsoft.Graphics.Canvas;
using Windows.Storage.Streams;
using Windows.UI;

namespace LumiaLightroom.Services
{
    /// <summary>Renders the current edit to a metadata-free JPEG buffer for Social upload.</summary>
    public static class SharePhotoRenderer
    {
        public const int MaximumLongEdge = 2048;
        public const long MaximumPixels = 8L * 1000 * 1000;

        public static async Task<LumaRenderedPhoto> RenderCurrentAsync()
        {
            var session = PhotoSession.Current;
            CanvasBitmap source = await session.GetSourceBitmapAsync();
            if (source == null) throw new InvalidOperationException("没有可分享的图片。");

            var oriented = ImageProcessingService.GetOrientedSize(source, session.Adjust);
            double width = Math.Max(1, oriented.Width);
            double height = Math.Max(1, oriented.Height);
            double scale = Math.Min(1.0, MaximumLongEdge / Math.Max(width, height));
            long pixels = (long)(width * scale) * (long)(height * scale);
            if (pixels > MaximumPixels)
            {
                scale *= Math.Sqrt(MaximumPixels / (double)pixels);
            }
            int outWidth = Math.Max(1, (int)Math.Round(width * scale));
            int outHeight = Math.Max(1, (int)Math.Round(height * scale));
            var device = CanvasDevice.GetSharedDevice();
            using (var target = new CanvasRenderTarget(device, outWidth, outHeight, 96))
            {
                using (var drawing = target.CreateDrawingSession())
                {
                    drawing.Clear(Colors.Black);
                    ICanvasImage graph = ImageProcessingService.BuildGraph(
                        device, source, session.Adjust, session.SelectedLut, session.AutoFocusMask, previewFast: false);
                    var destination = new Windows.Foundation.Rect(0, 0, outWidth, outHeight);
                    var sourceRect = new Windows.Foundation.Rect(0, 0, width, height);
                    drawing.DrawImage(graph, destination, sourceRect, 1f, CanvasImageInterpolation.Linear);
                    ImageProcessingService.DrawLayers(device, drawing, session.Layers, 0, 0, outWidth, outHeight);
                }

                using (var stream = new InMemoryRandomAccessStream())
                {
                    await target.SaveAsync(stream, CanvasBitmapFileFormat.Jpeg, 0.90f);
                    var reader = new DataReader(stream.GetInputStreamAt(0));
                    await reader.LoadAsync((uint)stream.Size);
                    byte[] bytes = new byte[checked((int)stream.Size)];
                    reader.ReadBytes(bytes);
                    return new LumaRenderedPhoto
                    {
                        Bytes = bytes,
                        Width = outWidth,
                        Height = outHeight,
                        FileName = "luma-share-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + ".jpg",
                    };
                }
            }
        }
    }

    public sealed class LumaRenderedPhoto
    {
        public byte[] Bytes { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string FileName { get; set; }

        public LumaMediaSource ToMediaSource()
        {
            byte[] snapshot = (byte[])Bytes.Clone();
            return new LumaMediaSource(FileName, snapshot.Length,
                () => Task.FromResult<Stream>(new MemoryStream(snapshot, writable: false)),
                Width, Height, metadataStripped: true);
        }
    }
}
