using System;
using LumiaLightroom.Data;
using LumiaLightroom.Services;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Navigation;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// 编辑器页（新布局）：照片大预览占满全屏，
    /// 底部工具标签栏 + 可展开/折叠的工具面板，
    /// 浮动操作按钮在右上角。
    /// </summary>
    public sealed partial class EditorPage : Page
    {
        private bool _cropMode;
        private EditSnapshot _cropBefore;
        private long _cropGeneration;
        private long _lastEditGeneration;
        private bool _subscribed;
        private int _activeToolIndex = -1; // -1 表示没有展开工具面板
        private bool _effectsLoaded;
        private bool _layersLoaded;
        private bool _exportLoaded;
        private DispatcherTimer _panelAnimationTimer;
        private DateTime _panelAnimationStarted;
        private double _panelAnimationFrom;
        private double _panelAnimationTo;
        private bool _panelAnimationClosing;

        private const double PanelAnimationDurationMs = 220;
        private const double CommandBarHeightFallback = 52;

        public EditorPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            SizeChanged += OnPageSizeChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_subscribed)
            {
                ThemeManager.ThemeChanged += OnThemeChanged;
                PhotoSession.Current.History.Changed += OnHistoryChanged;
                PhotoSession.Current.SourceChanged += OnSessionSourceChanged;
                _subscribed = true;
            }
            _lastEditGeneration = PhotoSession.Current.EditGeneration;
            ApplyThemeLayout();
            UpdateUndoButton();
            // 缓存页再次进入时强制刷新预览（导入可能发生在本页缓存期间）
            Preview?.Invalidate();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            Preview?.CancelInteractions();
            if (_subscribed)
            {
                ThemeManager.ThemeChanged -= OnThemeChanged;
                PhotoSession.Current.History.Changed -= OnHistoryChanged;
                PhotoSession.Current.SourceChanged -= OnSessionSourceChanged;
                _subscribed = false;
            }
        }

        private void OnSessionSourceChanged(object sender, EventArgs e)
        {
            Preview?.CancelInteractions();
            _lastEditGeneration = PhotoSession.Current.EditGeneration;
            if (_cropMode) ExitCropMode();
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            ApplyThemeLayout();
        }

        private void ApplyThemeLayout()
        {
            bool classic = ThemeManager.Current == AppTheme.Classic;
            if (EditorCommandBarHost != null)
            {
                EditorCommandBarHost.HorizontalAlignment = classic
                    ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
                EditorCommandBarHost.Width = classic ? double.NaN : 360;
                EditorCommandBarHost.Height = classic ? 64 : 52;
            }
            if (ToolContentPanel != null)
            {
                ToolContentPanel.MaxHeight = classic ? 380 : 420;
            }
            ThemeManager.ApplyVisuals(this);
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            // The page is cached, but each navigation from the library starts at the photo preview.
            ResetToPreviewState();
            UpdateUndoButton();
            Preview?.Invalidate();
        }

        /// <summary>
        /// Handles the system Back button inside the editor.
        /// Returns true when the request was consumed by the editor.
        /// </summary>
        public bool HandleBackRequested()
        {
            if (_cropMode)
            {
                ExitCropMode();
                return true;
            }

            if (_activeToolIndex >= 0 || ToolContentPanel.Visibility == Visibility.Visible)
            {
                CollapseToolPanel();
                return true;
            }

            return false;
        }

        private void ResetToPreviewState()
        {
            Preview?.CancelInteractions();
            if (_cropMode) ExitCropMode();
            _activeToolIndex = -1;
            ToolContentPanel.Height = 0;
            ToolContentPanel.Visibility = Visibility.Collapsed;
            StopPanelAnimation();
            PreviewHost.Margin = new Thickness(0);
            EditorCommandBar.IsHitTestVisible = true;
            EditPageContent.Visibility = Visibility.Collapsed;
            EffectsPageContent.Visibility = Visibility.Collapsed;
            LayersPageContent.Visibility = Visibility.Collapsed;
            ExportPageContent.Visibility = Visibility.Collapsed;
            CropBar.Visibility = Visibility.Collapsed;
            CompareToggle.IsChecked = false;
            Preview.DragTarget = PreviewDragTarget.None;
            Preview.ShowOriginal = false;
            UpdateTabButtonStates();
        }

        private void OnHistoryChanged(object sender, EventArgs e)
        {
            long generation = PhotoSession.Current.EditGeneration;
            if (_lastEditGeneration != generation)
            {
                _lastEditGeneration = generation;
                Preview?.CancelInteractions();
                if (_cropMode) ExitCropMode();
            }
            UpdateUndoButton();
        }

        private void UpdateUndoButton()
        {
            if (UndoButton != null)
            {
                UndoButton.IsEnabled = PhotoSession.Current.History.CanUndo;
            }
        }

        // ---- 工具标签栏点击 ----

        private void OnToolTabClick(object sender, RoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            int tabIndex;
            if (element == null || !int.TryParse(element.Tag?.ToString(), out tabIndex))
                return;

            if (_activeToolIndex == tabIndex)
            {
                // 点击已激活的标签，收起面板
                CollapseToolPanel();
            }
            else
            {
                // 展开新面板
                ExpandToolPanel(tabIndex);
            }
        }

        /// <summary>
        /// 展开指定索引的工具面板
        /// </summary>
        private void ExpandToolPanel(int tabIndex)
        {
            Preview?.CancelInteractions();
            bool panelWasVisible = ToolContentPanel.Visibility == Visibility.Visible;
            _activeToolIndex = tabIndex;

            // 确保工具内容面板可见
            ToolContentPanel.Visibility = Visibility.Visible;

            // 隐藏所有工具内容
            EditPageContent.Visibility = Visibility.Collapsed;
            EffectsPageContent.Visibility = Visibility.Collapsed;
            LayersPageContent.Visibility = Visibility.Collapsed;
            ExportPageContent.Visibility = Visibility.Collapsed;

            // 显示对应工具内容
            switch (tabIndex)
            {
                case 0: // 调色
                    EditPageContent.Visibility = Visibility.Visible;
                    Preview.DragTarget = PreviewDragTarget.None;
                    break;
                case 1: // 效果
                    EnsureEffectsLoaded();
                    EffectsPageContent.Visibility = Visibility.Visible;
                    Preview.DragTarget = PreviewDragTarget.Focus;
                    break;
                case 2: // 图层
                    EnsureLayersLoaded();
                    LayersPageContent.Visibility = Visibility.Visible;
                    Preview.DragTarget = PreviewDragTarget.Layers;
                    break;
                case 3: // 导出
                    EnsureExportLoaded();
                    ExportPageContent.Visibility = Visibility.Visible;
                    Preview.DragTarget = PreviewDragTarget.None;
                    break;
            }

            double targetHeight = Math.Min(CalculateToolPanelHeight(), 420);
            if (panelWasVisible)
            {
                // Switching tabs keeps the sheet in place; replaying the open animation
                // would visibly collapse and re-expand the preview.
                StopPanelAnimation();
                ToolContentPanel.Height = targetHeight;
                UpdatePreviewBottomMargin(targetHeight);
            }
            else
            {
                ToolContentPanel.Height = 0;
                StartPanelAnimation(targetHeight, closing: false);
            }
            UpdateTabButtonStates();

            Preview?.Invalidate();
        }

        /// <summary>
        /// 收起工具面板
        /// </summary>
        private void CollapseToolPanel()
        {
            Preview?.CancelInteractions();
            _activeToolIndex = -1;
            StartPanelAnimation(0, closing: true);
            EditPageContent.Visibility = Visibility.Collapsed;
            EffectsPageContent.Visibility = Visibility.Collapsed;
            LayersPageContent.Visibility = Visibility.Collapsed;
            ExportPageContent.Visibility = Visibility.Collapsed;

            Preview.DragTarget = PreviewDragTarget.None;
            UpdateTabButtonStates();
        }

        private void StartPanelAnimation(double targetHeight, bool closing)
        {
            StopPanelAnimation();
            _panelAnimationClosing = closing;
            _panelAnimationFrom = ToolContentPanel.Visibility == Visibility.Visible
                ? ToolContentPanel.Height
                : 0;
            _panelAnimationTo = Math.Max(0, targetHeight);
            _panelAnimationStarted = DateTime.UtcNow;

            if (!closing)
            {
                ToolContentPanel.Visibility = Visibility.Visible;
            }

            if (Math.Abs(_panelAnimationTo - _panelAnimationFrom) < 0.5)
            {
                CompletePanelAnimation();
                return;
            }

            _panelAnimationTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16),
            };
            _panelAnimationTimer.Tick += OnPanelAnimationTick;
            _panelAnimationTimer.Start();
        }

        private void OnPanelAnimationTick(object sender, object e)
        {
            double progress = (DateTime.UtcNow - _panelAnimationStarted).TotalMilliseconds / PanelAnimationDurationMs;
            if (progress >= 1)
            {
                CompletePanelAnimation();
                return;
            }

            // Ease-out on open and ease-in on close.
            double eased = _panelAnimationClosing
                ? progress * progress
                : 1 - Math.Pow(1 - progress, 3);
            double height = _panelAnimationFrom + (_panelAnimationTo - _panelAnimationFrom) * eased;
            ToolContentPanel.Height = height;
            UpdatePreviewBottomMargin(height);
        }

        private void CompletePanelAnimation()
        {
            StopPanelAnimation();
            ToolContentPanel.Height = _panelAnimationTo;
            UpdatePreviewBottomMargin(_panelAnimationTo);
            if (_panelAnimationClosing)
            {
                ToolContentPanel.Visibility = Visibility.Collapsed;
                PreviewHost.Margin = new Thickness(0);
            }
        }

        private void StopPanelAnimation()
        {
            if (_panelAnimationTimer == null) return;
            _panelAnimationTimer.Stop();
            _panelAnimationTimer.Tick -= OnPanelAnimationTick;
            _panelAnimationTimer = null;
        }

        private void UpdatePreviewBottomMargin(double panelHeight)
        {
            double commandBarHeight = EditorCommandBar.ActualHeight > 0
                ? EditorCommandBar.ActualHeight
                : (ThemeManager.Current == AppTheme.Classic ? 64 : CommandBarHeightFallback);
            PreviewHost.Margin = new Thickness(0, 0, 0, commandBarHeight + panelHeight);
        }

        /// <summary>
        /// 计算工具面板的目标高度（占屏幕高度的 40% 或固定最大高度）
        /// </summary>
        private double CalculateToolPanelHeight()
        {
            // 获取可用高度
            double availableHeight = RootGrid.ActualHeight;
            // 工具面板最大高度：可用高度的 50%，但不超过 400px
            double maxHeight = Math.Min(availableHeight * 0.5, 360);
            // 最小高度：200px
            return Math.Max(maxHeight, 180);
        }

        /// <summary>
        /// 更新标签按钮的视觉状态
        /// </summary>
        private void UpdateTabButtonStates()
        {
            // 这里可以通过 VisualStateManager 或手动设置样式来实现
            // 简单起见，这里只是占位，实际项目中可以添加选中状态的样式
        }

        // ---- 延迟加载工具页面 ----

        private void EnsureEffectsLoaded()
        {
            if (_effectsLoaded) return;
            try
            {
                var effectsPage = new EffectsPage();
                EffectsPageContent.Children.Clear();
                EffectsPageContent.Children.Add(effectsPage);
                _effectsLoaded = true;
            }
            catch (Exception ex)
            {
                App.LogCrash("EditorPage.EnsureEffectsLoaded", ex);
                EffectsPageContent.Children.Clear();
                EffectsPageContent.Children.Add(new TextBlock
                {
                    Text = "效果面板加载失败：\n" + ex.Message,
                    Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.OrangeRed),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(12),
                });
            }
        }

        private void EnsureLayersLoaded()
        {
            if (_layersLoaded) return;
            try
            {
                var layersPage = new LayersPage();
                LayersPageContent.Children.Clear();
                LayersPageContent.Children.Add(layersPage);
                _layersLoaded = true;
            }
            catch (Exception ex)
            {
                App.LogCrash("EditorPage.EnsureLayersLoaded", ex);
                LayersPageContent.Children.Clear();
                LayersPageContent.Children.Add(new TextBlock
                {
                    Text = "图层面板加载失败：\n" + ex.Message,
                    Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.OrangeRed),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(12),
                });
            }
        }

        private void EnsureExportLoaded()
        {
            if (_exportLoaded) return;
            try
            {
                var exportPage = new ExportPage();
                ExportPageContent.Children.Clear();
                ExportPageContent.Children.Add(exportPage);
                _exportLoaded = true;
            }
            catch (Exception ex)
            {
                App.LogCrash("EditorPage.EnsureExportLoaded", ex);
                ExportPageContent.Children.Clear();
                ExportPageContent.Children.Add(new TextBlock
                {
                    Text = "导出面板加载失败：\n" + ex.Message,
                    Foreground = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.OrangeRed),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(12),
                });
            }
        }

        // ---- 更多操作菜单 ----

        private void OnMoreActionsClick(object sender, RoutedEventArgs e)
        {
            // Flyout 已经通过 XAML 定义，这里不需要额外处理
        }

        // ---- 浮动操作按钮 ----

        private void OnCompareChanged(object sender, RoutedEventArgs e)
        {
            if (Preview != null)
            {
                Preview.ShowOriginal = CompareToggle.IsChecked == true;
            }
        }

        // ---- 裁剪相关 ----

        private void OnCropButtonClick(object sender, RoutedEventArgs e)
        {
            if (_cropMode) return;
            Preview?.CancelInteractions();
            _cropMode = true;
            _cropBefore = EditHistory.Capture(PhotoSession.Current);
            _cropGeneration = PhotoSession.Current.EditGeneration;

            // 裁剪框针对当前已经裁剪后的画面；应用时把草稿合并回现有边距
            Preview.BeginCrop();
            CropBar.Visibility = Visibility.Visible;
            EditorCommandBar.IsHitTestVisible = false;
            Preview.IsHitTestVisible = true;
            CropStatusText.Text = "拖边/角调整，拖框内移动";
        }

        private void OnCropDraftChanged(object sender, CropChangedEventArgs e)
        {
            if (!_cropMode || e == null) return;
            double keepW = Math.Max(0.1, 1.0 - e.Left - e.Right);
            double keepH = Math.Max(0.1, 1.0 - e.Top - e.Bottom);
            CropStatusText.Text = string.Format("自由裁切 · 保留 {0:0}% × {1:0}%", keepW * 100, keepH * 100);
        }

        private void OnCropResetClick(object sender, RoutedEventArgs e)
        {
            Preview?.CancelInteractions();
            Preview.BeginCrop();
        }

        private void OnCropCancelClick(object sender, RoutedEventArgs e)
        {
            ExitCropMode();
        }

        private void OnCropApplyClick(object sender, RoutedEventArgs e)
        {
            if (!_cropMode) return;
            Preview?.CancelInteractions();
            if (_cropGeneration != PhotoSession.Current.EditGeneration)
            {
                ExitCropMode();
                return;
            }
            CropChangedEventArgs draft = Preview.GetCropDraft();
            var adj = PhotoSession.Current.Adjust;

            // 新草稿相对于当前已裁画面，映射到旋转后原图的归一化边距
            double currentW = Math.Max(0.1, 1.0 - adj.CropLeft - adj.CropRight);
            double currentH = Math.Max(0.1, 1.0 - adj.CropTop - adj.CropBottom);
            double newLeft = adj.CropLeft + draft.Left * currentW;
            double newRight = adj.CropRight + draft.Right * currentW;
            double newTop = adj.CropTop + draft.Top * currentH;
            double newBottom = adj.CropBottom + draft.Bottom * currentH;

            bool changed = Math.Abs(draft.Left) > 0.0005 || Math.Abs(draft.Right) > 0.0005 ||
                           Math.Abs(draft.Top) > 0.0005 || Math.Abs(draft.Bottom) > 0.0005;
            if (changed && _cropBefore != null)
            {
                PhotoSession.Current.History.Push(_cropBefore);
            }

            adj.CropLeft = newLeft;
            adj.CropRight = newRight;
            adj.CropTop = newTop;
            adj.CropBottom = newBottom;
            adj.FocusX = 0.5;
            adj.FocusY = 0.5;
            ExitCropMode();
        }

        private void ExitCropMode()
        {
            Preview?.CancelInteractions();
            _cropMode = false;
            _cropBefore = null;
            Preview.CancelCrop();
            CropBar.Visibility = Visibility.Collapsed;
            EditorCommandBar.IsHitTestVisible = true;
        }

        private void OnCropRatioClick(object sender, RoutedEventArgs e)
        {
            MenuFlyoutItem item = sender as MenuFlyoutItem;
            if (item == null || item.Tag == null) return;
            Preview?.CancelInteractions();
            string tag = item.Tag as string ?? item.Tag.ToString();
            ApplyCenteredCrop(tag);
        }

        /// <summary>
        /// 按目标宽高比在旋转后画面上居中裁剪。
        /// free = 清除裁剪。
        /// </summary>
        private void ApplyCenteredCrop(string ratioTag)
        {
            Preview?.CancelInteractions();
            PhotoSession.Current.PushHistory();
            var adj = PhotoSession.Current.Adjust;

            if (string.Equals(ratioTag, "free", StringComparison.OrdinalIgnoreCase))
            {
                adj.ResetCrop();
                PhotoSession.Current.InvalidatePreview();
                return;
            }

            double targetAspect;
            switch (ratioTag)
            {
                case "1:1": targetAspect = 1.0; break;
                case "4:5": targetAspect = 4.0 / 5.0; break;
                case "3:2": targetAspect = 3.0 / 2.0; break;
                case "16:9": targetAspect = 16.0 / 9.0; break;
                default:
                    adj.ResetCrop();
                    PhotoSession.Current.InvalidatePreview();
                    return;
            }

            // 相对「旋转后全图」的 1×1 画布计算居中裁剪边距
            // 源宽高比未知时用当前会话位图；失败则按 3:2 近似
            double srcAspect = 3.0 / 2.0;
            try
            {
                var task = PhotoSession.Current.GetSourceBitmapAsync();
                if (task.IsCompleted && task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && task.Result != null)
                {
                    var bmp = task.Result;
                    bool swap = (adj.RotationSteps % 4 + 4) % 4 % 2 == 1;
                    double w = swap ? bmp.Size.Height : bmp.Size.Width;
                    double h = swap ? bmp.Size.Width : bmp.Size.Height;
                    if (h > 0) srcAspect = w / h;
                }
            }
            catch { /* 用默认宽高比 */ }

            double cropLeft = 0, cropRight = 0, cropTop = 0, cropBottom = 0;
            if (srcAspect > targetAspect)
            {
                // 源更宽：裁左右
                double keep = targetAspect / srcAspect;
                double margin = (1.0 - keep) / 2.0;
                cropLeft = margin;
                cropRight = margin;
            }
            else if (srcAspect < targetAspect)
            {
                // 源更高：裁上下
                double keep = srcAspect / targetAspect;
                double margin = (1.0 - keep) / 2.0;
                cropTop = margin;
                cropBottom = margin;
            }

            adj.CropLeft = cropLeft;
            adj.CropRight = cropRight;
            adj.CropTop = cropTop;
            adj.CropBottom = cropBottom;
            // 裁剪后焦点落回中心，避免虚化焦点跑出画面
            adj.FocusX = 0.5;
            adj.FocusY = 0.5;
            PhotoSession.Current.InvalidatePreview();
        }

        // ---- 全局命令 ----

        private void OnUndoClick(object sender, RoutedEventArgs e)
        {
            Preview?.CancelInteractions();
            if (_cropMode) ExitCropMode();
            if (PhotoSession.Current.Undo(PresetData.LutPresets))
            {
                UpdateUndoButton();
            }
        }

        private void OnAutoEnhanceClick(object sender, RoutedEventArgs e)
        {
            Preview?.CancelInteractions();
            var adj = PhotoSession.Current.Adjust;
            if (Math.Abs(adj.Exposure - 8) < 0.0001 &&
                Math.Abs(adj.Contrast - 12) < 0.0001 &&
                Math.Abs(adj.Highlights + 10) < 0.0001 &&
                Math.Abs(adj.Shadows - 12) < 0.0001 &&
                Math.Abs(adj.Vibrance - 18) < 0.0001 &&
                Math.Abs(adj.Clarity - 10) < 0.0001 &&
                Math.Abs(adj.Sharpness - 15) < 0.0001)
            {
                return;
            }
            PhotoSession.Current.PushHistory();
            adj.Exposure = 8;
            adj.Contrast = 12;
            adj.Highlights = -10;
            adj.Shadows = 12;
            adj.Vibrance = 18;
            adj.Clarity = 10;
            adj.Sharpness = 15;
            PhotoSession.Current.InvalidatePreview();
        }

        private void OnRotateClick(object sender, RoutedEventArgs e)
        {
            Preview?.CancelInteractions();
            PhotoSession.Current.PushHistory();
            var adj = PhotoSession.Current.Adjust;
            adj.RotationSteps = (adj.RotationSteps + 1) % 4;
            PhotoSession.Current.InvalidatePreview();
        }

        private void OnResetClick(object sender, RoutedEventArgs e)
        {
            Preview?.CancelInteractions();
            PhotoSession.Current.PushHistory();
            var session = PhotoSession.Current;
            session.Adjust.Reset();
            // 重置时清 LUT / 图层 / 对焦掩膜，与换片行为一致；不释放源图
            session.Layers.Clear();
            session.SelectedLayer = null;
            session.SelectedLut = null;
            session.SetAutoFocusMask(null);
            session.InvalidatePreview();
        }

        // ---- 尺寸变化处理 ----

        private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
        {
            // 如果工具面板是展开的，重新计算高度
            if (_activeToolIndex >= 0 && ToolContentPanel.Visibility == Visibility.Visible)
            {
                double newHeight = CalculateToolPanelHeight();
                if (_panelAnimationTimer == null)
                {
                    ToolContentPanel.Height = Math.Min(newHeight, 420);
                    UpdatePreviewBottomMargin(ToolContentPanel.Height);
                }
            }
        }
    }
}
