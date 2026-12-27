using System;
using LumiaLightroom.Services;

namespace LumiaLightroom.Models
{
    /// <summary>
    /// 可移植的、版本化的用户预设。只包含调整参数，不包含照片、路径或身份信息。
    /// 修改后必须经 PresetCodec 验证；曲线 X 固定为 0、.25、.5、.75、1。
    /// </summary>
    public sealed class PresetDocument
    {
        public const int CurrentSchemaVersion = 1;
        public const string KindValue = "luma.preset";

        public PresetDocument()
        {
            Id = Guid.NewGuid().ToString("D");
        }

        public int SchemaVersion { get { return CurrentSchemaVersion; } }
        public string Kind { get { return PresetDocument.KindValue; } }
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public bool Favorite { get; set; }
        public PresetAdjustmentSettings Adjustments { get; set; }
        public PresetCurves Curves { get; internal set; }

        public static PresetDocument CreateNew(string name, string description, bool favorite)
        {
            return new PresetDocument
            {
                Name = name,
                Description = description ?? string.Empty,
                Favorite = favorite,
                Adjustments = new PresetAdjustmentSettings(),
            };
        }

        /// <summary>从当前编辑状态复制一份独立预设，后续编辑不会反向修改预设。</summary>
        public static PresetDocument FromAdjustments(
            AdjustmentSettings source, string name, string description, bool favorite)
        {
            if (source == null) throw new ArgumentNullException("source");
            var result = CreateNew(name, description, favorite);
            result.Adjustments = PresetAdjustmentSettings.FromAdjustments(source);
            result.Curves = PresetCurves.FromAdjustments(source);
            return result;
        }

        /// <summary>把预设应用到当前编辑状态，并通知曲线绑定刷新。</summary>
        public void ApplyTo(AdjustmentSettings target)
        {
            if (target == null) throw new ArgumentNullException("target");
            if (Adjustments == null || Curves == null)
                throw new InvalidOperationException("预设缺少调整参数或曲线。");

            // 与导入使用同一套规则，防止内存构造的非法预设绕过验证。
            PresetCodec.Validate(this);
            Adjustments.ApplyTo(target);
            CurveMath.KnotX.CopyTo(target.CurveMaster, 0);
            Curves.Master.Y.CopyTo(target.CurveMaster, 0);
            CurveMath.KnotX.CopyTo(target.CurveR, 0);
            Curves.Red.Y.CopyTo(target.CurveR, 0);
            CurveMath.KnotX.CopyTo(target.CurveG, 0);
            Curves.Green.Y.CopyTo(target.CurveG, 0);
            CurveMath.KnotX.CopyTo(target.CurveB, 0);
            Curves.Blue.Y.CopyTo(target.CurveB, 0);
            target.NotifyCurveChanged();
        }
    }

    /// <summary>AdjustmentSettings 的全部可持久化标量；默认值与 AdjustmentSettings.Reset 一致。</summary>
    public sealed class PresetAdjustmentSettings
    {
        public double Exposure { get; set; }
        public double Contrast { get; set; }
        public double Highlights { get; set; }
        public double Shadows { get; set; }
        public double Whites { get; set; }
        public double Blacks { get; set; }
        public double Temperature { get; set; }
        public double Tint { get; set; }
        public double Saturation { get; set; }
        public double Vibrance { get; set; }
        public double Hue { get; set; }
        public double SplitHighlights { get; set; }
        public double SplitShadows { get; set; }
        public double Clarity { get; set; }
        public double Sharpness { get; set; }
        public double Grain { get; set; }
        public double Fade { get; set; }
        public int RotationSteps { get; set; }
        public double CropLeft { get; set; }
        public double CropTop { get; set; }
        public double CropRight { get; set; }
        public double CropBottom { get; set; }
        public int BlurMode { get; set; }
        public double BlurStrength { get; set; }
        public double FocusRadius { get; set; }
        public double FocusX { get; set; }
        public double FocusY { get; set; }
        public double Mosaic { get; set; }
        public double Vignette { get; set; }

