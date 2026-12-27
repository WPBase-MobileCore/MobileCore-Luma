using System;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace LumiaLightroom.Services
{
    public enum AppTheme
    {
        Classic,
        Win10
    }

    /// <summary>
    /// WP8.1-safe theme switcher. Shared brushes update live; marked cards and
    /// buttons receive a second pass for theme-specific geometry and templates.
    /// </summary>
    public static class ThemeManager
    {
        private const string ThemeSetting = "AppTheme";

        public static AppTheme Current { get; private set; } = AppTheme.Classic;
        public static event EventHandler ThemeChanged;

        public static void Initialize()
        {
            try
            {
                object saved = ApplicationData.Current.LocalSettings.Values[ThemeSetting];
                AppTheme theme;
                if (saved is string && System.Enum.TryParse((string)saved, out theme))
                {
                    Current = theme;
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("ThemeManager.LocalSettings", ex);
            }
            Apply(Current, false);
        }

        public static void Toggle()
        {
            Apply(Current == AppTheme.Classic ? AppTheme.Win10 : AppTheme.Classic, true);
        }

        private static void Apply(AppTheme theme, bool persist)
        {
            Current = theme;
            if (persist)
            {
                try
                {
                    ApplicationData.Current.LocalSettings.Values[ThemeSetting] = theme.ToString();
                }
                catch (Exception ex)
                {
                    CrashLog.Write("ThemeManager.Persist", ex);
                }
            }

            if (theme == AppTheme.Classic)
            {
                SetBrush("BackgroundBrush", Color.FromArgb(255, 27, 27, 27));
                SetBrush("SurfaceBrush", Color.FromArgb(255, 37, 37, 37));
                SetBrush("SurfaceAltBrush", Color.FromArgb(255, 48, 48, 48));
                SetBrush("AccentBrush", Color.FromArgb(255, 26, 159, 255));
                SetBrush("AccentPressedBrush", Color.FromArgb(255, 16, 119, 192));
                SetBrush("TextPrimaryBrush", Color.FromArgb(255, 255, 255, 255));
                SetBrush("TextSecondaryBrush", Color.FromArgb(255, 192, 192, 192));
                SetBrush("DividerBrush", Color.FromArgb(255, 69, 69, 69));
                SetBrush("TrackBrush", Color.FromArgb(255, 102, 102, 102));
                SetBrush("ValueChipBrush", Color.FromArgb(255, 44, 44, 44));
                SetBrush("EditorCommandBarBrush", Color.FromArgb(238, 32, 32, 32));
            }
            else
            {
                SetBrush("BackgroundBrush", Color.FromArgb(255, 32, 32, 32));
                SetBrush("SurfaceBrush", Color.FromArgb(255, 43, 43, 43));
                SetBrush("SurfaceAltBrush", Color.FromArgb(255, 50, 50, 50));
                SetBrush("AccentBrush", Color.FromArgb(255, 96, 205, 255));
                SetBrush("AccentPressedBrush", Color.FromArgb(255, 58, 166, 216));
                SetBrush("TextPrimaryBrush", Color.FromArgb(255, 243, 243, 243));
                SetBrush("TextSecondaryBrush", Color.FromArgb(255, 179, 179, 179));
                SetBrush("DividerBrush", Color.FromArgb(255, 63, 63, 63));
                SetBrush("TrackBrush", Color.FromArgb(255, 96, 96, 96));
                SetBrush("ValueChipBrush", Color.FromArgb(255, 51, 51, 51));
                SetBrush("EditorCommandBarBrush", Color.FromArgb(238, 32, 32, 32));
            }

            ApplyVisuals(Window.Current != null ? Window.Current.Content : null);
            var changed = ThemeChanged;
            if (changed != null) changed(null, EventArgs.Empty);
        }

        private static void SetBrush(string key, Color color)
        {
            try
            {
                SolidColorBrush brush = Application.Current == null
                    ? null
                    : Application.Current.Resources[key] as SolidColorBrush;
                if (brush != null)
                {
                    brush.Color = color;
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("ThemeManager.SetBrush", ex);
            }
        }

        /// <summary>
        /// Brush resources update live, but geometry and templates need an explicit pass.
        /// </summary>
        public static void ApplyVisuals(DependencyObject root)
        {
            if (root == null) return;

            try
            {
                ApplyVisualsCore(root);
            }
            catch (Exception ex)
            {
                CrashLog.Write("ThemeManager.ApplyVisuals", ex);
            }
        }

        private static void ApplyVisualsCore(DependencyObject root)
        {

            var element = root as FrameworkElement;
            string marker = element != null ? element.Tag as string : null;

            var border = root as Border;
            if (border != null)
            {
                if (marker == "ThemeCard")
                {
                    border.CornerRadius = Current == AppTheme.Win10 ? new CornerRadius(6) : new CornerRadius(0);
                    border.BorderBrush = Current == AppTheme.Win10
                        ? (Brush)Application.Current.Resources["DividerBrush"]
                        : null;
                    border.BorderThickness = Current == AppTheme.Win10
                        ? new Thickness(1) : new Thickness(0);
                    border.Padding = Current == AppTheme.Win10
                        ? new Thickness(14) : new Thickness(12);
                }
                else if (marker == "ThemeChip")
                {
                    border.CornerRadius = Current == AppTheme.Win10 ? new CornerRadius(4) : new CornerRadius(0);
                }
                else if (marker == "ThemeCommandBar")
                {
                    border.CornerRadius = Current == AppTheme.Win10 ? new CornerRadius(8) : new CornerRadius(0);
                }
            }

            var button = root as Button;
            if (button != null && (marker == "ThemePrimaryButton" || marker == "ThemeSecondaryButton"))
            {
                string templateKey = Current == AppTheme.Win10
                    ? "Win10ButtonTemplate" : "ClassicButtonTemplate";
                ControlTemplate template = Application.Current == null
                    ? null
                    : Application.Current.Resources[templateKey] as ControlTemplate;
                if (template != null)
                {
                    button.Template = template;
                }
                button.Padding = Current == AppTheme.Win10
                    ? new Thickness(14, 8, 14, 8)
                    : new Thickness(16, 9, 16, 9);

                if (marker == "ThemeSecondaryButton")
                {
                    button.BorderThickness = Current == AppTheme.Win10
                        ? new Thickness(1) : new Thickness(2);
                    button.Background = Current == AppTheme.Win10
                        ? Application.Current.Resources["SurfaceAltBrush"] as Brush
                        : new SolidColorBrush(Colors.Transparent);
                }
            }

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                ApplyVisualsCore(VisualTreeHelper.GetChild(root, i));
            }
        }
    }
}
