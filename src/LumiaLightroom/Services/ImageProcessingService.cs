using System;
using System.Collections.Generic;
using System.Numerics;
using LumiaLightroom.Models;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 把编辑状态串联成 Win2D 效果链：
    /// 旋转 → 曝光/对比/黑白点/高光阴影/色温色调/饱和/锐化 → LUT 调色混合
    /// → 虚化（圆形/移轴/自动人像）→ 马赛克 → 暗角。
    /// 预览与导出共用同一条链，保证所见即所得。
    /// </summary>
    public static class ImageProcessingService
    {
        private const float LumaR = 0.213f;
        private const float LumaG = 0.715f;
        private const float LumaB = 0.072f;

        /// <summary>旋转 + 裁剪后的有效尺寸。</summary>
        public static Windows.Foundation.Size GetOrientedSize(CanvasBitmap source, AdjustmentSettings adj)
        {
            bool swap = Mod4(adj.RotationSteps) % 2 == 1;
            double w = swap ? source.Size.Height : source.Size.Width;
            double h = swap ? source.Size.Width : source.Size.Height;
            if (adj != null && adj.HasCrop)
            {
                w *= Math.Max(0.1, 1.0 - adj.CropLeft - adj.CropRight);
                h *= Math.Max(0.1, 1.0 - adj.CropTop - adj.CropBottom);
            }
            return new Windows.Foundation.Size(w, h);
        }

        /// <summary>仅应用旋转与裁剪的原图（供"原图对比"，几何与成片一致）。</summary>
        public static ICanvasImage BuildOriented(CanvasBitmap source, AdjustmentSettings adj)
        {
            float srcW = (float)source.Size.Width;
            float srcH = (float)source.Size.Height;
            ICanvasImage current = ApplyRotation(source, srcW, srcH, adj.RotationSteps);
            bool swap = Mod4(adj.RotationSteps) % 2 == 1;
            float w = swap ? srcH : srcW;
            float h = swap ? srcW : srcH;
            return ApplyCrop(current, w, h, adj, out _, out _);
        }

        /// <summary>构建完整效果链。rc 用于生成遮罩；autoMask 为自动人像模式的主体掩膜（可空）。
        /// previewFast：预览拖动时启用，虚化走轻量路径（小半径/无复杂蒙版合成），导出保持 false。</summary>
        public static ICanvasImage BuildGraph(ICanvasResourceCreator rc, CanvasBitmap source, AdjustmentSettings adj, LutPreset lut, CanvasBitmap autoMask, bool previewFast = false)
        {
            float srcW = (float)source.Size.Width;
            float srcH = (float)source.Size.Height;
            bool swap = Mod4(adj.RotationSteps) % 2 == 1;
            float rotW = swap ? srcH : srcW;
            float rotH = swap ? srcW : srcH;

            ICanvasImage current = ApplyRotation(source, srcW, srcH, adj.RotationSteps);
            // 裁剪紧跟旋转，后续效果在裁剪后坐标系中运算
            current = ApplyCrop(current, rotW, rotH, adj, out float w, out float h);

            // ---- 调色 ----
            current = new ExposureEffect
            {
                Source = current,
                Exposure = (float)(adj.Exposure / 50.0),
            };

            current = new ContrastEffect
            {
                Source = current,
                Contrast = (float)(adj.Contrast / 100.0),
            };

            float slope = (float)(1.0 + adj.Whites / 100.0 * 0.25);
            float offset = (float)(adj.Blacks / 100.0 * 0.15);
            current = new ColorMatrixEffect
            {
                Source = current,
                ColorMatrix = new Matrix5x4
                {
                    M11 = slope, M22 = slope, M33 = slope, M44 = 1,
                    M51 = offset, M52 = offset, M53 = offset,
                },
            };

            current = new HighlightsAndShadowsEffect
            {
                Source = current,
                Highlights = (float)(adj.Highlights / 100.0),
                Shadows = (float)(adj.Shadows / 100.0),
                Clarity = (float)(adj.Clarity / 100.0),
            };

            if (adj.Temperature != 0 || adj.Tint != 0)
            {
                current = new TemperatureAndTintEffect
                {
                    Source = current,
                    Temperature = (float)(adj.Temperature / 100.0),
                    Tint = (float)(adj.Tint / 100.0),
                };
            }

            float s = (float)(1.0 + adj.Saturation / 100.0 * 0.8 + adj.Vibrance / 100.0 * 0.4);
            if (Math.Abs(s - 1f) > 0.001f)
            {
                current = new ColorMatrixEffect
                {
                    Source = current,
                    ColorMatrix = SaturationMatrix(s),
                };
            }

            // ---- 全局色相 ----
            if (adj.Hue != 0)
            {
                current = new HueRotationEffect
                {
                    Source = current,
                    Angle = (float)(adj.Hue / 100.0 * 0.6),
                };
            }

            if (adj.Sharpness > 0)
            {
                current = new SharpenEffect
                {
                    Source = current,
                    Amount = (float)(adj.Sharpness / 10.0),
                };
            }

            // ---- 色彩曲线（主曲线 + RGB 单通道，合成为单个查找表效果）----
            if (adj.HasCurves)
            {
                current = new TableTransferEffect
                {
                    Source = current,
                    RedTable = CurveMath.BuildTable(adj.CurveMaster, adj.CurveR),
                    GreenTable = CurveMath.BuildTable(adj.CurveMaster, adj.CurveG),
                    BlueTable = CurveMath.BuildTable(adj.CurveMaster, adj.CurveB),
                    ClampOutput = true,
                };
            }

            // ---- 褪色（提黑压白的胶片感）----
            if (adj.Fade > 0)
            {
                float f = (float)(adj.Fade / 100.0);
                current = new ColorMatrixEffect
                {
                    Source = current,
                    ColorMatrix = new Matrix5x4
                    {
                        M11 = 1 - f * 0.18f, M22 = 1 - f * 0.18f, M33 = 1 - f * 0.18f, M44 = 1,
                        M51 = f * 0.07f, M52 = f * 0.07f, M53 = f * 0.07f,
                    },
                };
            }

            // ---- 色调分离（按亮度遮罩给高光/阴影上色）----
            if (adj.SplitHighlights != 0 || adj.SplitShadows != 0)
            {
                var lumaMask = new LuminanceToAlphaEffect { Source = current };
                if (adj.SplitHighlights != 0)
                {
                    var tint = new AlphaMaskEffect
                    {
                        Source = new ColorSourceEffect { Color = SplitToneColor(adj.SplitHighlights) },
                        AlphaMask = lumaMask,
                    };
                    var over = new CompositeEffect { Mode = CanvasComposite.SourceOver };
                    over.Sources.Add(current);
                    over.Sources.Add(tint);
                    current = over;
                }
                if (adj.SplitShadows != 0)
                {
                    var invMask = new ColorMatrixEffect
                    {
                        Source = lumaMask,
                        ColorMatrix = new Matrix5x4 { M44 = -1, M54 = 1 },
                    };
                    var tint = new AlphaMaskEffect
                    {
                        Source = new ColorSourceEffect { Color = SplitToneColor(adj.SplitShadows) },
                        AlphaMask = invMask,
                    };
                    var over = new CompositeEffect { Mode = CanvasComposite.SourceOver };
                    over.Sources.Add(current);
                    over.Sources.Add(tint);
                    current = over;
                }
            }

            // ---- LUT 调色混合（ArithmeticComposite 按强度线性混合，比 CrossFadeEffect 兼容更老的系统）----
            if (lut != null && lut.HasGrade && lut.Intensity > 0)
            {
                ICanvasImage graded = ApplyGrade(current, lut);
                float f = (float)Math.Min(1.0, lut.Intensity / 100.0);
                current = new ArithmeticCompositeEffect
                {
                    Source1 = current,
                    Source2 = graded,
                    Source1Amount = 1 - f,
                    Source2Amount = f,
                    MultiplyAmount = 0,
                    Offset = 0,
                };
            }

            // ---- 虚化 ----
            // BlurAmount 单位是 DIP。预览拖动（previewFast）用轻量全图模糊，避免每帧 AlphaMask/大半径卡死。
            if (adj.BlurMode != 0 && adj.BlurStrength > 0)
            {
                float minDim = Math.Min(w, h);
                if (previewFast)
                {
                    // 轻量：小半径全图模糊，只给“有虚化”的实时反馈
                    float fastAmount = (float)(adj.BlurStrength / 100.0 * Math.Max(6.0, minDim / 40.0));
                    current = new GaussianBlurEffect
                    {
                        Source = current,
                        BlurAmount = fastAmount,
                        BorderMode = EffectBorderMode.Hard,
                    };
                }
                else
                {
                    float blurAmount = (float)(adj.BlurStrength / 100.0 * Math.Max(16.0, minDim / 18.0));
                    var blurred = new GaussianBlurEffect
                    {
                        Source = current,
                        BlurAmount = blurAmount,
                        BorderMode = EffectBorderMode.Hard,
                    };

                    bool appliedLocal = false;
                    try
                    {
                        if (AlphaMaskEffect.IsSupported)
                        {
                            ICanvasImage mask = BuildFocusMask(rc, w, h, adj, autoMask, srcW, srcH, rotW, rotH);
                            if (mask != null)
                            {
                                var sharpPart = new AlphaMaskEffect { Source = current, AlphaMask = mask };
                                var composite = new CompositeEffect { Mode = CanvasComposite.SourceOver };
                                composite.Sources.Add(blurred);
                                composite.Sources.Add(sharpPart);
                                current = composite;
                                appliedLocal = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine("Blur AlphaMask path failed: " + ex.Message);
                    }

                    if (!appliedLocal)
                    {
                        current = blurred;
                    }
                }
            }

            // ---- 马赛克 ----
            if (adj.Mosaic > 0)
            {
                float minDim = Math.Min(w, h);
                float px = Math.Max(2f, (float)(adj.Mosaic / 100.0) * minDim / 40f);
                current = new ScaleEffect
                {
                    Source = new ScaleEffect
                    {
                        Source = current,
                        Scale = new Vector2(1f / px, 1f / px),
                        InterpolationMode = CanvasImageInterpolation.Linear,
                        BorderMode = EffectBorderMode.Hard,
                    },
                    Scale = new Vector2(px, px),
                    InterpolationMode = CanvasImageInterpolation.NearestNeighbor,
                    BorderMode = EffectBorderMode.Hard,
                };
            }

            // ---- 胶片颗粒（湍流噪声叠加，噪点频率基于原图像素，预览/导出一致）----
            if (adj.Grain > 0)
            {
                var noise = new GrayscaleEffect
                {
                    Source = new TurbulenceEffect
                    {
                        Frequency = new Vector2(0.45f, 0.45f),
                        Octaves = 2,
                        Noise = TurbulenceEffectNoise.FractalSum,
                        Size = new Vector2(w, h),
                    },
                };
                float ga = (float)(adj.Grain / 100.0 * 0.22);
                var faded = new ColorMatrixEffect
                {
                    Source = noise,
                    ColorMatrix = new Matrix5x4 { M11 = ga, M22 = ga, M33 = ga, M44 = ga },
                };
                current = new BlendEffect
                {
                    Background = current,
                    Foreground = faded,
                    Mode = BlendEffectMode.Overlay,
                };
            }

            // ---- 暗角 ----
            if (adj.Vignette > 0)
            {
                current = new VignetteEffect
                {
                    Source = current,
                    Amount = (float)(adj.Vignette / 100.0 * 0.7),
                    Curve = 0.35f,
                };
            }

            return current;
        }

        /// <summary>
        /// 把叠加图层画到目标区域（dx/dy/drawW/drawH 为图像在画布上的位置与尺寸）。
        /// 预览与导出共用，保证所见即所得。返回各图层的实际包围盒供命中测试。
        /// </summary>
        public static List<Tuple<OverlayLayer, Windows.Foundation.Rect>> DrawLayers(
            ICanvasResourceCreator rc, CanvasDrawingSession ds,
            IEnumerable<OverlayLayer> layers, double dx, double dy, double drawW, double drawH)
        {
            var bounds = new List<Tuple<OverlayLayer, Windows.Foundation.Rect>>();
            foreach (OverlayLayer layer in layers)
            {
                if (string.IsNullOrEmpty(layer.Text)) continue;
                float fs = (float)(layer.Size * drawH);
                using (var fmt = new CanvasTextFormat
                {
                    FontSize = Math.Max(6, fs),
                    FontFamily = "Segoe UI",
                    FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                })
                using (var layout = new CanvasTextLayout(rc, layer.Text, fmt, 8192, 0)
                {
                    Options = CanvasDrawTextOptions.EnableColorFont,
                })
                {
                    var b = layout.LayoutBounds;
                    float px = (float)(dx + layer.X * drawW - b.Width / 2 - b.X);
                    float py = (float)(dy + layer.Y * drawH - b.Height / 2 - b.Y);
                    ds.DrawTextLayout(layout, px, py, layer.Color);
                    bounds.Add(Tuple.Create(layer, new Windows.Foundation.Rect(px + b.X, py + b.Y, b.Width, b.Height)));
                }
            }
            return bounds;
        }

        /// <summary>构建"保持清晰"遮罩（白=清晰，透明=虚化）。w/h 为裁剪后尺寸；rotW/rotH 为旋转后未裁尺寸。</summary>
        private static ICanvasImage BuildFocusMask(ICanvasResourceCreator rc, float w, float h, AdjustmentSettings adj, CanvasBitmap autoMask, float srcW, float srcH, float rotW, float rotH)
        {
            // 自动人像：掩膜按未旋转原图计算，先缩放到原图尺寸 → 旋转 → 与画面相同裁剪
            if (adj.BlurMode == 3 && autoMask != null)
            {
                ICanvasImage m = new Transform2DEffect
                {
                    Source = autoMask,
                    TransformMatrix = Matrix3x2.CreateScale(srcW / (float)autoMask.Size.Width, srcH / (float)autoMask.Size.Height),
                    InterpolationMode = CanvasImageInterpolation.Linear,
                };
                m = ApplyRotation(m, srcW, srcH, adj.RotationSteps);
                m = ApplyCrop(m, rotW, rotH, adj, out _, out _);
                // 轻微羽化，避免主体边缘生硬
                m = new GaussianBlurEffect { Source = m, BlurAmount = Math.Max(2f, Math.Min(w, h) / 300f), BorderMode = EffectBorderMode.Hard };
                return m;
            }

            float cx = (float)(adj.FocusX * w);
            float cy = (float)(adj.FocusY * h);
            float radius = (float)(adj.FocusRadius / 100.0) * Math.Min(w, h);

            var cl = new CanvasCommandList(rc);
            using (var ds = cl.CreateDrawingSession())
            {
                if (adj.BlurMode == 2)
                {
                    // 移轴：水平清晰带，上下渐隐
                    var stops = new CanvasGradientStop[]
                    {
                        new CanvasGradientStop { Position = 0f, Color = Color.FromArgb(0, 255, 255, 255) },
                        new CanvasGradientStop { Position = 0.35f, Color = Colors.White },
                        new CanvasGradientStop { Position = 0.65f, Color = Colors.White },
                        new CanvasGradientStop { Position = 1f, Color = Color.FromArgb(0, 255, 255, 255) },
                    };
                    using (var brush = new CanvasLinearGradientBrush(rc, stops)
                    {
                        StartPoint = new Vector2(0, cy - radius * 1.6f),
                        EndPoint = new Vector2(0, cy + radius * 1.6f),
                    })
                    {
                        ds.FillRectangle(0, 0, w, h, brush);
                    }
                }
                else
                {
                    // 圆形（默认，也是自动模式无掩膜时的回退）
                    var stops = new CanvasGradientStop[]
                    {
                        new CanvasGradientStop { Position = 0f, Color = Colors.White },
                        new CanvasGradientStop { Position = 0.7f, Color = Colors.White },
                        new CanvasGradientStop { Position = 1f, Color = Color.FromArgb(0, 255, 255, 255) },
                    };
                    using (var brush = new CanvasRadialGradientBrush(rc, stops)
                    {
                        Center = new Vector2(cx, cy),
                        RadiusX = radius * 1.4f,
                        RadiusY = radius * 1.4f,
                    })
                    {
                        ds.FillRectangle(0, 0, w, h, brush);
                    }
                }
            }
            return cl;
        }

        /// <summary>LUT 调色近似链。</summary>
        private static ICanvasImage ApplyGrade(ICanvasImage src, LutPreset lut)
        {
            ICanvasImage g = src;
            if (lut.GradeTemperature != 0 || lut.GradeTint != 0)
            {
                g = new TemperatureAndTintEffect { Source = g, Temperature = lut.GradeTemperature, Tint = lut.GradeTint };
            }
            if (lut.GradeContrast != 0)
            {
                g = new ContrastEffect { Source = g, Contrast = lut.GradeContrast };
            }
            if (lut.GradeSaturation != 1f)
            {
                g = new SaturationEffect { Source = g, Saturation = Math.Max(0f, Math.Min(2f, lut.GradeSaturation)) };
            }
            if (lut.GradeHue != 0)
            {
                g = new HueRotationEffect { Source = g, Angle = lut.GradeHue };
            }
            if (lut.GradeFade > 0)
            {
                float f = lut.GradeFade;
                g = new ColorMatrixEffect
                {
                    Source = g,
                    ColorMatrix = new Matrix5x4
                    {
                        M11 = 1 - f * 0.18f, M22 = 1 - f * 0.18f, M33 = 1 - f * 0.18f, M44 = 1,
                        M51 = f * 0.07f, M52 = f * 0.07f, M53 = f * 0.07f,
                    },
                };
            }
            return g;
        }

        /// <summary>
        /// 按归一化边距裁剪，并把原点平移到 (0,0)。无裁剪时原样返回。
        /// outW/outH 为裁剪后尺寸。
        /// </summary>
        private static ICanvasImage ApplyCrop(ICanvasImage img, float w, float h, AdjustmentSettings adj, out float outW, out float outH)
        {
            if (adj == null || !adj.HasCrop)
            {
                outW = w;
                outH = h;
                return img;
            }

            float left = (float)(adj.CropLeft * w);
            float top = (float)(adj.CropTop * h);
            float right = (float)(adj.CropRight * w);
            float bottom = (float)(adj.CropBottom * h);
            outW = Math.Max(1f, w - left - right);
            outH = Math.Max(1f, h - top - bottom);

            ICanvasImage cropped = new CropEffect
            {
                Source = img,
                SourceRectangle = new Windows.Foundation.Rect(left, top, outW, outH),
                BorderMode = EffectBorderMode.Hard,
            };
            return new Transform2DEffect
            {
                Source = cropped,
                TransformMatrix = Matrix3x2.CreateTranslation(-left, -top),
            };
        }

        private static ICanvasImage ApplyRotation(ICanvasImage img, float w, float h, int steps)
        {
            int rot = Mod4(steps);
            if (rot == 0) return img;
            Matrix3x2 m;
            switch (rot)
            {
                case 1:
                    m = Matrix3x2.CreateRotation((float)(Math.PI / 2)) * Matrix3x2.CreateTranslation(h, 0);
                    break;
                case 2:
                    m = Matrix3x2.CreateRotation((float)Math.PI) * Matrix3x2.CreateTranslation(w, h);
                    break;
                default:
                    m = Matrix3x2.CreateRotation((float)(3 * Math.PI / 2)) * Matrix3x2.CreateTranslation(0, w);
                    break;
            }
            return new Transform2DEffect { Source = img, TransformMatrix = m };
        }

        private static int Mod4(int v) => ((v % 4) + 4) % 4;

        /// <summary>色调分离滑块值 → 上色颜色：负=青蓝，正=暖橙，|值| 决定不透明度。</summary>
        private static Color SplitToneColor(double value)
        {
            byte alpha = (byte)Math.Min(255, Math.Abs(value) / 100.0 * 0.35 * 255);
            return value < 0
                ? Color.FromArgb(alpha, 60, 140, 200)
                : Color.FromArgb(alpha, 230, 140, 60);
        }

        /// <summary>
        /// luma 保留饱和度矩阵。s=1 单位，s=0 灰度，s>1 增饱和。
        /// Matrix5x4 字段 M{行}{列}，列=输出通道(R,G,B,A)，行1-4=输入RGBA 权重，行5=偏移。
        /// </summary>
        private static Matrix5x4 SaturationMatrix(float s)
        {
            float oneMinusS = 1 - s;
            return new Matrix5x4
            {
                M11 = s + oneMinusS * LumaR,
                M21 = oneMinusS * LumaG,
                M31 = oneMinusS * LumaB,
                M12 = oneMinusS * LumaR,
                M22 = s + oneMinusS * LumaG,
                M32 = oneMinusS * LumaB,
                M13 = oneMinusS * LumaR,
                M23 = oneMinusS * LumaG,
                M33 = s + oneMinusS * LumaB,
                M44 = 1,
            };
        }
    }
}
