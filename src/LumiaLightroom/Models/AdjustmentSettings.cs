using LumiaLightroom.Services;

namespace LumiaLightroom.Models
{
    /// <summary>
    /// 全部编辑状态。调色属性范围 -100 ~ 100（0 为中性）；
    /// 效果属性见各自注释。实现 INotifyPropertyChanged 供滑块双向绑定。
    /// </summary>
    public sealed class AdjustmentSettings : BindableBase
    {
        // ---- 色彩曲线（固定 5 结点的 y 值，就地修改后调 NotifyCurveChanged）----
        public double[] CurveMaster { get; } = CurveMath.Identity();
        public double[] CurveR { get; } = CurveMath.Identity();
        public double[] CurveG { get; } = CurveMath.Identity();
        public double[] CurveB { get; } = CurveMath.Identity();

        public bool HasCurves =>
            !CurveMath.IsIdentity(CurveMaster) || !CurveMath.IsIdentity(CurveR) ||
            !CurveMath.IsIdentity(CurveG) || !CurveMath.IsIdentity(CurveB);

        /// <summary>曲线数组就地修改后调用，触发预览重绘。</summary>
        public void NotifyCurveChanged()
        {
            OnPropertyChanged(nameof(HasCurves));
            OnPropertyChanged("Curves");
        }

        // ---- 基础 ----
        private double _exposure;
        public double Exposure { get { return _exposure; } set { SetProperty(ref _exposure, value); } }

        private double _contrast;
        public double Contrast { get { return _contrast; } set { SetProperty(ref _contrast, value); } }

        // ---- 光线 ----
        private double _highlights;
        public double Highlights { get { return _highlights; } set { SetProperty(ref _highlights, value); } }

        private double _shadows;
        public double Shadows { get { return _shadows; } set { SetProperty(ref _shadows, value); } }

        private double _whites;
        public double Whites { get { return _whites; } set { SetProperty(ref _whites, value); } }

        private double _blacks;
        public double Blacks { get { return _blacks; } set { SetProperty(ref _blacks, value); } }

        // ---- 颜色 ----
        private double _temperature;
        public double Temperature { get { return _temperature; } set { SetProperty(ref _temperature, value); } }

        private double _tint;
        public double Tint { get { return _tint; } set { SetProperty(ref _tint, value); } }

        private double _saturation;
        public double Saturation { get { return _saturation; } set { SetProperty(ref _saturation, value); } }

        private double _vibrance;
        public double Vibrance { get { return _vibrance; } set { SetProperty(ref _vibrance, value); } }

        /// <summary>全局色相偏移 -100~100（约 ±34°）。</summary>
        private double _hue;
        public double Hue { get { return _hue; } set { SetProperty(ref _hue, value); } }

        // ---- 色调分离 ----
        /// <summary>高光色调 -100（青蓝）~ +100（暖橙），0 关闭。</summary>
        private double _splitHighlights;
        public double SplitHighlights { get { return _splitHighlights; } set { SetProperty(ref _splitHighlights, value); } }

        /// <summary>阴影色调 -100（青蓝）~ +100（暖橙），0 关闭。</summary>
        private double _splitShadows;
        public double SplitShadows { get { return _splitShadows; } set { SetProperty(ref _splitShadows, value); } }

        // ---- 细节 ----
        private double _clarity;
        public double Clarity { get { return _clarity; } set { SetProperty(ref _clarity, value); } }

        private double _sharpness;
        public double Sharpness { get { return _sharpness; } set { SetProperty(ref _sharpness, value); } }

        /// <summary>胶片颗粒 0~100。</summary>
        private double _grain;
        public double Grain { get { return _grain; } set { SetProperty(ref _grain, value); } }

        /// <summary>褪色（提黑压白的胶片感）0~100。</summary>
        private double _fade;
        public double Fade { get { return _fade; } set { SetProperty(ref _fade, value); } }

        // ---- 几何 ----
        /// <summary>顺时针 90° 旋转次数（0-3 循环）。</summary>
        private int _rotationSteps;
        public int RotationSteps { get { return _rotationSteps; } set { SetProperty(ref _rotationSteps, value); } }

