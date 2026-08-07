using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Data;

namespace LumiaLightroom.Converters
{
    /// <summary>
    /// 滑块旁数值框：double ↔ 文本。
    /// 空串/解析失败返回 UnsetValue，避免把源属性强行改成 0（会把滑块钉死在 0）。
    /// </summary>
    public sealed class DoubleStringConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (value is double)
            {
                double d = (double)value;
                if (Math.Abs(d - Math.Round(d)) < 0.0001)
                {
                    return ((int)Math.Round(d)).ToString();
                }
                return d.ToString("0.#");
            }
            if (value is float)
            {
                float f = (float)value;
                return Convert((double)f, targetType, parameter, language);
            }
            if (value is int) return ((int)value).ToString();
            return "0";
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            string s = value as string;
            if (string.IsNullOrWhiteSpace(s))
            {
                // 不要写 0：输入过程中的空串会把滑块打回中点
                return DependencyProperty.UnsetValue;
            }

            s = s.Trim().Replace(',', '.');
            // 允许前导 + / -，以及输入中的末尾小数点
            if (s == "+" || s == "-" || s == "." || s == "+." || s == "-.")
            {
                return DependencyProperty.UnsetValue;
            }

            double d;
            if (double.TryParse(s, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out d))
            {
                return d;
            }

            return DependencyProperty.UnsetValue;
        }
    }
}
