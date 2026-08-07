using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace LumiaLightroom.Controls
{
    /// <summary>
    /// Slider tuned for touch editing: only the thumb starts a drag and values snap to whole steps.
    /// </summary>
    public sealed class TouchSlider : Slider
    {
        private bool _snapping;

        public TouchSlider()
        {
            StepFrequency = 1;
            PointerPressed += OnTouchPointerPressed;
        }

        private void OnTouchPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (ActualWidth <= 0) return;

            double x = e.GetCurrentPoint(this).Position.X;
            double usable = Math.Max(1, ActualWidth - 32);
            double ratio = (Value - Minimum) / Math.Max(0.0001, Maximum - Minimum);
            double thumbCenter = 16 + Math.Max(0, Math.Min(1, ratio)) * usable;

            // Do not let a stray tap on the track jump an adjustment value.
            if (Math.Abs(x - thumbCenter) > 30)
            {
                e.Handled = true;
            }
        }

        protected override void OnValueChanged(double oldValue, double newValue)
        {
            if (_snapping || StepFrequency <= 0)
            {
                base.OnValueChanged(oldValue, newValue);
                return;
            }

            double snapped = Math.Round(newValue / StepFrequency, MidpointRounding.AwayFromZero) * StepFrequency;
            snapped = Math.Max(Minimum, Math.Min(Maximum, snapped));
            if (Math.Abs(snapped - newValue) > 0.0001)
            {
                _snapping = true;
                Value = snapped;
                _snapping = false;
                return;
            }

            base.OnValueChanged(oldValue, newValue);
        }
    }
}
