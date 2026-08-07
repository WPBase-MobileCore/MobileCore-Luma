using System;
using LumiaLightroom.Services;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// WP8.1-compatible application shell with a switchable visual theme.
    /// </summary>
    public sealed partial class HomePage : Page
    {
        private string _selectedSection;

        public HomePage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            ThemeManager.ThemeChanged += OnThemeChanged;
            UpdateThemeButton();
            ApplyThemeLayout();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (SectionList.SelectedItem == null)
            {
                SectionList.SelectedIndex = 0;
            }
            else
            {
                NavigateToSection(_selectedSection ?? "library");
            }
        }

        private void OnPaneButtonClick(object sender, RoutedEventArgs e)
        {
            NavigationColumn.Width = new GridLength(
                NavigationColumn.Width.Value > 0 ? 0 : GetNavigationWidth());
        }

        private void OnSectionSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ListViewItem item = SectionList.SelectedItem as ListViewItem;
            if (item == null) return;
            NavigateToSection(item.Tag as string ?? "library");
            NavigationColumn.Width = new GridLength(0);
        }

        private void OnThemeButtonClick(object sender, RoutedEventArgs e)
        {
            ThemeManager.Toggle();
            UpdateThemeButton();
        }

        private void UpdateThemeButton()
        {
            if (ThemeButton != null)
            {
                ThemeButton.Content = ThemeManager.Current == AppTheme.Classic
                    ? "WP 经典" : "Win10 风格";
            }
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            UpdateThemeButton();
            ApplyThemeLayout();
        }

        private double GetNavigationWidth()
        {
            return ThemeManager.Current == AppTheme.Classic ? 280 : 220;
        }

        private void ApplyThemeLayout()
        {
            bool classic = ThemeManager.Current == AppTheme.Classic;

            if (ShellHeader != null)
            {
                ShellHeader.Height = classic ? 72 : 52;
                ShellHeader.Background = classic
                    ? Application.Current.Resources["BackgroundBrush"] as Windows.UI.Xaml.Media.Brush
                    : Application.Current.Resources["SurfaceAltBrush"] as Windows.UI.Xaml.Media.Brush;
            }
            if (PaneColumn != null) PaneColumn.Width = new GridLength(classic ? 72 : 52);
            if (NavigationTitle != null)
            {
                NavigationTitle.FontSize = classic ? 24 : 18;
                NavigationTitle.FontWeight = classic
                    ? Windows.UI.Text.FontWeights.Light
                    : Windows.UI.Text.FontWeights.SemiLight;
            }
            if (ShellTitle != null)
            {
                ShellTitle.FontSize = classic ? 30 : 20;
                ShellTitle.FontWeight = classic
                    ? Windows.UI.Text.FontWeights.Light
                    : Windows.UI.Text.FontWeights.SemiBold;
            }
            if (PaneButton != null)
            {
                PaneButton.Width = classic ? 72 : 52;
                PaneButton.Height = classic ? 72 : 52;
                PaneButton.Padding = classic ? new Thickness(22) : new Thickness(14);
            }
            if (NavigationColumn != null && NavigationColumn.Width.Value > 0)
            {
                NavigationColumn.Width = new GridLength(GetNavigationWidth());
            }

            ThemeManager.ApplyVisuals(this);
        }

        private void NavigateToSection(string section)
        {
            if (string.Equals(_selectedSection, section, StringComparison.OrdinalIgnoreCase))
            {
                if (section == "works")
                {
                    var _ = WorksLibrary.Current.ReloadAsync();
                }
                return;
            }

            _selectedSection = section;
            if (string.Equals(section, "works", StringComparison.OrdinalIgnoreCase))
            {
                ContentFrame.Navigate(typeof(WorksPage));
            }
            else
            {
                ContentFrame.Navigate(typeof(LibraryPage));
            }
        }

        private void OnContentNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            App.LogCrash("HomePage.ContentNavigationFailed",
                new Exception("Failed to load " + e.SourcePageType.FullName, e.Exception));
        }
    }
}
