using System.Collections.Generic;
using LumiaLightroom.Models;

namespace LumiaLightroom.Data
{
    /// <summary>
    /// 内置配置数据：LUT 预设（含调色近似参数）、导出尺寸、贴纸库。
    /// </summary>
    public static class PresetData
    {
        public static IReadOnlyList<LutPreset> LutPresets { get; } = new List<LutPreset>
        {
            new LutPreset { Name = "原图", Category = "内置", PreviewFrom = "#9A9A9A", PreviewTo = "#C8C8C8", Intensity = 100 },
            new LutPreset { Name = "暖阳", Category = "内置", PreviewFrom = "#8A5A2A", PreviewTo = "#D8A86A", Intensity = 100,
                            GradeTemperature = 0.25f, GradeSaturation = 1.10f, GradeContrast = 0.05f },
            new LutPreset { Name = "冷调", Category = "内置", PreviewFrom = "#2A4A6A", PreviewTo = "#6A9AC8", Intensity = 100,
                            GradeTemperature = -0.25f, GradeSaturation = 1.02f },
            new LutPreset { Name = "胶片", Category = "内置", PreviewFrom = "#5A4A3A", PreviewTo = "#A89878", Intensity = 100,
                            GradeSaturation = 0.82f, GradeContrast = -0.08f, GradeFade = 1f },
            new LutPreset { Name = "黑白", Category = "内置", PreviewFrom = "#1A1A1A", PreviewTo = "#E6E6E6", Intensity = 100,
                            GradeSaturation = 0f, GradeContrast = 0.10f },
            new LutPreset { Name = "复古", Category = "内置", PreviewFrom = "#6A5A3A", PreviewTo = "#C8B888", Intensity = 100,
                            GradeTemperature = 0.18f, GradeSaturation = 0.75f, GradeFade = 0.8f },
            new LutPreset { Name = "青橙", Category = "内置", PreviewFrom = "#2A6A6A", PreviewTo = "#D88A4A", Intensity = 100,
                            GradeTemperature = 0.12f, GradeSaturation = 1.15f, GradeHue = -0.12f, GradeContrast = 0.10f },
            new LutPreset { Name = "森系", Category = "内置", PreviewFrom = "#2A4A2A", PreviewTo = "#8AC878", Intensity = 100,
                            GradeTint = -0.22f, GradeSaturation = 1.05f, GradeTemperature = -0.05f },
        };

        public static IReadOnlyList<string> ExportSizes { get; } = new List<string> { "原始", "长边 4096", "长边 2048", "长边 1024", "长边 720" };

        /// <summary>贴纸库：emoji 贴纸。</summary>
        public static IReadOnlyList<string> Stickers { get; } = new List<string>
        {
            "😀", "😎", "🥰", "❤️", "⭐", "🔥", "✨", "👍", "🌸", "🎬", "📷", "🌈"
        };
    }
}
