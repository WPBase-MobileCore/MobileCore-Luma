using System;
using Windows.ApplicationModel;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace LumiaLightroom.Views
{
    public sealed partial class AboutPage : UserControl
    {
        public AboutPage()
        {
            InitializeComponent();
            LiveTileSwitch.IsOn = Services.LiveTileService.Enabled;
            LiveTileSwitch.Toggled += OnLiveTileToggled;
            PackageVersion version = Package.Current.Id.Version;
            VersionText.Text = string.Format("版本 {0}.{1}.{2}.{3} · Luma", version.Major, version.Minor, version.Build, version.Revision);
        }

        private void OnLiveTileToggled(object sender, RoutedEventArgs e)
        {
            Services.LiveTileService.Enabled = LiveTileSwitch.IsOn;
        }

        private async void OnRepositoryClick(object sender, RoutedEventArgs e)
        {
            await Launcher.LaunchUriAsync(new Uri("https://github.com/WPBase-MobileCore/MobileCore-Luma"));
        }

        private async void OnDocsClick(object sender, RoutedEventArgs e)
        {
            await Launcher.LaunchUriAsync(new Uri("https://github.com/WPBase-MobileCore/MobileCore-Docs"));
        }
    }
}