        public PresetAdjustmentSettings()
        {
            BlurStrength = 50;
            FocusRadius = 35;
            FocusX = 0.5;
            FocusY = 0.5;
        }

        internal static PresetAdjustmentSettings FromAdjustments(AdjustmentSettings source)
        {
            return new PresetAdjustmentSettings
            {
                Exposure = source.Exposure,
                Contrast = source.Contrast,
                Highlights = source.Highlights,
                Shadows = source.Shadows,
                Whites = source.Whites,
                Blacks = source.Blacks,
                Temperature = source.Temperature,
                Tint = source.Tint,
                Saturation = source.Saturation,
                Vibrance = source.Vibrance,
                Hue = source.Hue,
                SplitHighlights = source.SplitHighlights,
                SplitShadows = source.SplitShadows,
                Clarity = source.Clarity,
                Sharpness = source.Sharpness,
                Grain = source.Grain,
                Fade = source.Fade,
                RotationSteps = source.RotationSteps,
                CropLeft = source.CropLeft,
                CropTop = source.CropTop,
                CropRight = source.CropRight,
                CropBottom = source.CropBottom,
                BlurMode = source.BlurMode,
                BlurStrength = source.BlurStrength,
                FocusRadius = source.FocusRadius,
                FocusX = source.FocusX,
                FocusY = source.FocusY,
                Mosaic = source.Mosaic,
                Vignette = source.Vignette,
            };
        }

        internal void ApplyTo(AdjustmentSettings target)
        {
            target.Exposure = Exposure;
            target.Contrast = Contrast;
            target.Highlights = Highlights;
            target.Shadows = Shadows;
            target.Whites = Whites;
            target.Blacks = Blacks;
            target.Temperature = Temperature;
            target.Tint = Tint;
            target.Saturation = Saturation;
            target.Vibrance = Vibrance;
            target.Hue = Hue;
            target.SplitHighlights = SplitHighlights;
            target.SplitShadows = SplitShadows;
            target.Clarity = Clarity;
            target.Sharpness = Sharpness;
            target.Grain = Grain;
            target.Fade = Fade;
            target.RotationSteps = RotationSteps;
            target.CropLeft = CropLeft;
            target.CropTop = CropTop;
            target.CropRight = CropRight;
            target.CropBottom = CropBottom;
            target.BlurMode = BlurMode;
            target.BlurStrength = BlurStrength;
            target.FocusRadius = FocusRadius;
            target.FocusX = FocusX;
            target.FocusY = FocusY;
            target.Mosaic = Mosaic;
            target.Vignette = Vignette;
        }
    }

    /// <summary>5 结点曲线；X 固定，Y 范围 [0,1]。数组只在解码/工厂中写入。</summary>
    public sealed class PresetCurve
    {
        private PresetCurve(double[] y)
        {
            Y = y;
        }

        public double[] Y { get; private set; }

        public static PresetCurve CreateIdentity()
        {
            return new PresetCurve(CurveMath.Identity());
        }

        internal static PresetCurve FromY(double[] y)
        {
            if (y == null) throw new ArgumentNullException("y");
            if (y.Length != CurveMath.KnotX.Length) throw new ArgumentException("曲线必须为 5 结点。", "y");
            return new PresetCurve((double[])y.Clone());
        }
    }

    public sealed class PresetCurves
    {
        public PresetCurve Master { get; internal set; }
        public PresetCurve Red { get; internal set; }
        public PresetCurve Green { get; internal set; }
        public PresetCurve Blue { get; internal set; }

        public PresetCurves()
        {
            Master = PresetCurve.CreateIdentity();
            Red = PresetCurve.CreateIdentity();
            Green = PresetCurve.CreateIdentity();
            Blue = PresetCurve.CreateIdentity();
        }

        internal static PresetCurves FromAdjustments(AdjustmentSettings source)
        {
            return new PresetCurves
            {
                Master = PresetCurve.FromY(source.CurveMaster),
                Red = PresetCurve.FromY(source.CurveR),
                Green = PresetCurve.FromY(source.CurveG),
                Blue = PresetCurve.FromY(source.CurveB),
            };
        }
    }
}
