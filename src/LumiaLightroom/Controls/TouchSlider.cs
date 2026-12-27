using System;
using LumiaLightroom.Services;
#if WINDOWS_PHONE_APP
using Windows.Devices.Input;
#else
using Windows.UI.Input;
#endif
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace LumiaLightroom.Controls
{
    /// <summary>
    /// A small slider with explicit touch gesture arbitration. A press never changes
    /// the value. Horizontal movement starts an edit; vertical movement scrolls the
    /// parent ScrollViewer. Pointer identity is tracked so secondary touches cannot
    /// steal or continue an in-progress edit.
    /// </summary>
    public sealed class TouchSlider : Control
    {
        public sealed class ValueChangedEventArgs : EventArgs
        {
            public double OldValue { get; private set; }
            public double NewValue { get; private set; }
            public ValueChangedEventArgs(double oldValue, double newValue) { OldValue = oldValue; NewValue = newValue; }
        }

        private enum GestureState { None, Pending, Horizontal, Vertical }

        private const double DirectionThreshold = 10.0;
        private const double ThumbSize = 20.0;

        private GestureState _gesture;
        private uint _pointerId;
        private Pointer _activePointer;
        private Point _startPoint;
        private double _startValue;
        private double _scrollStart;
        private bool _captured;
        private bool _historyPushed;
        private long _editGeneration;
        private ScrollViewer _scrollViewer;
        private Border _track;
        private Border _fill;
        private FrameworkElement _thumb;

        public TouchSlider()
        {
            IsTabStop = true;
            PointerPressed += OnPointerPressed;
            PointerMoved += OnPointerMoved;
            PointerReleased += OnPointerReleased;
            PointerCanceled += OnPointerCanceled;
            PointerCaptureLost += OnPointerCaptureLost;
            KeyDown += OnKeyDown;
            GotFocus += OnGotFocus;
            LostFocus += OnLostFocus;
            Unloaded += OnUnloaded;
            SizeChanged += OnSizeChanged;
        }

        public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
            nameof(Minimum), typeof(double), typeof(TouchSlider), new PropertyMetadata(0.0, OnRangeChanged));

        public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
            nameof(Maximum), typeof(double), typeof(TouchSlider), new PropertyMetadata(100.0, OnRangeChanged));

        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(double), typeof(TouchSlider),
#if WINDOWS_PHONE_APP
            new PropertyMetadata(0.0, OnValueChanged, CoerceValue));
#else
            new PropertyMetadata(0.0, OnValueChanged));
