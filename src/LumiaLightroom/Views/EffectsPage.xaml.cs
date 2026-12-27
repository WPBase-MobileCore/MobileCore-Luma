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
        private bool _subscribed;
        private bool _syncing;
        private int _autoRequestId;
        private long _autoGeneration;
        private bool _autoFailed;

        public EffectsPage()
        {
            InitializeComponent();
            ThemeManager.ApplyVisuals(this);
            DataContext = this;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_subscribed)
            {
                PhotoSession.Current.PreviewInvalidated += OnSessionPreviewInvalidated;
                PhotoSession.Current.SourceChanged += OnSessionSourceChanged;
                _subscribed = true;
            }
            SyncFromSession();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            InvalidateAutoRequest();
            if (_subscribed)
            {
                PhotoSession.Current.PreviewInvalidated -= OnSessionPreviewInvalidated;
                PhotoSession.Current.SourceChanged -= OnSessionSourceChanged;
                _subscribed = false;
            }
        }

        private void OnSessionPreviewInvalidated(object sender, EventArgs e) => SyncFromSession();
        private void OnSessionSourceChanged(object sender, EventArgs e) => SyncFromSession();

        private void SyncFromSession()
        {
            if (_syncing) return;
            var session = PhotoSession.Current;
            if (_autoGeneration != session.EditGeneration ||
                (session.Adjust.BlurMode != 3 && _computing))
            {
                _autoGeneration = session.EditGeneration;
                InvalidateAutoRequest();
            }

            _syncing = true;
            try
            {
                switch (session.Adjust.BlurMode)
                {
                    case 1: BlurCircle.IsChecked = true; break;
                    case 2: BlurLinear.IsChecked = true; break;
                    case 3: BlurAuto.IsChecked = true; break;
                    default: BlurNone.IsChecked = true; break;
                }
                UpdateAutoStatus();
            }
            finally
            {
                _syncing = false;
            }
        }

        private async void OnBlurModeChecked(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            RadioButton rb = sender as RadioButton;
            if (rb == null || rb.Tag == null) return;
            int mode = int.Parse((string)rb.Tag);
            var session = PhotoSession.Current;
            bool modeChanged = session.Adjust.BlurMode != mode;
            if (mode != 3 || modeChanged) InvalidateAutoRequest();
            if (modeChanged)
            {
                session.PushHistory();
            }
            session.Adjust.BlurMode = mode;

            // 确保强度有默认可见值（避免历史重置/旧会话写成 0 后“模糊没用”）
            if (mode != 0 && session.Adjust.BlurStrength < 1)
            {
                session.Adjust.BlurStrength = 55;
            }

            if (mode == 3)
            {
                await StartAutoRequestAsync(session);
            }
            UpdateAutoStatus();
            session.InvalidatePreview();
        }

        private async System.Threading.Tasks.Task StartAutoRequestAsync(PhotoSession session)
        {
            if (session.AutoFocusMask != null || _computing) return;

            int requestId = ++_autoRequestId;
            long generation = session.EditGeneration;
            var source = session.File;
            _autoGeneration = generation;
            _computing = true;
            _autoFailed = false;
            AutoStatus.Text = "正在识别主体…";

            try
            {
                CanvasBitmap src = await session.GetSourceBitmapAsync();
                if (!IsAutoRequestCurrent(requestId, session, generation, source)) return;
                if (src == null)
                {
                    _autoFailed = true;
                    AutoStatus.Text = "识别失败，已回退为圆形虚化";
                    return;
                }

                CanvasBitmap mask = await AutoFocusService.ComputeMaskAsync(src);
                if (!IsAutoRequestCurrent(requestId, session, generation, source))
                {
                    SafeDispose(mask);
                    return;
                }

                if (mask != null)
                {
                    session.SetAutoFocusMask(mask);
                    _autoFailed = false;
                    AutoStatus.Text = $"已识别主体（{AutoFocusService.LastBackendName}），背景将被虚化";
                }
                else
                {
                    _autoFailed = true;
                    AutoStatus.Text = "识别失败，已回退为圆形虚化";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("EffectsPage auto focus failed: " + ex);
                if (IsAutoRequestCurrent(requestId, session, generation, source))
                {
                    _autoFailed = true;
                    AutoStatus.Text = "识别失败，已回退为圆形虚化";
                }
            }
            finally
            {
                if (IsAutoRequestCurrent(requestId, session, generation, source))
                {
                    _computing = false;
                }
            }
        }

        private bool IsAutoRequestCurrent(int requestId, PhotoSession session, long generation, object source)
        {
            return _subscribed && _autoRequestId == requestId &&
                ReferenceEquals(PhotoSession.Current, session) &&
                _autoGeneration == generation && session.EditGeneration == generation &&
                ReferenceEquals(session.File, source) && session.Adjust.BlurMode == 3;
        }

        private void InvalidateAutoRequest()
        {
            _autoRequestId++;
            _computing = false;
            _autoFailed = false;
        }

        private void UpdateAutoStatus()
        {
            var session = PhotoSession.Current;
            int mode = session.Adjust.BlurMode;
            if (mode == 0)
            {
                AutoStatus.Text = "";
            }
            else if (mode == 1)
            {
                AutoStatus.Text = "拖预览可移动焦点 · 调强度看虚化";
            }
            else if (mode == 2)
            {
                AutoStatus.Text = "移轴：拖预览移动清晰带";
            }
            else if (session.AutoFocusMask != null)
            {
                AutoStatus.Text = $"已识别主体（{AutoFocusService.LastBackendName}），背景将被虚化";
            }
            else if (_computing)
            {
                AutoStatus.Text = "正在识别主体…";
            }
            else if (_autoFailed)
            {
                AutoStatus.Text = "识别失败，已回退为圆形虚化";
            }
            else
            {
                AutoStatus.Text = "尚未识别主体";
            }
        }

        private static void SafeDispose(CanvasBitmap bitmap)
        {
            if (bitmap == null) return;
            try { bitmap.Dispose(); } catch { }
        }
    }
}
