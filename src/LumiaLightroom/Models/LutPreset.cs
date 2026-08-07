using Windows.UI;
using Windows.UI.Xaml.Media;

namespace LumiaLightroom.Models
{
    /// <summary>
    /// LUT 预设模型。本阶段用一组调色参数近似各预设观感
    /// （色温/色调/饱和/对比/褪色/色相偏移），由效果链按强度混合；
    /// 后续接入 .cube 解析后保留同样的绑定结构。
    /// </summary>
    public sealed class LutPreset : BindableBase
    {
        public string Name { get; set; }
        public string Category { get; set; }
        public string PreviewFrom { get; set; }
        public string PreviewTo { get; set; }
        public string SourceFile { get; set; }

        // ---- 调色近似参数（均为效果原生范围）----
        /// <summary>色温 -1~1。</summary>
        public float GradeTemperature { get; set; }
        /// <summary>色调 -1~1。</summary>
        public float GradeTint { get; set; }
        /// <summary>饱和度乘数 0~2，1 为中性。</summary>
        public float GradeSaturation { get; set; } = 1f;
        /// <summary>对比 -1~1。</summary>
        public float GradeContrast { get; set; }
        /// <summary>色相旋转（弧度）。</summary>
        public float GradeHue { get; set; }
        /// <summary>胶片褪色（提黑压白）0~1。</summary>
        public float GradeFade { get; set; }

        /// <summary>是否有实际调色效果（"原图"预设为 false）。</summary>
        public bool HasGrade =>
            GradeTemperature != 0 || GradeTint != 0 || GradeSaturation != 1f ||
            GradeContrast != 0 || GradeHue != 0 || GradeFade != 0;

        private double _intensity = 100;
        public double Intensity
        {
            get { return _intensity; }
            set { SetProperty(ref _intensity, value); }
        }

        private bool _isSelected;
        public bool IsSelected
        {
            get { return _isSelected; }
            set { SetProperty(ref _isSelected, value); }
        }

        /// <summary>预览渐变画笔，供 XAML 直接绑定。</summary>
        public Brush PreviewBrush
        {
            get
            {
                var from = ParseHex(PreviewFrom);
                var to = ParseHex(PreviewTo);
                return new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 0),
                    EndPoint = new Windows.Foundation.Point(1, 1),
                    GradientStops =
                    {
                        new GradientStop { Offset = 0, Color = from },
                        new GradientStop { Offset = 1, Color = to },
                    }
                };
            }
        }

        private static Color ParseHex(string hex)
        {
            if (string.IsNullOrEmpty(hex))
            {
                return Colors.Gray;
            }
            string h = hex.TrimStart('#');
            if (h.Length == 6)
            {
                byte r = System.Convert.ToByte(h.Substring(0, 2), 16);
                byte g = System.Convert.ToByte(h.Substring(2, 2), 16);
                byte b = System.Convert.ToByte(h.Substring(4, 2), 16);
                return Color.FromArgb(255, r, g, b);
            }
            return Colors.Gray;
        }
    }
}