#endif

        public static readonly DependencyProperty StepFrequencyProperty = DependencyProperty.Register(
            nameof(StepFrequency), typeof(double), typeof(TouchSlider), new PropertyMetadata(1.0));

        public static readonly DependencyProperty TickFrequencyProperty = DependencyProperty.Register(
            nameof(TickFrequency), typeof(double), typeof(TouchSlider), new PropertyMetadata(0.0));

        public static readonly DependencyProperty IsThumbToolTipEnabledProperty = DependencyProperty.Register(
            nameof(IsThumbToolTipEnabled), typeof(bool), typeof(TouchSlider), new PropertyMetadata(false));

        /// <summary>Set false for non-photo sliders such as export quality.</summary>
        public bool TrackEditHistory { get; set; } = true;

        public double Minimum
        {
            get { return (double)GetValue(MinimumProperty); }
            set { SetValue(MinimumProperty, value); }
        }

        public double Maximum
        {
            get { return (double)GetValue(MaximumProperty); }
            set { SetValue(MaximumProperty, value); }
        }

        public double Value
        {
            get { return (double)GetValue(ValueProperty); }
            set { SetValue(ValueProperty, value); }
        }

        public double StepFrequency
        {
            get { return (double)GetValue(StepFrequencyProperty); }
            set { SetValue(StepFrequencyProperty, value); }
        }

        public double TickFrequency
        {
            get { return (double)GetValue(TickFrequencyProperty); }
            set { SetValue(TickFrequencyProperty, value); }
        }

        public bool IsThumbToolTipEnabled
        {
            get { return (bool)GetValue(IsThumbToolTipEnabledProperty); }
            set { SetValue(IsThumbToolTipEnabledProperty, value); }
        }

        public event EventHandler<ValueChangedEventArgs> ValueChanged;

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _track = GetTemplateChild("Track") as Border;
            _fill = GetTemplateChild("Fill") as Border;
            _thumb = GetTemplateChild("Thumb") as FrameworkElement;
            UpdateVisuals();
        }

        private static object CoerceValue(DependencyObject sender, object value)
        {
            var slider = (TouchSlider)sender;
            double result = (double)value;
            if (double.IsNaN(result)) return slider.Value;
            double min = Math.Min(slider.Minimum, slider.Maximum);
            double max = Math.Max(slider.Minimum, slider.Maximum);
            return Math.Max(min, Math.Min(max, result));
        }

        private static void OnRangeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        {
            var slider = (TouchSlider)sender;
            double coerced = (double)CoerceValue(slider, slider.Value);
            if (coerced != slider.Value) slider.Value = coerced;
            slider.UpdateVisuals();
        }

        private static void OnValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        {
            var slider = (TouchSlider)sender;
            double oldValue = (double)args.OldValue;
            double newValue = (double)args.NewValue;
            slider.ValueChanged?.Invoke(slider, new ValueChangedEventArgs(oldValue, newValue));
            slider.UpdateVisuals();
        }

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            PointerPoint point = e.GetCurrentPoint(this);
            if (!point.Properties.IsLeftButtonPressed) return;

            // A second finger cancels ownership rather than allowing a jumped edit.
            if (_gesture != GestureState.None)
            {
                EndGesture(_pointerId, false);
                e.Handled = true;
                return;
            }

            Focus(FocusState.Pointer);
            _pointerId = e.Pointer.PointerId;
            _activePointer = e.Pointer;
            _startPoint = point.Position;
            _startValue = Value;
            _editGeneration = PhotoSession.Current.EditGeneration;
            _historyPushed = false;
            _scrollViewer = FindParentScrollViewer(this);
            _scrollStart = _scrollViewer?.VerticalOffset ?? 0;
            _gesture = GestureState.Pending;
#if WINDOWS_PHONE_APP
            CapturePointer(_pointerId);
            _captured = true;
#else
            _captured = CapturePointer(e.Pointer);
