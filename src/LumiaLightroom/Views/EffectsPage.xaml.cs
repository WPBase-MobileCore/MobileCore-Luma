using System;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using Microsoft.Graphics.Canvas;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// 效果页：虚化（圆形/移轴/自动人像）、马赛克、暗角。
    /// 自动人像模式首次启用时用 U²-Net 分割主体，结果缓存在会话中，换图后重算。
    /// </summary>
    public sealed partial class EffectsPage : UserControl
    {
        public AdjustmentSettings Adjust => PhotoSession.Current.Adjust;

        private bool _computing;

        public EffectsPage()
        {
            InitializeComponent();
            ThemeManager.ApplyVisuals(this);
            DataContext = this;
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            switch (Adjust.BlurMode)
            {
                case 1: BlurCircle.IsChecked = true; break;
                case 2: BlurLinear.IsChecked = true; break;
                case 3: BlurAuto.IsChecked = true; break;
                default: BlurNone.IsChecked = true; break;
            }
        }

        private async void OnBlurModeChecked(object sender, RoutedEventArgs e)
        {
            RadioButton rb = sender as RadioButton;
            if (rb == null || rb.Tag == null) return;
            int mode = int.Parse((string)rb.Tag);
            if (Adjust.BlurMode != mode)
            {
                PhotoSession.Current.PushHistory();
            }
            Adjust.BlurMode = mode;

            // 确保强度有默认可见值（避免历史重置/旧会话写成 0 后“模糊没用”）
            if (mode != 0 && Adjust.BlurStrength < 1)
            {
                Adjust.BlurStrength = 55;
            }

            if (mode == 3)
            {
                if (PhotoSession.Current.AutoFocusMask == null && !_computing)
                {
                    _computing = true;
                    AutoStatus.Text = "正在识别主体…";
                    try
                    {
                        CanvasBitmap src = await PhotoSession.Current.GetSourceBitmapAsync();
                        CanvasBitmap mask = await AutoFocusService.ComputeMaskAsync(src);
                        PhotoSession.Current.SetAutoFocusMask(mask);
                        AutoStatus.Text = mask != null
                            ? $"已识别主体（{AutoFocusService.LastBackendName}），背景将被虚化"
                            : "识别失败，已回退为圆形虚化";
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine("EffectsPage auto focus failed: " + ex);
                        AutoStatus.Text = "识别失败，已回退为圆形虚化";
                    }
                    finally
                    {
                        _computing = false;
                        PhotoSession.Current.InvalidatePreview();
                    }
                }
            }
            else if (mode == 0)
            {
                AutoStatus.Text = "";
            }
            else
            {
                AutoStatus.Text = mode == 1 ? "拖预览可移动焦点 · 调强度看虚化"
                    : mode == 2 ? "移轴：拖预览移动清晰带"
                    : "";
            }
            PhotoSession.Current.InvalidatePreview();
        }
    }
}
