using System;
using System.Collections.Generic;
using LumiaLightroom.Data;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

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
            var session = PhotoSession.Current;
            LutPreset current = session.SelectedLut;
            IntensitySlider.EditTarget = current;
            IntensitySlider.IsEnabled = current != null;
            IntensityLabel.Text = current == null ? "先选择滤镜再调整强度" : "滤镜强度";
            _updatingUi = true;
            try
            {
                if (current != null)
                {
                    PresetStrip.SelectedItem = current;
                    IntensitySlider.Value = current.Intensity;
                }
                else if (PresetStrip.Items.Count > 0)
                {
                    PresetStrip.SelectedIndex = 0; // 「原图」
                    IntensitySlider.Value = 100;
                }
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private void OnPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingUi) return;
            var lut = PresetStrip.SelectedItem as LutPreset;
            var session = PhotoSession.Current;
            LutPreset selected = lut != null && lut.HasGrade ? lut : null;
            if (ReferenceEquals(selected, session.SelectedLut))
            {
                SyncLutUiFromSession();
                return;
            }

            session.PushHistory();
            session.SelectedLut = selected;
            SyncLutUiFromSession();
            session.InvalidatePreview();
        }

        private void OnIntensityChanged(object sender, LumiaLightroom.Controls.TouchSlider.ValueChangedEventArgs e)
        {
            if (_updatingUi) return;
            var session = PhotoSession.Current;
            LutPreset lut = session.SelectedLut;
            if (lut == null || Math.Abs(e.NewValue - lut.Intensity) < 0.0001) return;

            lut.Intensity = e.NewValue;
            session.InvalidatePreview();
        }

        private void OnSaveUserPresetClick(object sender, RoutedEventArgs e)
        {
            PresetPage.ShowSaveCurrentEditor(PhotoSession.Current.Adjust);
        }

        private void OnOpenUserPresetsClick(object sender, RoutedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root == null) return;
            if (root.CanGoBack) root.GoBack();
            HomePage home = root.Content as HomePage;
            if (home != null) home.OpenUserPresets();
            else root.Navigate(typeof(HomePage), "presets");
        }
    }
}