#endif
            if (!_captured)
            {
                EndGesture(_pointerId, false);
                return;
            }
            e.Handled = true;
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_gesture == GestureState.None || e.Pointer.PointerId != _pointerId) return;
            if (_editGeneration != PhotoSession.Current.EditGeneration)
            {
                EndGesture(_pointerId, false);
                return;
            }
            PointerPoint point = e.GetCurrentPoint(this);

            if (_gesture == GestureState.Pending)
            {
                double dx = Math.Abs(point.Position.X - _startPoint.X);
                double dy = Math.Abs(point.Position.Y - _startPoint.Y);
                if (dx < DirectionThreshold && dy < DirectionThreshold) return;

                // Direction is latched once. A diagonal gesture uses the dominant axis.
                _gesture = dx >= dy ? GestureState.Horizontal : GestureState.Vertical;
                if (_gesture == GestureState.Vertical)
                {
                    e.Handled = true;
                    return;
                }
            }

            if (_gesture == GestureState.Horizontal)
            {
                ApplyHorizontalDelta(point.Position.X - _startPoint.X);
            }
            else if (_gesture == GestureState.Vertical && _scrollViewer != null)
            {
                // Route the latched vertical gesture through the parent ScrollViewer.
                double offset = _scrollStart + (_startPoint.Y - point.Position.Y);
                var ignored = _scrollViewer.ChangeView(null, Math.Max(0, offset), null);
            }
            e.Handled = true;
        }

        private void ApplyHorizontalDelta(double deltaX)
        {
            double usable = Math.Max(1.0, ActualWidth - ThumbSize);
            double range = Math.Abs(Maximum - Minimum);
            if (range < 0.0001) return;
            double next = _startValue + deltaX / usable * range;
            next = Math.Max(Math.Min(Minimum, Maximum), Math.Min(Math.Max(Minimum, Maximum), next));
            if (StepFrequency > 0)
            {
                next = Minimum + Math.Round((next - Minimum) / StepFrequency, MidpointRounding.AwayFromZero) * StepFrequency;
            }
            next = Math.Max(Math.Min(Minimum, Maximum), Math.Min(Math.Max(Minimum, Maximum), next));
            if (Math.Abs(next - Value) < 0.0001) return;

            if (TrackEditHistory && !_historyPushed)
            {
                PhotoSession.Current.PushHistory();
                _historyPushed = true;
            }
            Value = next;
        }

        private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId != _pointerId) return;
            if (_gesture == GestureState.Horizontal)
            {
                ApplyHorizontalDelta(e.GetCurrentPoint(this).Position.X - _startPoint.X);
            }
            EndGesture(e.Pointer.PointerId, true);
        }

        private void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId == _pointerId) EndGesture(e.Pointer.PointerId, false);
        }

        private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId == _pointerId) EndGesture(e.Pointer.PointerId, false);
        }

        private void EndGesture(uint pointerId, bool completed)
        {
            if (_gesture == GestureState.None) return;
            bool wasCaptured = _captured;
            _captured = false;
            _pointerId = 0;
            _gesture = GestureState.None;
            _historyPushed = false;
            _scrollViewer = null;
            if (wasCaptured && pointerId != 0)
            {
#if WINDOWS_PHONE_APP
                try { ReleasePointerCapture(pointerId); } catch { }
#else
                try { if (_activePointer != null) ReleasePointerCapture(_activePointer); } catch { }
#endif
            }
            _activePointer = null;
        }

        private void OnKeyDown(object sender, KeyRoutedEventArgs e)
        {
            double step = StepFrequency > 0 ? StepFrequency : Math.Max(0.01, Math.Abs(Maximum - Minimum) / 100.0);
            double next = Value;
            double origin = Minimum;
            switch (e.Key)
            {
                case Windows.System.VirtualKey.Left:
                case Windows.System.VirtualKey.Down: next -= step; break;
                case Windows.System.VirtualKey.Right:
                case Windows.System.VirtualKey.Up: next += step; break;
                case Windows.System.VirtualKey.PageUp: next += step * 10; break;
                case Windows.System.VirtualKey.PageDown: next -= step * 10; break;
                case Windows.System.VirtualKey.Home: next = Minimum; break;
                case Windows.System.VirtualKey.End: next = Maximum; break;
                default: return;
            }
            double constrained = Math.Max(Math.Min(Minimum, Maximum), Math.Min(Math.Max(Minimum, Maximum), next));
            if (Math.Abs(constrained - Value) < 0.0001) return;
            if (TrackEditHistory) PhotoSession.Current.PushHistory();
            Value = constrained;
            e.Handled = true;
        }

        private void OnGotFocus(object sender, RoutedEventArgs e) => UpdateVisuals();
        private void OnLostFocus(object sender, RoutedEventArgs e)
        {
            if (_gesture != GestureState.None) EndGesture(_pointerId, false);
            UpdateVisuals();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_gesture != GestureState.None) EndGesture(_pointerId, false);
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e) => UpdateVisuals();

        private void UpdateVisuals()
        {
            if (_track == null || _fill == null || _thumb == null) return;
            double width = Math.Max(ThumbSize, ActualWidth);
            double usable = Math.Max(1.0, width - ThumbSize);
            double range = Math.Abs(Maximum - Minimum);
            double ratio = range < 0.0001 ? 0 : (Value - Math.Min(Minimum, Maximum)) / range;
            ratio = Math.Max(0, Math.Min(1, ratio));
            double center = ThumbSize / 2 + ratio * usable;
            _track.Width = usable;
            _track.Margin = new Thickness(ThumbSize / 2, 0, ThumbSize / 2, 0);
            _fill.Width = Math.Max(0, usable * ratio);
            _fill.Margin = new Thickness(ThumbSize / 2, 0, 0, 0);
            _thumb.Width = ThumbSize;
            _thumb.Height = ThumbSize;
            _thumb.Margin = new Thickness(center - ThumbSize / 2, 0, 0, 0);
            var brush = Foreground as Brush;
            if (brush != null) _fill.Background = brush;
            Opacity = FocusState == FocusState.Pointer || FocusState == FocusState.Keyboard ? 1.0 : 0.92;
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