        // ---- 裁剪（相对旋转后画面的归一化边距，0=不裁）----
        private double _cropLeft;
        public double CropLeft { get { return _cropLeft; } set { SetProperty(ref _cropLeft, ClampCrop(value)); } }

        private double _cropTop;
        public double CropTop { get { return _cropTop; } set { SetProperty(ref _cropTop, ClampCrop(value)); } }

        private double _cropRight;
        public double CropRight { get { return _cropRight; } set { SetProperty(ref _cropRight, ClampCrop(value)); } }

        private double _cropBottom;
        public double CropBottom { get { return _cropBottom; } set { SetProperty(ref _cropBottom, ClampCrop(value)); } }

        /// <summary>是否存在有效裁剪（剩余宽高至少 5%）。</summary>
        public bool HasCrop
        {
            get
            {
                double rw = 1.0 - _cropLeft - _cropRight;
                double rh = 1.0 - _cropTop - _cropBottom;
                return rw < 0.999 || rh < 0.999;
            }
        }

        private static double ClampCrop(double v)
        {
            if (v < 0) return 0;
            if (v > 0.90) return 0.90;
            return v;
        }

        /// <summary>重置裁剪为全图。</summary>
        public void ResetCrop()
        {
            CropLeft = 0;
            CropTop = 0;
            CropRight = 0;
            CropBottom = 0;
        }

        // ---- 效果：虚化 ----
        /// <summary>0=无 1=圆形 2=移轴(线性) 3=自动人像。</summary>
        private int _blurMode;
        public int BlurMode { get { return _blurMode; } set { SetProperty(ref _blurMode, value); } }

        /// <summary>虚化强度 0~100。</summary>
        private double _blurStrength = 50;
        public double BlurStrength { get { return _blurStrength; } set { SetProperty(ref _blurStrength, value); } }

        /// <summary>清晰区域半径/带宽，占画面短边比例 5~90。</summary>
        private double _focusRadius = 35;
        public double FocusRadius { get { return _focusRadius; } set { SetProperty(ref _focusRadius, value); } }

        /// <summary>焦点中心（归一化 0~1，相对旋转后的画面）。</summary>
        private double _focusX = 0.5;
        public double FocusX { get { return _focusX; } set { SetProperty(ref _focusX, value); } }

        private double _focusY = 0.5;
        public double FocusY { get { return _focusY; } set { SetProperty(ref _focusY, value); } }

        // ---- 效果：其他 ----
        /// <summary>马赛克强度 0~100（0 关闭）。</summary>
        private double _mosaic;
        public double Mosaic { get { return _mosaic; } set { SetProperty(ref _mosaic, value); } }

        /// <summary>暗角强度 0~100（0 关闭）。</summary>
        private double _vignette;
        public double Vignette { get { return _vignette; } set { SetProperty(ref _vignette, value); } }

        /// <summary>将所有编辑重置为默认值。</summary>
        public void Reset()
        {
            var identity = CurveMath.Identity();
            for (int i = 0; i < identity.Length; i++)
            {
                CurveMaster[i] = identity[i];
                CurveR[i] = identity[i];
                CurveG[i] = identity[i];
                CurveB[i] = identity[i];
            }
            NotifyCurveChanged();

            Exposure = 0;
            Contrast = 0;
            Highlights = 0;
            Shadows = 0;
            Whites = 0;
            Blacks = 0;
            Temperature = 0;
            Tint = 0;
            Saturation = 0;
            Vibrance = 0;
            Hue = 0;
            SplitHighlights = 0;
            SplitShadows = 0;
            Clarity = 0;
            Sharpness = 0;
            Grain = 0;
            Fade = 0;
            RotationSteps = 0;
            ResetCrop();
            BlurMode = 0;
            BlurStrength = 50;
            FocusRadius = 35;
            FocusX = 0.5;
            FocusY = 0.5;
            Mosaic = 0;
            Vignette = 0;
        }
    }
}
