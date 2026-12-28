using System;
using LumiaLightroom.Services;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// 色彩曲线编辑器：RGB 主曲线 + 红/绿/蓝单通道，
    /// 固定 5 个结点，上下拖动调整。改动实时写入共享 AdjustmentSettings。
    /// </summary>
    public sealed partial class CurveControl : UserControl
    {
        private static readonly Color[] ChannelColors =
        {
            Colors.White,
            Color.FromArgb(255, 0xE5, 0x14, 0x00),
            Color.FromArgb(255, 0x60, 0xA9, 0x17),
            Color.FromArgb(255, 0x1B, 0xA1, 0xE2),
        };

        private int _channel;      // 0=RGB 1=R 2=G 3=B
        private uint _pointerId;
        private Pointer _activePointer;
        private int _pendingIndex = -1;
        private int _dragIndex = -1;
        private Windows.Foundation.Point _startPoint;
        private double _startCurveValue;
        private ulong _pressTime;
        private bool _requiresHold;
        private double _scrollStart;
        private bool _historyPushed;
        private bool _routeToScroll;
        private bool _captured;
        private ScrollViewer _scrollViewer;
        private long _editGeneration;

        private static Services.PhotoSession Session => Services.PhotoSession.Current;

        public CurveControl()
        {
            InitializeComponent();
            UpdateChannelButtons();
            Unloaded += OnUnloaded;
        }

        private double[] CurrentCurve
        {
            get
            {
                var adj = Session.Adjust;
                switch (_channel)
                {
                    case 1: return adj.CurveR;
                    case 2: return adj.CurveG;
                    case 3: return adj.CurveB;
                    default: return adj.CurveMaster;
                }
            }
        }

        private void OnChannelClick(object sender, RoutedEventArgs e)
        {
            EndDrag();
            Button b = sender as Button;
            if (b != null && b.Tag != null)
            {
                _channel = int.Parse((string)b.Tag);
                UpdateChannelButtons();
                CurveCanvas.Invalidate();
            }
        }

        private void UpdateChannelButtons()
        {
            var buttons = new[] { ChRgb, ChR, ChG, ChB };
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].BorderBrush = new SolidColorBrush(
                    i == _channel ? ChannelColors[i] : Colors.Transparent);
            }
        }

        private void OnResetClick(object sender, RoutedEventArgs e)
        {
            EndDrag();
            var identity = CurveMath.Identity();
            var curve = CurrentCurve;
            bool changed = false;
            for (int i = 0; i < curve.Length; i++) changed |= Math.Abs(curve[i] - identity[i]) > 0.0001;
            if (changed) Session.PushHistory();
            for (int i = 0; i < curve.Length; i++) curve[i] = identity[i];
            Session.Adjust.NotifyCurveChanged();
            CurveCanvas.Invalidate();
        }

        private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
        {
            float w = (float)sender.ActualWidth;
            float h = (float)sender.ActualHeight;
            if (w <= 0 || h <= 0) return;
            var ds = args.DrawingSession;
            var gridColor = Color.FromArgb(50, 255, 255, 255);

            // 网格 + 对角参考线
            // 注意：Win2D 1.20.0 无 DrawLine(Vector2, Vector2, Color, float) 重载，统一用 float 坐标版
            for (int i = 1; i < 4; i++)
            {
                ds.DrawLine(w * i / 4, 0, w * i / 4, h, gridColor, 1f);
                ds.DrawLine(0, h * i / 4, w, h * i / 4, gridColor, 1f);
            }
            ds.DrawLine(0, h, w, 0, Color.FromArgb(70, 255, 255, 255), 1f);

            var color = ChannelColors[_channel];
            var curve = CurrentCurve;

            // 曲线（64 段折线逼近样条）
            float prevX = 0;
            float prevY = h * (1 - (float)CurveMath.Evaluate(curve, 0));
            for (int i = 1; i <= 64; i++)
            {
                double x = i / 64.0;
                float px = w * (float)x;
                float py = h * (1 - (float)CurveMath.Evaluate(curve, x));
                ds.DrawLine(prevX, prevY, px, py, color, 2f);
                prevX = px;
                prevY = py;
            }

            // 结点
            for (int i = 0; i < CurveMath.KnotX.Length; i++)
            {
                float kx = w * (float)CurveMath.KnotX[i];
                float ky = h * (1 - (float)curve[i]);
                ds.FillCircle(kx, ky, 6f, color);
                ds.DrawCircle(kx, ky, 6f, Colors.Black, 1.5f);
            }
        }

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(CurveCanvas);
            var device = e.Pointer.PointerDeviceType;
            if (_activePointer != null || !point.IsInContact) return;
            if (device == Windows.Devices.Input.PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
            _requiresHold = device == Windows.Devices.Input.PointerDeviceType.Touch;
            if (_requiresHold && !point.Properties.IsPrimary) return;
            var pt = point.Position;
            float w = (float)CurveCanvas.ActualWidth;
            float h = (float)CurveCanvas.ActualHeight;
            if (w <= 0 || h <= 0) return;
            _pendingIndex = -1;
            double best = double.MaxValue;
            for (int i = 0; i < CurveMath.KnotX.Length; i++)
            {
                double dx = pt.X - w * CurveMath.KnotX[i];
                double dy = pt.Y - h * (1 - CurrentCurve[i]);
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < best && dist <= 22)
                {
                    best = dist;
                    _pendingIndex = i;
                }
            }
            _captured = CurveCanvas.CapturePointer(e.Pointer);
            if (!_captured) return;
            _pointerId = e.Pointer.PointerId;
            _activePointer = e.Pointer;
            _startPoint = e.GetCurrentPoint(null).Position;
            _pressTime = point.Timestamp;
            _startCurveValue = _pendingIndex >= 0 ? CurrentCurve[_pendingIndex] : 0;
            _editGeneration = Session.EditGeneration;
            _scrollViewer = FindParentScrollViewer(this);
            _scrollStart = _scrollViewer?.VerticalOffset ?? 0;
            e.Handled = true;
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_pointerId == 0 || e.Pointer.PointerId != _pointerId) return;
            if (_editGeneration != Session.EditGeneration)
            {
                EndDrag();
                return;
            }
            e.Handled = true;
            var point = e.GetCurrentPoint(null);
            var pt = point.Position;
            if (_dragIndex < 0 && !_routeToScroll)
            {
                double dx = Math.Abs(pt.X - _startPoint.X);
                double dy = Math.Abs(pt.Y - _startPoint.Y);
                if (dx < 6 && dy < 6) return;
                // Touch uses hold-to-edit because both operations use the vertical axis.
                bool held = !_requiresHold || point.Timestamp >= _pressTime + 200000UL;
                if (held && _pendingIndex >= 0) _dragIndex = _pendingIndex;
                else _routeToScroll = true;
            }

            if (_routeToScroll)
            {
                if (_scrollViewer != null)
                {
                    double offset = _scrollStart + (_startPoint.Y - pt.Y);
                    offset = Math.Max(0, Math.Min(_scrollViewer.ScrollableHeight, offset));
#if WINDOWS_PHONE_APP
                    _scrollViewer.ChangeView(null, offset, null);
#else
                    _scrollViewer.ChangeView(null, offset, null, true);
#endif
                }
            }
            else if (_dragIndex >= 0)
            {
                ApplyDrag(pt.Y);
            }
            e.Handled = true;
        }

        private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId != _pointerId) return;
            if (_dragIndex >= 0 && _editGeneration == Session.EditGeneration)
                ApplyDrag(e.GetCurrentPoint(null).Position.Y);
            e.Handled = true;
            EndDrag();
        }

        private void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId == _pointerId) EndDrag();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e) => EndDrag();

        private void EndDrag()
        {
            uint pointerId = _pointerId;
            bool wasCaptured = _captured;
            Pointer activePointer = _activePointer;
            _pointerId = 0;
            _pendingIndex = -1;
            _dragIndex = -1;
            _routeToScroll = false;
            _historyPushed = false;
            _scrollViewer = null;
            _captured = false;
            if (wasCaptured && pointerId != 0)
            {
                try { if (activePointer != null) CurveCanvas.ReleasePointerCapture(activePointer); } catch { }
            }
            _activePointer = null;
        }

        private void ApplyDrag(double screenY)
        {
            double h = CurveCanvas.ActualHeight;
            if (h <= 0 || _dragIndex < 0) return;
            double y = _startCurveValue + (_startPoint.Y - screenY) / h;
            y = Math.Round(y * 100.0) / 100.0;
            y = y < 0 ? 0 : (y > 1 ? 1 : y);
            if (Math.Abs(CurrentCurve[_dragIndex] - y) < 0.0001) return;
            if (!_historyPushed)
            {
                Session.PushHistory();
                _historyPushed = true;
            }
            CurrentCurve[_dragIndex] = y < 0 ? 0 : (y > 1 ? 1 : y);
            // 通知预览：PropertyChanged("Curves") → PreviewControl 立即 Invalidate
            Session.Adjust.NotifyCurveChanged();
            // 曲线小图自己也立刻重画
            CurveCanvas.Invalidate();
        }

        private static ScrollViewer FindParentScrollViewer(DependencyObject current)
        {
            while (current != null)
            {
                current = VisualTreeHelper.GetParent(current);
                var viewer = current as ScrollViewer;
                if (viewer != null) return viewer;
            }
            return null;
        }
    }
}
