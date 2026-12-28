using System;
using LumiaLightroom.MobileCore;
using LumiaLightroom.Services;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace LumiaLightroom.Views
{
    public sealed partial class HomePage : Page
    {
        private readonly Button[] _sections;
        private LibraryPage _library;
        private string _section;
        private SplitViewDisplayMode? _layout;

        public HomePage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            _sections = new[] { LibraryNav, WorksNav, PresetsNav, ShareNav, AccountNav, AboutNav };
            SizeChanged += (sender, args) => UpdateLayoutMode(args.NewSize.Width);
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            UpdateLayoutMode(Window.Current.Bounds.Width);
            if (_section == null || e.NavigationMode == NavigationMode.New)
                ActivateSection(e.Parameter);
        }

        public void ActivateSection(object parameter)
        {
            var content = parameter as LumaContentActivation;
            if (content != null)
            {
                ContentActivation.Set(content);
                ShowSection(content.Kind == LumaShareKind.Preset ? "presets" : "photo", true);
                return;
            }
            var route = parameter as string;
            if (route == "account" || route == "presets") ShowSection(route, true);
            else ShowSection("library");
        }

        public void CompleteSignIn(Uri callback)
        {
            ShowSection("account", true, callback);
        }

        private void UpdateLayoutMode(double width)
        {
            var mode = width >= 800 ? SplitViewDisplayMode.CompactInline :
                       width >= 600 ? SplitViewDisplayMode.CompactOverlay : SplitViewDisplayMode.Overlay;
            if (_layout == mode) return;
            _layout = mode;
            Shell.DisplayMode = mode;
            Shell.IsPaneOpen = mode == SplitViewDisplayMode.CompactInline;
        }

        public bool CanGoBack { get { return _section != null && _section != "library"; } }

        public bool HandleBackRequested()
        {
            if (Shell.IsPaneOpen && Shell.DisplayMode != SplitViewDisplayMode.CompactInline)
            {
                Shell.IsPaneOpen = false;
                return true;
            }
            if (!CanGoBack) return false;
            ShowSection("library");
            return true;
        }

        public void OpenUserPresets() { ShowSection("presets"); }

        private void OnSectionClick(object sender, RoutedEventArgs e)
        {
            ShowSection((string)((Button)sender).Tag);
        }

        private void OnMenuClick(object sender, RoutedEventArgs e) { Shell.IsPaneOpen = !Shell.IsPaneOpen; }
        private void OnRetryClick(object sender, RoutedEventArgs e) { ShowSection(_section, true); }

        private async void OnImportClick(object sender, RoutedEventArgs e)
        {
            if (_library == null) return;
            ImportButton.IsEnabled = false;
            try { await _library.ImportAsync(); }
            finally { ImportButton.IsEnabled = true; }
        }

        private void ShowSection(string section, bool reload = false, Uri callback = null)
        {
            if (Shell.DisplayMode != SplitViewDisplayMode.CompactInline) Shell.IsPaneOpen = false;
            if (!reload && section == _section && Workspace.Content != null) return;

            _section = section;
            Heading.Text = "分享的照片";
            foreach (var item in _sections)
            {
                bool active = (string)item.Tag == section;
                if (active) Heading.Text = Windows.UI.Xaml.Automation.AutomationProperties.GetName(item);
                item.Background = new SolidColorBrush(active ? Color.FromArgb(34, 150, 214, 255) : Colors.Transparent);
                item.BorderBrush = new SolidColorBrush(active ? Color.FromArgb(255, 150, 214, 255) : Colors.Transparent);
            }

            try
            {
                Workspace.Content = CreateSection(section, callback);
                ErrorPanel.Visibility = Visibility.Collapsed;
                ImportButton.Visibility = section == "library" ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception error)
            {
                App.LogCrash("HomePage." + section, new Exception(error.GetType().Name + " " + error.HResult));
                Workspace.Content = null;
                ImportButton.Visibility = Visibility.Collapsed;
                ErrorPanel.Visibility = Visibility.Visible;
            }
            App.UpdateBackButton(Frame);
        }

        private FrameworkElement CreateSection(string section, Uri callback)
        {
            switch (section)
            {
                case "account": return new AccountPage { SignInCallback = callback };
                case "works": return new WorksPage();
                case "presets": return new PresetPage();
                case "share": return new SharePage();
                case "photo": return new SharedPhotoPage();
                case "about": return new AboutPage();
                default:
                    if (_library == null) _library = new LibraryPage();
                    return _library;
            }
        }
    }
}
