using System;
using LumiaLightroom.Services;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// Fluent-style application shell using stable UWP SplitView primitives.
    /// </summary>
    public sealed partial class HomePage : Page
    {
        private string _selectedSection;

        public HomePage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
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
            ShellSplitView.IsPaneOpen = !ShellSplitView.IsPaneOpen;
        }

        private void OnSectionSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ListViewItem item = SectionList.SelectedItem as ListViewItem;
            if (item == null) return;
            NavigateToSection(item.Tag as string ?? "library");
            if (ShellSplitView.DisplayMode == SplitViewDisplayMode.CompactOverlay)
            {
                ShellSplitView.IsPaneOpen = false;
            }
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
