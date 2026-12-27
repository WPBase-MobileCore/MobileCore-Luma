using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;

namespace LumiaLightroom.Views
{
    /// <summary>预览画布上指针拖动的对象。</summary>
    public enum PreviewDragTarget
    {
        None,
        Layers,
        Focus,
        Crop,
    }

    /// <summary>自由裁剪草稿（相对当前预览图的归一化边界）。</summary>
    public sealed class CropChangedEventArgs : EventArgs
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Right { get; set; }
        public double Bottom { get; set; }
    }

    /// <summary>
    /// 共享实时预览：渲染完整效果链 + 叠加图层，
    /// 支持拖动图层 / 拖动虚化焦点、原图对比。
    /// 各编辑页各放一个实例，全部读取 PhotoSession 共享状态。
    /// 预览仅持有源位图引用（所有权在 PhotoSession），滑块变更经 debounce 后重绘。
    /// </summary>
    public sealed partial class PreviewControl : UserControl
    {
        // 滑块节流：W10M 上 33ms 仍会打满 GPU/CPU，约 12–15fps 更稳
        private const int InvalidateDebounceMs = 80;
        // 预览代理图最长边；效果链跑在小图上，导出仍用全分辨率
        private const float PreviewMaxEdge = 720f;

        /// <summary>本页画布上拖动操作的目标（XAML 里设置）。</summary>
        private PreviewDragTarget _dragTarget;
        public PreviewDragTarget DragTarget
        {
            get { return _dragTarget; }
            set
            {
                if (_dragTarget == value) return;
                _dragTarget = value;
                EndCanvasDrag();
            }
        }

        private CanvasBitmap _source;
        /// <summary>降采样预览源（本控件拥有）；小图时为 null，直接用 _source。</summary>
        private CanvasBitmap _previewProxy;
        private bool _subscribed;
        private bool _showOriginal;

        public bool ShowOriginal
        {
            get { return _showOriginal; }
            set
            {
                _showOriginal = value;
                if (CompareToggle != null) CompareToggle.IsChecked = value;
                ScheduleInvalidate(immediate: true);
            }
        }

        // 换图加载世代：丢弃过期的 LoadSourceAsync 结果
        private int _loadGeneration;

        // 滑块 debounce：拖动过程中合并重绘
        private DispatcherTimer _invalidateTimer;
        private DispatcherTimer _settleTimer;
        private bool _previewFast = true;
        private DateTime _lastFastInvalidate;

        // 最近一次绘制的图像区域（用于坐标换算与命中测试）
        private double _dx, _dy, _drawW, _drawH;
        private readonly List<Tuple<OverlayLayer, Windows.Foundation.Rect>> _layerHits =
            new List<Tuple<OverlayLayer, Windows.Foundation.Rect>>();

        private OverlayLayer _dragLayer;
        private bool _draggingFocus;
        private uint _pointerId;
        private Pointer _activePointer;
        private Windows.Foundation.Point _pointerStart;
        private long _pointerGeneration;
        private bool _pointerCaptured;
        private bool _pointerHistoryPushed;
        private PreviewDragTarget _pointerTarget;

        // 自由裁剪草稿：拖动期间不修改 AdjustmentSettings，点「应用」时一次提交
        private double _cropDraftLeft;
        private double _cropDraftTop;
        private double _cropDraftRight;
        private double _cropDraftBottom;
        private CropHandle _cropHandle;

        private enum CropHandle
        {
            None, Move, Left, Top, Right, Bottom,
            TopLeft, TopRight, BottomLeft, BottomRight,
        }

        public event EventHandler<CropChangedEventArgs> CropDraftChanged;

        private static PhotoSession Session => PhotoSession.Current;

        public PreviewControl()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            UpdateSourceDisplay();
            if (!_subscribed)
            {
                Session.Adjust.PropertyChanged += OnAdjustChanged;
                Session.SourceChanged += OnSourceChanged;
                Session.PreviewInvalidated += OnPreviewInvalidated;
                _subscribed = true;
            }

            // 关键：EditorPage 使用 NavigationCacheMode.Required 时，从库返回再导入
            // SetFile 的 SourceChanged 发生在本控件 Unloaded（已退订）之后；
            // CreateResources 也不会再次触发。必须在每次 Loaded 时重载位图。
            await LoadSourceAsync();
            ScheduleInvalidate(immediate: true);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_subscribed)
            {
                Session.Adjust.PropertyChanged -= OnAdjustChanged;
                Session.SourceChanged -= OnSourceChanged;
                Session.PreviewInvalidated -= OnPreviewInvalidated;
                _subscribed = false;
            }
            StopInvalidateTimer();
            if (_settleTimer != null) _settleTimer.Stop();
            EndCanvasDrag();
            // 不 Dispose _source：所有权在 PhotoSession
            _source = null;
            DisposePreviewProxy();
        }

        public void Invalidate() => ScheduleInvalidate(immediate: true);

        /// <summary>Cancel any active canvas gesture before a panel/mode change.</summary>
        public void CancelInteractions() => EndCanvasDrag();

        /// <summary>进入自由裁剪模式。草稿相对当前画面，默认覆盖全图。</summary>
        public void BeginCrop()
        {
            DragTarget = PreviewDragTarget.Crop;
            _cropDraftLeft = 0;
            _cropDraftTop = 0;
            _cropDraftRight = 0;
            _cropDraftBottom = 0;
            _cropHandle = CropHandle.None;
            ScheduleInvalidate(immediate: true);
            NotifyCropDraftChanged();
        }

        public void CancelCrop()
        {
            if (DragTarget == PreviewDragTarget.Crop) DragTarget = PreviewDragTarget.None;
            _cropHandle = CropHandle.None;
            ScheduleInvalidate(immediate: true);
        }

        public CropChangedEventArgs GetCropDraft()
        {
            return new CropChangedEventArgs
            {
                Left = _cropDraftLeft,
                Top = _cropDraftTop,
                Right = _cropDraftRight,
                Bottom = _cropDraftBottom,
            };
        }

        private void OnAdjustChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // 拖动中走轻量预览；松手后再出高质量虚化
            _previewFast = true;
            string name = e != null ? e.PropertyName : null;
            if (name == "BlurMode")
            {
                RebuildPreviewProxy();
            }
            ScheduleInvalidate(immediate: false);
            ScheduleSettle();
        }

        private void OnPreviewInvalidated(object sender, EventArgs e)
            => ScheduleInvalidate(immediate: true);

        private async void OnSourceChanged(object sender, EventArgs e)
        {
            // 同步丢弃旧引用，让 PhotoSession 随后 Dispose 时安全
            _source = null;
            DisposePreviewProxy();
            UpdateSourceDisplay();
            ScheduleInvalidate(immediate: true);
            await LoadSourceAsync();
            ScheduleInvalidate(immediate: true);
        }

        private void OnCompareChanged(object sender, RoutedEventArgs e)
        {
            _showOriginal = CompareToggle.IsChecked == true;
            ScheduleInvalidate(immediate: true);
        }

        private void OnCreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
        {
            args.TrackAsyncAction(LoadSourceAsync().AsAsyncAction());
        }

        private async Task LoadSourceAsync()
        {
            int gen = Interlocked.Increment(ref _loadGeneration);
            PreviewStatus.Visibility = Visibility.Visible;
            SourceImage.Source = null;
            CanvasBitmap bitmap = await Session.GetSourceBitmapAsync();
            // 若期间又发生换图/卸载，丢弃过期结果
            if (gen != _loadGeneration) return;
            _source = bitmap;
            if (Session.File == null)
            {
                SourceImage.Source = new BitmapImage(new Uri("ms-appx:///Assets/SamplePhoto.jpg"));
            }
            else if (Session.File != null)
            {
                try
                {
                    var image = new BitmapImage();
                    using (IRandomAccessStream stream = await Session.File.OpenAsync(FileAccessMode.Read))
                    {
                        await image.SetSourceAsync(stream);
                    }
                    SourceImage.Source = image;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("Preview native image failed: " + ex.Message);
                }
            }
            PreviewStatus.Visibility = bitmap == null ? Visibility.Visible : Visibility.Collapsed;
            if (bitmap == null) PreviewStatus.Text = "无法读取照片";
            RebuildPreviewProxy();
        }

        /// <summary>渲染用图：优先降采样代理，降低滑块拖动时效果链成本。</summary>
        private CanvasBitmap GetRenderSource()
        {
            return _previewProxy ?? _source;
        }

        private void RebuildPreviewProxy()
        {
            DisposePreviewProxy();
            if (_source == null) return;

            float sw = (float)_source.Size.Width;
            float sh = (float)_source.Size.Height;
            float longEdge = Math.Max(sw, sh);
            // 虚化开启时进一步缩小代理图，高斯模糊成本近似随像素线性涨
            float maxEdge = PreviewMaxEdge;
            if (Session.Adjust != null && Session.Adjust.BlurMode != 0 && Session.Adjust.BlurStrength > 0)
            {
                maxEdge = 480f;
            }
            if (longEdge <= maxEdge || longEdge < 1f)
            {
                return; // 直接用原图
            }

            float scale = maxEdge / longEdge;
            float outW = Math.Max(1f, (float)Math.Round(sw * scale));
            float outH = Math.Max(1f, (float)Math.Round(sh * scale));

            try
            {
                var device = CanvasDevice.GetSharedDevice();
                var rt = new CanvasRenderTarget(device, outW, outH, 96);
                using (var ds = rt.CreateDrawingSession())
                {
                    ds.Clear(Colors.Transparent);
                    var dest = new Windows.Foundation.Rect(0, 0, outW, outH);
                    var src = new Windows.Foundation.Rect(0, 0, sw, sh);
                    ds.DrawImage(_source, dest, src, 1f, CanvasImageInterpolation.Linear);
                }
                _previewProxy = rt;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("RebuildPreviewProxy failed: " + ex.Message);
                DisposePreviewProxy();
            }
        }

        private void DisposePreviewProxy()
        {
            if (_previewProxy == null) return;
            try { _previewProxy.Dispose(); } catch { }
            _previewProxy = null;
        }

        private void ScheduleInvalidate(bool immediate)
        {
            if (immediate)
            {
                StopInvalidateTimer();
                PreviewCanvas.Invalidate();
                _lastFastInvalidate = DateTime.UtcNow;
                return;
            }

            if (_invalidateTimer == null)
            {
                _invalidateTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(InvalidateDebounceMs),
                };
                _invalidateTimer.Tick += OnInvalidateTimerTick;
            }

            // Leading + trailing throttle: continuous drags repaint at most every
            // 80 ms, with one final repaint after the last value change.
            TimeSpan elapsed = DateTime.UtcNow - _lastFastInvalidate;
            if (elapsed >= TimeSpan.FromMilliseconds(InvalidateDebounceMs))
            {
                _lastFastInvalidate = DateTime.UtcNow;
                PreviewCanvas.Invalidate();
            }
            _invalidateTimer.Stop();
            _invalidateTimer.Start();
        }

        private void OnInvalidateTimerTick(object sender, object e)
        {
            StopInvalidateTimer();
            PreviewCanvas.Invalidate();
            _lastFastInvalidate = DateTime.UtcNow;
        }

        private void StopInvalidateTimer()
        {
            if (_invalidateTimer == null) return;
            _invalidateTimer.Stop();
        }

        /// <summary>滑块停手后切换到完整虚化路径。</summary>
        private void ScheduleSettle()
        {
            if (_settleTimer == null)
            {
                _settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
                _settleTimer.Tick += (s, e) =>
                {
                    _settleTimer.Stop();
                    if (_previewFast)
                    {
                        _previewFast = false;
                        PreviewCanvas.Invalidate();
                    }
                };
            }
            _settleTimer.Stop();
            _settleTimer.Start();
        }

        private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
        {
            _layerHits.Clear();
            CanvasBitmap renderSource = GetRenderSource();
            if (renderSource == null) return;
            double w = sender.ActualWidth;
            double h = sender.ActualHeight;
            if (w <= 0 || h <= 0) return;

            var adj = Session.Adjust;
            var oriented = ImageProcessingService.GetOrientedSize(renderSource, adj);
            double srcW = oriented.Width;
            double srcH = oriented.Height;
            if (srcW < 1 || srcH < 1) return;
            double scale = Math.Min(w / srcW, h / srcH);
            _drawW = srcW * scale;
            _drawH = srcH * scale;
            _dx = (w - _drawW) / 2;
            _dy = (h - _drawH) / 2;

            // 预览：效果链跑在降采样图上；导出仍用全分辨率源
            var dest = new Windows.Foundation.Rect(_dx, _dy, _drawW, _drawH);
            var srcRect = new Windows.Foundation.Rect(0, 0, srcW, srcH);
            try
            {
                ICanvasImage graph = _showOriginal
                    ? ImageProcessingService.BuildOriented(renderSource, adj)
                    : ImageProcessingService.BuildGraph(sender, renderSource, adj, Session.SelectedLut, Session.AutoFocusMask, _previewFast);
                args.DrawingSession.DrawImage(graph, dest, srcRect, 1f, CanvasImageInterpolation.Linear);
            }
            catch (Exception ex)
            {
                // A missing/unsupported effect must not remove the usable photo preview.
                System.Diagnostics.Debug.WriteLine("Preview effect graph failed: " + ex.Message);
                args.DrawingSession.DrawImage(renderSource, dest, srcRect, 1f, CanvasImageInterpolation.Linear);
            }

            if (!_showOriginal)
            {
                DrawLayers(sender, args.DrawingSession);
                DrawFocusIndicator(args.DrawingSession, adj);
            }

            if (DragTarget == PreviewDragTarget.Crop)
            {
                DrawCropOverlay(args.DrawingSession);
            }
        }

        private void DrawCropOverlay(CanvasDrawingSession ds)
        {
            float x1 = (float)(_dx + _cropDraftLeft * _drawW);
            float y1 = (float)(_dy + _cropDraftTop * _drawH);
            float x2 = (float)(_dx + (1.0 - _cropDraftRight) * _drawW);
            float y2 = (float)(_dy + (1.0 - _cropDraftBottom) * _drawH);
            float width = Math.Max(1, x2 - x1);
            float height = Math.Max(1, y2 - y1);

            // 裁剪框外半透明遮罩
            Color shade = Color.FromArgb(150, 0, 0, 0);
            ds.FillRectangle((float)_dx, (float)_dy, (float)_drawW, Math.Max(0, y1 - (float)_dy), shade);
            ds.FillRectangle((float)_dx, y2, (float)_drawW, Math.Max(0, (float)(_dy + _drawH) - y2), shade);
            ds.FillRectangle((float)_dx, y1, Math.Max(0, x1 - (float)_dx), height, shade);
            ds.FillRectangle(x2, y1, Math.Max(0, (float)(_dx + _drawW) - x2), height, shade);

            Color line = Colors.White;
            ds.DrawRectangle(x1, y1, width, height, line, 2f);

            // 三分网格
            Color grid = Color.FromArgb(130, 255, 255, 255);
            ds.DrawLine(x1 + width / 3, y1, x1 + width / 3, y2, grid, 1f);
            ds.DrawLine(x1 + width * 2 / 3, y1, x1 + width * 2 / 3, y2, grid, 1f);
            ds.DrawLine(x1, y1 + height / 3, x2, y1 + height / 3, grid, 1f);
            ds.DrawLine(x1, y1 + height * 2 / 3, x2, y1 + height * 2 / 3, grid, 1f);

            // 四角大触控柄
            const float r = 6f;
            ds.FillCircle(x1, y1, r, line);
            ds.FillCircle(x2, y1, r, line);
            ds.FillCircle(x1, y2, r, line);
            ds.FillCircle(x2, y2, r, line);
        }

        private void DrawLayers(ICanvasResourceCreator rc, CanvasDrawingSession ds)
        {
            var bounds = ImageProcessingService.DrawLayers(rc, ds, Session.Layers, _dx, _dy, _drawW, _drawH);
            _layerHits.AddRange(bounds);

            if (DragTarget == PreviewDragTarget.Layers && Session.SelectedLayer != null)
            {
                foreach (var pair in bounds)
                {
                    if (pair.Item1 != Session.SelectedLayer) continue;
                    var rect = pair.Item2;
                    rect.X -= 4; rect.Y -= 4; rect.Width += 8; rect.Height += 8;
                    ds.DrawRectangle(rect, Color.FromArgb(200, 0x1B, 0xA1, 0xE2), 1.5f);
                    break;
                }
            }
        }

        private void DrawFocusIndicator(CanvasDrawingSession ds, AdjustmentSettings adj)
        {
            if (DragTarget != PreviewDragTarget.Focus) return;
            if (adj.BlurMode != 1 && adj.BlurMode != 2) return;

            float cx = (float)(_dx + adj.FocusX * _drawW);
            float cy = (float)(_dy + adj.FocusY * _drawH);
            float radius = (float)(adj.FocusRadius / 100.0 * Math.Min(_drawW, _drawH));
            var color = Color.FromArgb(160, 255, 255, 255);

            if (adj.BlurMode == 1)
            {
                ds.DrawCircle(cx, cy, radius, color, 1.5f);
                ds.DrawCircle(cx, cy, 3f, color, 2f);
            }
            else
            {
                ds.DrawLine((float)_dx, cy - radius, (float)(_dx + _drawW), cy - radius, color, 1.5f);
                ds.DrawLine((float)_dx, cy + radius, (float)(_dx + _drawW), cy + radius, color, 1.5f);
            }
        }

        // ---- 指针拖动 ----

        private void OnCanvasPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (_pointerId != 0)
            {
                EndCanvasDrag();
                e.Handled = true;
                return;
            }
            if (!e.GetCurrentPoint(PreviewCanvas).Properties.IsLeftButtonPressed) return;
            _pointerId = e.Pointer.PointerId;
            _activePointer = e.Pointer;
            _pointerStart = e.GetCurrentPoint(PreviewCanvas).Position;
            _pointerGeneration = Session.EditGeneration;
            _pointerTarget = DragTarget;
            _pointerHistoryPushed = false;
            _pointerCaptured = false;
            var pt = e.GetCurrentPoint(PreviewCanvas).Position;
            if (DragTarget == PreviewDragTarget.Layers)
            {
                _dragLayer = null;
                for (int i = _layerHits.Count - 1; i >= 0; i--)
                {
                    var hit = _layerHits[i].Item2;
                    hit.X -= 8; hit.Y -= 8; hit.Width += 16; hit.Height += 16;
                    if (hit.Contains(pt))
                    {
                        _dragLayer = _layerHits[i].Item1;
                        break;
                    }
                }
                Session.SelectedLayer = _dragLayer;
                Session.NotifyLayerSelectionChanged();
                if (_dragLayer != null)
                {
                    _pointerCaptured = PreviewCanvas.CapturePointer(e.Pointer);
                }
                ScheduleInvalidate(immediate: true);
            }
            else if (DragTarget == PreviewDragTarget.Focus)
            {
                var adj = Session.Adjust;
                if (adj.BlurMode == 1 || adj.BlurMode == 2)
                {
                    _draggingFocus = true;
                    _pointerCaptured = PreviewCanvas.CapturePointer(e.Pointer);
                }
            }
            else if (DragTarget == PreviewDragTarget.Crop)
            {
                _cropHandle = HitTestCropHandle(pt);
                if (_cropHandle != CropHandle.None)
                {
                    _pointerCaptured = PreviewCanvas.CapturePointer(e.Pointer);
                    UpdateCropDraft(pt);
                }
            }
            if ((_dragLayer != null || _draggingFocus || _cropHandle != CropHandle.None) && !_pointerCaptured)
            {
                EndCanvasDrag();
            }
            e.Handled = true;
        }

        private void OnCanvasPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_pointerId == 0 || e.Pointer.PointerId != _pointerId) return;
            if (_pointerGeneration != Session.EditGeneration || _pointerTarget != DragTarget)
            {
                EndCanvasDrag();
                return;
            }
            if (_dragLayer == null && !_draggingFocus && _cropHandle == CropHandle.None) return;
            var pt = e.GetCurrentPoint(PreviewCanvas).Position;
            if ((_dragLayer != null || _draggingFocus) &&
                Math.Abs(pt.X - _pointerStart.X) < 6 && Math.Abs(pt.Y - _pointerStart.Y) < 6) return;
            if ((_dragLayer != null || _draggingFocus) && !_pointerHistoryPushed)
            {
                Session.PushHistory();
                _pointerHistoryPushed = true;
            }
            if (_cropHandle != CropHandle.None)
            {
                UpdateCropDraft(pt);
            }
            else if (_dragLayer != null && _drawW > 0 && _drawH > 0)
            {
                _dragLayer.X = Clamp01((pt.X - _dx) / _drawW);
                _dragLayer.Y = Clamp01((pt.Y - _dy) / _drawH);
                ScheduleInvalidate(immediate: false);
            }
            else if (_draggingFocus)
            {
                MoveFocus(pt);
            }
        }

        private void OnCanvasPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId == _pointerId) EndCanvasDrag();
        }

        private void EndCanvasDrag()
        {
            uint pointerId = _pointerId;
            bool wasCaptured = _pointerCaptured;
            Pointer activePointer = _activePointer;
            _pointerId = 0;
            _pointerCaptured = false;
            _pointerHistoryPushed = false;
            _dragLayer = null;
            _draggingFocus = false;
            _cropHandle = CropHandle.None;
            if (wasCaptured && pointerId != 0)
            {
                try { if (activePointer != null) PreviewCanvas.ReleasePointerCapture(activePointer); } catch { }
            }
            _activePointer = null;
        }

        private CropHandle HitTestCropHandle(Windows.Foundation.Point pt)
        {
            if (_drawW <= 0 || _drawH <= 0) return CropHandle.None;
            double x1 = _dx + _cropDraftLeft * _drawW;
            double y1 = _dy + _cropDraftTop * _drawH;
            double x2 = _dx + (1.0 - _cropDraftRight) * _drawW;
            double y2 = _dy + (1.0 - _cropDraftBottom) * _drawH;
            const double hit = 24; // 触控友好的命中范围
            bool left = Math.Abs(pt.X - x1) <= hit;
            bool right = Math.Abs(pt.X - x2) <= hit;
            bool top = Math.Abs(pt.Y - y1) <= hit;
            bool bottom = Math.Abs(pt.Y - y2) <= hit;
            if (left && top) return CropHandle.TopLeft;
            if (right && top) return CropHandle.TopRight;
            if (left && bottom) return CropHandle.BottomLeft;
            if (right && bottom) return CropHandle.BottomRight;
            if (left && pt.Y >= y1 && pt.Y <= y2) return CropHandle.Left;
            if (right && pt.Y >= y1 && pt.Y <= y2) return CropHandle.Right;
            if (top && pt.X >= x1 && pt.X <= x2) return CropHandle.Top;
            if (bottom && pt.X >= x1 && pt.X <= x2) return CropHandle.Bottom;
            // 框内拖动：整体移动
            if (pt.X >= x1 && pt.X <= x2 && pt.Y >= y1 && pt.Y <= y2) return CropHandle.Move;
            return CropHandle.None;
        }

        private void UpdateCropDraft(Windows.Foundation.Point pt)
        {
            if (_drawW <= 0 || _drawH <= 0) return;
            double x = Clamp01((pt.X - _dx) / _drawW);
            double y = Clamp01((pt.Y - _dy) / _drawH);
            const double minSize = 0.10;

            if (_cropHandle == CropHandle.Move)
            {
                double keepW = Math.Max(minSize, 1.0 - _cropDraftLeft - _cropDraftRight);
                double keepH = Math.Max(minSize, 1.0 - _cropDraftTop - _cropDraftBottom);
                // 以手指为中心移动保留区域
                double left = x - keepW / 2;
                double top = y - keepH / 2;
                left = Math.Max(0, Math.Min(left, 1.0 - keepW));
                top = Math.Max(0, Math.Min(top, 1.0 - keepH));
                _cropDraftLeft = left;
                _cropDraftTop = top;
                _cropDraftRight = 1.0 - left - keepW;
                _cropDraftBottom = 1.0 - top - keepH;
            }
            else
            {
                double maxLeft = 1.0 - _cropDraftRight - minSize;
                double maxTop = 1.0 - _cropDraftBottom - minSize;
                double maxRightEdge = _cropDraftLeft + minSize;
                double maxBottomEdge = _cropDraftTop + minSize;

                switch (_cropHandle)
                {
                    case CropHandle.Left:
                    case CropHandle.TopLeft:
                    case CropHandle.BottomLeft:
                        _cropDraftLeft = Math.Max(0, Math.Min(x, maxLeft));
                        break;
                }
                switch (_cropHandle)
                {
                    case CropHandle.Right:
                    case CropHandle.TopRight:
                    case CropHandle.BottomRight:
                        _cropDraftRight = Math.Max(0, Math.Min(1.0 - x, 1.0 - maxRightEdge));
                        break;
                }
                switch (_cropHandle)
                {
                    case CropHandle.Top:
                    case CropHandle.TopLeft:
                    case CropHandle.TopRight:
                        _cropDraftTop = Math.Max(0, Math.Min(y, maxTop));
                        break;
                }
                switch (_cropHandle)
                {
                    case CropHandle.Bottom:
                    case CropHandle.BottomLeft:
                    case CropHandle.BottomRight:
                        _cropDraftBottom = Math.Max(0, Math.Min(1.0 - y, 1.0 - maxBottomEdge));
                        break;
                }
            }

            NotifyCropDraftChanged();
            ScheduleInvalidate(immediate: true);
        }

        private void NotifyCropDraftChanged()
        {
            CropDraftChanged?.Invoke(this, GetCropDraft());
        }

        private void MoveFocus(Windows.Foundation.Point pt)
        {
            if (_drawW <= 0 || _drawH <= 0) return;
            var adj = Session.Adjust;
            adj.FocusX = Clamp01((pt.X - _dx) / _drawW);
            adj.FocusY = Clamp01((pt.Y - _dy) / _drawH);
        }

        private static double Clamp01(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);

        private void OnPreviewSizeChanged(object sender, SizeChangedEventArgs e)
        {
            ScheduleInvalidate(immediate: true);
        }

        private void UpdateSourceDisplay()
        {
            Photo p = Session.Photo;
            PreviewTitle.Text = p?.Title ?? string.Empty;
            FileTypeText.Text = p?.FileType ?? string.Empty;
        }
    }
}
