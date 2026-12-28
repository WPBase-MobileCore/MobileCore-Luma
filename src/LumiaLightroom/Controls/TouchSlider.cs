using System;
using LumiaLightroom.Services;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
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

        private const double DirectionThreshold = 8;
        private const double ThumbSize = 20;
        private GestureState _gesture;
        private Pointer _activePointer;
        private Point _startPoint;
        private double _startValue;
        private double _trackOrigin;
        private bool _dragThumb;
        private double _scrollStart;
        private bool _historyPushed;
        private long _editGeneration;
        private ScrollViewer _scrollViewer;
        private object _editTarget;

        // The displayed LUT/layer can change without changing the photo.
        public object EditTarget
        {
            get { return _editTarget; }
            set
            {
                if (ReferenceEquals(value, _editTarget)) return;
                EndGesture();
                _editTarget = value;
            }
        }

        private Border _track;
        private Border _fill;
        private FrameworkElement _thumb;

        public TouchSlider()
        {
            IsTabStop = true;
            ManipulationMode = ManipulationModes.None;
            AddHandler(PointerPressedEvent, new PointerEventHandler(Press), true);
            AddHandler(PointerMovedEvent, new PointerEventHandler(Move), true);
            AddHandler(PointerReleasedEvent, new PointerEventHandler(Release), true);
            PointerCanceled += Cancel;
            PointerCaptureLost += Cancel;
            KeyDown += HandleKey;
            GotFocus += (s, e) => UpdateVisuals();
            LostFocus += (s, e) => UpdateVisuals();
            IsEnabledChanged += (s, e) =>
            {
                if (!IsEnabled) EndGesture();
                UpdateVisuals();
            };
            Unloaded += (s, e) => EndGesture();
            SizeChanged += OnSizeChanged;
        }

        public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
            nameof(Minimum), typeof(double), typeof(TouchSlider), new PropertyMetadata(0.0, OnRangeChanged));

        public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
            nameof(Maximum), typeof(double), typeof(TouchSlider), new PropertyMetadata(100.0, OnRangeChanged));

        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(double), typeof(TouchSlider),
            new PropertyMetadata(0.0, OnValueChanged));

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
            double coerced = (double)CoerceValue(slider, newValue);
            if (coerced != newValue)
            {
                slider.Value = coerced;
                return;
            }
            slider.ValueChanged?.Invoke(slider, new ValueChangedEventArgs(oldValue, newValue));
            slider.UpdateVisuals();
        }

        private void Press(object sender, PointerRoutedEventArgs e)
        {
            if (!IsEnabled || ActualWidth <= ThumbSize) return;
            var point = e.GetCurrentPoint(null);
            bool mouse = e.Pointer.PointerDeviceType == PointerDeviceType.Mouse;
            if (mouse ? !point.Properties.IsLeftButtonPressed : !point.IsInContact) return;
            if (_activePointer != null || (e.Pointer.PointerDeviceType == PointerDeviceType.Touch && !point.Properties.IsPrimary))
            {
                e.Handled = true;
                return;
            }

            if (!CapturePointer(e.Pointer)) return;
            _activePointer = e.Pointer;
            _startPoint = point.Position;
            _startValue = Value;
            double localX = e.GetCurrentPoint(this).Position.X;
            _trackOrigin = point.Position.X - localX + ThumbSize / 2;
            double ratio = Maximum > Minimum ? (Value - Minimum) / (Maximum - Minimum) : 0;
            double thumbX = ThumbSize / 2 + ratio * (ActualWidth - ThumbSize);
            _dragThumb = Math.Abs(localX - thumbX) <= (mouse ? 12 : 22);
            _editGeneration = PhotoSession.Current.EditGeneration;
            _scrollViewer = FindParentScrollViewer(this);
            _scrollStart = _scrollViewer?.VerticalOffset ?? 0;
            _historyPushed = false;
            _gesture = GestureState.Pending;
            e.Handled = true;
            if (mouse) Focus(FocusState.Pointer);
        }

        private bool Owns(PointerRoutedEventArgs e)
        {
            return _activePointer != null && e.Pointer.PointerId == _activePointer.PointerId;
        }

        private void Move(object sender, PointerRoutedEventArgs e)
        {
            if (!Owns(e)) return;
            e.Handled = true;
            if (!IsEnabled || _editGeneration != PhotoSession.Current.EditGeneration)
            {
                EndGesture();
                return;
            }

            // Window coordinates stay fixed when the scroll viewer moves the slider.
            Point position = e.GetCurrentPoint(null).Position;
            double dx = position.X - _startPoint.X;
            double dy = position.Y - _startPoint.Y;
            if (_gesture == GestureState.Pending)
            {
                bool mouse = e.Pointer.PointerDeviceType == PointerDeviceType.Mouse;
                double x = Math.Abs(dx), y = Math.Abs(dy);
                if (x >= (mouse ? 3 : DirectionThreshold) && x > y * 1.5)
                    _gesture = GestureState.Horizontal;
                else if (y >= 6)
                    _gesture = GestureState.Vertical;
                else
                    return;
            }

            if (_gesture == GestureState.Horizontal)
            {
                double usable = ActualWidth - ThumbSize;
                if (usable <= 0) return;
                double fraction = _dragThumb ? dx / usable : (position.X - _trackOrigin) / usable;
                double next = (_dragThumb ? _startValue : Minimum) + fraction * (Maximum - Minimum);
                if (position.X <= _trackOrigin) next = Minimum;
                if (position.X >= _trackOrigin + usable) next = Maximum;
                SetUserValue(next);
            }
            else if (_scrollViewer != null)
            {
                double offset = Math.Max(0, Math.Min(_scrollViewer.ScrollableHeight, _scrollStart - dy));
#if WINDOWS_PHONE_APP
                _scrollViewer.ChangeView(null, offset, null);
#else
                _scrollViewer.ChangeView(null, offset, null, true);
#endif
            }
        }

        private void Release(object sender, PointerRoutedEventArgs e)
        {
            if (!Owns(e)) return;
            e.Handled = true;
            // Never interpret a tap or release jitter as the start of a drag.
            if (_gesture != GestureState.Pending) Move(sender, e);
            EndGesture();
        }

        private void Cancel(object sender, PointerRoutedEventArgs e)
        {
            if (Owns(e)) EndGesture();
        }

        private void EndGesture()
        {
            var pointer = _activePointer;
            _activePointer = null;
            _gesture = GestureState.None;
            _scrollViewer = null;
            _historyPushed = false;
            // Release may synchronously raise PointerCaptureLost.
            if (pointer == null) return;
            try { ReleasePointerCapture(pointer); }
            catch (InvalidOperationException) { /* The view may already have released capture. */ }
        }

        private void SetUserValue(double next)
        {
            if (StepFrequency > 0 && next > Minimum && next < Maximum)
                next = Minimum + Math.Round((next - Minimum) / StepFrequency,
                    MidpointRounding.AwayFromZero) * StepFrequency;
            next = (double)CoerceValue(this, next);
            if (Math.Abs(next - Value) < 0.0001) return;
            if (TrackEditHistory && !_historyPushed)
            {
                PhotoSession.Current.PushHistory();
                _historyPushed = _gesture == GestureState.Horizontal;
            }
            Value = next;
        }

        private void HandleKey(object sender, KeyRoutedEventArgs e)
        {
            if (_activePointer != null || !IsEnabled) return;
            double step = StepFrequency > 0 ? StepFrequency : Math.Max(0.01, Math.Abs(Maximum - Minimum) / 100.0);
            double next = Value;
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
            SetUserValue(next);
            e.Handled = true;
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
            Opacity = !IsEnabled ? 0.36 : FocusState == FocusState.Keyboard ? 1.0 : 0.95;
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
