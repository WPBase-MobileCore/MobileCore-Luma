using Windows.UI;

namespace LumiaLightroom.Models
{
    /// <summary>
    /// 叠加图层：文字或 emoji 贴纸。
    /// 位置与大小均为归一化值（相对旋转后的画面），
    /// 预览与导出按各自分辨率换算，保证所见即所得。
    /// </summary>
    public sealed class OverlayLayer : BindableBase
    {
        private string _text = "";
        public string Text { get { return _text; } set { SetProperty(ref _text, value); } }

        /// <summary>true 表示 emoji 贴纸（彩色字体渲染，忽略颜色设置）。</summary>
        public bool IsSticker { get; set; }

        /// <summary>中心点 X（0~1）。</summary>
        private double _x = 0.5;
        public double X { get { return _x; } set { SetProperty(ref _x, value); } }

        /// <summary>中心点 Y（0~1）。</summary>
        private double _y = 0.5;
        public double Y { get { return _y; } set { SetProperty(ref _y, value); } }

        /// <summary>字号占画面高度的比例（0.02~0.5）。</summary>
        private double _size = 0.10;
        public double Size { get { return _size; } set { SetProperty(ref _size, value); } }

        private Color _color = Colors.White;
        public Color Color { get { return _color; } set { SetProperty(ref _color, value); } }
    }
}
