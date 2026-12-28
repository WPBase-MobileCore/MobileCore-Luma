using System;
using LumiaLightroom.Services;
using Windows.ApplicationModel;
using Windows.UI.Xaml.Media.Imaging;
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
            LoadTileSettings();
            TileBackgroundPicker.SelectionChanged += OnTileBackgroundChanged;
            LiveTileSwitch.Toggled += OnLiveTileToggled;
            PackageVersion version = Package.Current.Id.Version;
            VersionText.Text = string.Format("版本 {0}.{1}.{2}.{3} · Luma", version.Major, version.Minor, version.Build, version.Revision);
        }

        private bool _loadingTileSettings;

        private void LoadTileSettings()
        {
            _loadingTileSettings = true;
            var background = LiveTileService.SelectedBackground;
            foreach (ComboBoxItem option in TileBackgroundPicker.Items)
            {
                if ((string)option.Tag == background.ToString())
                {
                    TileBackgroundPicker.SelectedItem = option;
                    break;
                }
            }
            ShowTilePreview(background);
            LiveTileSwitch.IsOn = LiveTileService.Enabled;
            _loadingTileSettings = false;
        }

        private void ShowTilePreview(LiveTileService.Background background)
        {
            TilePreview.Source = new BitmapImage(new Uri(LiveTileService.ImagePath(background, "Wide310x150Logo")));
        }

        private void OnTileBackgroundChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingTileSettings) return;
            var option = TileBackgroundPicker.SelectedItem as ComboBoxItem;
            LiveTileService.Background background;
            if (option == null || !Enum.TryParse(option.Tag as string, out background)) return;
            bool saved = LiveTileService.SetBackground(background);
            TileSaveError.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
            if (saved) ShowTilePreview(background);
            else LoadTileSettings();
        }

        private void OnLiveTileToggled(object sender, RoutedEventArgs e)
        {
            if (_loadingTileSettings) return;
            bool saved = LiveTileService.SetEnabled(LiveTileSwitch.IsOn);
            TileSaveError.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
            if (!saved) LoadTileSettings();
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
