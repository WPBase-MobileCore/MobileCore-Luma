using System;
using System.Collections.Generic;
using LumiaLightroom.Data;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// 调色面板：滤镜（LUT 预设 + 强度）、色彩曲线、基础/光线/颜色/细节滑块。
    /// 全部状态写入 PhotoSession 共享编辑状态，预览由编辑器页的画布统一渲染。
    /// </summary>
    public sealed partial class EditPage : UserControl
    {
        /// <summary>共享调整参数，滑块 x:Bind 到此。</summary>
        public AdjustmentSettings Adjust => PhotoSession.Current.Adjust;

        public IReadOnlyList<LutPreset> LutPresets { get; } = PresetData.LutPresets;

        private bool _updatingUi;
        private bool _subscribed;

        public EditPage()
        {
            InitializeComponent();
            ThemeManager.ApplyVisuals(this);
            DataContext = this;
            Loaded += OnPageLoaded;
            Unloaded += OnPageUnloaded;
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            if (!_subscribed)
            {
                PhotoSession.Current.PreviewInvalidated += OnSessionPreviewInvalidated;
                PhotoSession.Current.SourceChanged += OnSessionSourceChanged;
                _subscribed = true;
            }
            SyncLutUiFromSession();
        }

        private void OnPageUnloaded(object sender, RoutedEventArgs e)
        {
            if (_subscribed)
            {
                PhotoSession.Current.PreviewInvalidated -= OnSessionPreviewInvalidated;
                PhotoSession.Current.SourceChanged -= OnSessionSourceChanged;
                _subscribed = false;
            }
        }

        private void OnSessionPreviewInvalidated(object sender, EventArgs e) => SyncLutUiFromSession();
        private void OnSessionSourceChanged(object sender, EventArgs e) => SyncLutUiFromSession();

        private void SyncLutUiFromSession()
        {
            _updatingUi = true;
            LutPreset current = PhotoSession.Current.SelectedLut;
            if (current != null)
            {
                PresetStrip.SelectedItem = current;
                IntensitySlider.Value = current.Intensity;
            }
            else if (PresetStrip.Items.Count > 0)
            {
                PresetStrip.SelectedIndex = 0; // 「原图」
            }
            _updatingUi = false;
        }

        private void OnPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingUi) return;
            var lut = PresetStrip.SelectedItem as LutPreset;
            PhotoSession.Current.PushHistory();
            PhotoSession.Current.SelectedLut = lut != null && lut.HasGrade ? lut : null;
            if (lut != null)
            {
                _updatingUi = true;
                IntensitySlider.Value = lut.Intensity;
                _updatingUi = false;
            }
            PhotoSession.Current.InvalidatePreview();
        }

        private void OnIntensityChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_updatingUi) return;
            LutPreset lut = PhotoSession.Current.SelectedLut;
            if (lut != null)
            {
                lut.Intensity = e.NewValue;
                PhotoSession.Current.InvalidatePreview();
            }
        }
    }
}
