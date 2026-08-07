using System;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
#if !WINDOWS_PHONE_APP
using System.Linq;
using Windows.AI.MachineLearning;
using Windows.Foundation.Metadata;
#endif
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Graphics.Imaging;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 自动对焦虚化的主体分割，多后端按优先级回退：
    /// 1. U²-Net 轻量版（u2netp.onnx，Apache-2.0）+ 系统 WinML —— 桌面（17763+），效果最好；
    /// 2. 谱残差显著性（纯 C#，见 SpectralSaliency）—— 全平台含 Windows 10 Mobile；
    /// 3. 全部失败返回 null，效果链回退为圆形虚化。
    /// 未来 W10M GPU 路线：OnDeviceAI（github.com/Jimmyxiao2009/OnDeviceAI）的
    /// D3D11 计算着色器框架补上 conv/pool/upsample 内核后可作为第 1.5 级后端接入。
    /// </summary>
    public static class AutoFocusService
    {
        private const int ModelSize = 320;

#if !WINDOWS_PHONE_APP
        private static LearningModel _model;
        private static LearningModelSession _session;
        private static string _inputName;
        private static string _outputName;
#endif

        /// <summary>最近一次成功推理所用的后端名（供界面显示）。</summary>
        public static string LastBackendName { get; private set; } = "";

        public static bool IsWinMlSupported
        {
#if WINDOWS_PHONE_APP
            get { return false; }
#else
            get { return ApiInformation.IsTypePresent("Windows.AI.MachineLearning.LearningModel"); }
#endif
        }

        /// <summary>对给定位图计算主体掩膜（BGRA，alpha=主体置信度）。失败返回 null。</summary>
        public static async Task<CanvasBitmap> ComputeMaskAsync(CanvasBitmap source)
        {
            if (source == null) return null;

            CanvasBitmap mask;

#if !WINDOWS_PHONE_APP
            mask = await TryWinMlAsync(source);
            if (mask != null)
            {
                LastBackendName = "U²-Net";
                return mask;
            }
#endif

            mask = await TrySpectralAsync(source);
            if (mask != null)
            {
                LastBackendName = "谱残差";
                return mask;
            }

            LastBackendName = "";
            return null;
        }

        // ---- 后端 1：WinML + U²-Net（Windows 10/UWP only） ----

#if !WINDOWS_PHONE_APP
        private static async Task<CanvasBitmap> TryWinMlAsync(CanvasBitmap source)
        {
            try
            {
                if (!IsWinMlSupported) return null;

                await EnsureModelAsync();
                if (_session == null) return null;

                var device = CanvasDevice.GetSharedDevice();
                byte[] pixels = ResizeToBgra(device, source, ModelSize);

                // 预处理：BGRA → CHW float，(x/255 - mean) / std（U²-Net 标准归一化）
                float[] input = new float[3 * ModelSize * ModelSize];
                int plane = ModelSize * ModelSize;
                for (int i = 0; i < plane; i++)
                {
                    float b = pixels[i * 4 + 0] / 255f;
                    float g = pixels[i * 4 + 1] / 255f;
                    float r = pixels[i * 4 + 2] / 255f;
                    input[i] = (r - 0.485f) / 0.229f;
                    input[plane + i] = (g - 0.456f) / 0.224f;
                    input[plane * 2 + i] = (b - 0.406f) / 0.225f;
                }

                var tensor = TensorFloat.CreateFromArray(new long[] { 1, 3, ModelSize, ModelSize }, input);
                var binding = new LearningModelBinding(_session);
                binding.Bind(_inputName, tensor);
                LearningModelEvaluationResult result = await _session.EvaluateAsync(binding, "autofocus");

                var output = result.Outputs[_outputName] as TensorFloat;
                if (output == null) return null;
                var values = output.GetAsVectorView();

                int count = Math.Min(values.Count, plane);
                float min = float.MaxValue, max = float.MinValue;
                for (int i = 0; i < count; i++)
                {
                    float v = values[i];
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
                float range = Math.Max(1e-6f, max - min);

                var maskValues = new float[count];
                for (int i = 0; i < count; i++)
                {
                    maskValues[i] = (values[i] - min) / range;
                }
                return await MaskToBitmapAsync(maskValues, ModelSize);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("AutoFocusService WinML failed: " + ex);
                return null;
            }
        }

        private static async Task EnsureModelAsync()
        {
            if (_session != null) return;
            try
            {
                StorageFile modelFile = await StorageFile.GetFileFromApplicationUriAsync(
                    new Uri("ms-appx:///Assets/Models/u2netp.onnx"));
                _model = await LearningModel.LoadFromStorageFileAsync(modelFile);
                // 用 CPU 推理，避免与 XAML 合成器争用 GPU
                _session = new LearningModelSession(_model, new LearningModelDevice(LearningModelDeviceKind.Cpu));
                _inputName = _model.InputFeatures.First().Name;
                _outputName = _model.OutputFeatures.First().Name;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("AutoFocusService.EnsureModelAsync failed: " + ex);
                _session = null;
            }
        }
#endif

        // ---- 后端 2：谱残差显著性（全平台）----

        private static async Task<CanvasBitmap> TrySpectralAsync(CanvasBitmap source)
        {
            try
            {
                var device = CanvasDevice.GetSharedDevice();
                byte[] pixels = ResizeToBgra(device, source, SpectralSaliency.Size);
                float[] mask = await Task.Run(() => SpectralSaliency.Compute(pixels));
                return await MaskToBitmapAsync(mask, SpectralSaliency.Size);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("AutoFocusService spectral failed: " + ex);
                return null;
            }
        }

        // ---- 公共工具 ----

        private static byte[] ResizeToBgra(CanvasDevice device, CanvasBitmap source, int size)
        {
            using (var rt = new CanvasRenderTarget(device, size, size, 96))
            {
                using (var ds = rt.CreateDrawingSession())
                {
                    ds.DrawImage(source, new Windows.Foundation.Rect(0, 0, size, size), source.Bounds);
                }
                return rt.GetPixelBytes();
            }
        }

        private static async Task<CanvasBitmap> MaskToBitmapAsync(float[] values, int size)
        {
            var pixels = new byte[size * size * 4];
            for (int i = 0; i < size * size && i < values.Length; i++)
            {
                byte a = (byte)Math.Max(0, Math.Min(255, (int)(values[i] * 255)));
                pixels[i * 4 + 0] = a;
                pixels[i * 4 + 1] = a;
                pixels[i * 4 + 2] = a;
                pixels[i * 4 + 3] = a;
            }
            using (var stream = new InMemoryRandomAccessStream())
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Straight,
                    (uint)size,
                    (uint)size,
                    96,
                    96,
                    pixels);
                await encoder.FlushAsync();
                stream.Seek(0);
                return await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), stream);
            }
        }
    }
}
