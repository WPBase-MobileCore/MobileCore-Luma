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
        private int _dragIndex = -1;

        private static Services.PhotoSession Session => Services.PhotoSession.Current;

        public CurveControl()
        {
            InitializeComponent();
            UpdateChannelButtons();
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
            var identity = CurveMath.Identity();
            var curve = CurrentCurve;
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
            var pt = e.GetCurrentPoint(CurveCanvas).Position;
            float w = (float)CurveCanvas.ActualWidth;
            if (w <= 0) return;
            _dragIndex = -1;
            double best = double.MaxValue;
            for (int i = 0; i < CurveMath.KnotX.Length; i++)
            {
                double dist = Math.Abs(pt.X - w * CurveMath.KnotX[i]);
                if (dist < best && dist < w * 0.13)
                {
                    best = dist;
                    _dragIndex = i;
                }
            }
            if (_dragIndex >= 0)
            {
                CurveCanvas.CapturePointer(e.Pointer);
                ApplyDrag(pt.Y);
            }
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_dragIndex < 0) return;
            ApplyDrag(e.GetCurrentPoint(CurveCanvas).Position.Y);
        }

        private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            _dragIndex = -1;
        }

        private void ApplyDrag(double screenY)
        {
            double h = CurveCanvas.ActualHeight;
            if (h <= 0 || _dragIndex < 0) return;
            double y = 1 - screenY / h;
            CurrentCurve[_dragIndex] = y < 0 ? 0 : (y > 1 ? 1 : y);
            // 通知预览：PropertyChanged("Curves") → PreviewControl 立即 Invalidate
            Session.Adjust.NotifyCurveChanged();
            // Keep curve edits precise enough for touch while avoiding noisy fractional values.
            CurrentCurve[_dragIndex] = Math.Round(CurrentCurve[_dragIndex] * 100.0) / 100.0;
            // 曲线小图自己也立刻重画
            CurveCanvas.Invalidate();
        }
    }
}
