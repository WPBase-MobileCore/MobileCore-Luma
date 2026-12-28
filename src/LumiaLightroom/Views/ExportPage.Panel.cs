using System;
using LumiaLightroom.Controls;
using LumiaLightroom.Data;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace LumiaLightroom.Views
{
    // Both XAML front ends use the same initialization order and export defaults.
    public sealed partial class ExportPage
    {
        private const int DefaultQuality = 92;
        private TouchSlider _qualitySlider;
        private ComboBox _qualityList;

        private double ExportQuality
        {
            get
            {
                if (_qualitySlider != null) return _qualitySlider.Value;
                return _qualityList != null && _qualityList.SelectedIndex >= 0
                    ? 100 - _qualityList.SelectedIndex : DefaultQuality;
            }
        }

        private void InitializeExportPanel()
        {
            try
            {
                InitializeComponent();
                PopulateSizes();
                InitializeQuality();
            }
            catch (Exception ex)
            {
                // Older XAML runtimes can reject a property while loading the panel.
                // Keep the original picker, renderer and file-save handlers available.
                App.LogCrash("ExportPage.Initialize 0x" + ex.HResult.ToString("X8"), ex);
                BuildBasicPanel();
            }
        }

        private void PopulateSizes()
        {
            // Never select index zero on an empty ComboBox, including in XAML.
            foreach (string size in PresetData.ExportSizes)
                SizeCombo.Items.Add(size);
            if (SizeCombo.Items.Count > 0) SizeCombo.SelectedIndex = 0;
        }

        private void InitializeQuality()
        {
            var style = Application.Current.Resources["TouchSliderBaseStyle"] as Style;
            if (style == null) throw new InvalidOperationException("Missing export slider style.");
            var slider = new TouchSlider
            {
                Style = style,
                TrackEditHistory = false,
                Minimum = 1,
                Maximum = 100,
                StepFrequency = 1,
                Value = DefaultQuality
            };
            QualityHost.Child = slider;
            slider.ApplyTemplate();
            QualityValueText.Text = DefaultQuality.ToString();
            slider.ValueChanged += (sender, args) =>
                QualityValueText.Text = ((int)Math.Round(args.NewValue)).ToString();
            _qualitySlider = slider;
        }

        // No application styles or custom controls are required for this path.
        private void BuildBasicPanel()
        {
            _qualitySlider = null;
            var panel = new StackPanel { Margin = new Thickness(12, 8, 12, 24) };
            panel.Children.Add(new TextBlock { Text = "格式" });
            FormatJpg = new RadioButton { Content = "JPG", IsChecked = true };
            FormatPng = new RadioButton { Content = "PNG" };
            FormatTiff = new RadioButton { Content = "TIFF" };
            panel.Children.Add(FormatJpg);
            panel.Children.Add(FormatPng);
            panel.Children.Add(FormatTiff);
            _qualityList = new ComboBox { Header = "质量（仅 JPG）", HorizontalAlignment = HorizontalAlignment.Stretch };
            for (int q = 100; q >= 1; q--) _qualityList.Items.Add(q.ToString());
            _qualityList.SelectedIndex = 100 - DefaultQuality;
            panel.Children.Add(_qualityList);
            SizeCombo = new ComboBox { Header = "尺寸", HorizontalAlignment = HorizontalAlignment.Stretch };
            PopulateSizes();
            panel.Children.Add(SizeCombo);
            ExportButton = new Button
            {
                Content = "导出",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 16, 0, 8)
            };
            ExportButton.Click += OnExportClick;
            panel.Children.Add(ExportButton);
            StatusText = new TextBlock { Text = "正在使用简易导出面板", TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(StatusText);
            Content = new ScrollViewer { Content = panel, HorizontalScrollMode = ScrollMode.Disabled };
        }
    }
}
