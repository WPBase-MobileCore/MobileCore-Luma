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
        private bool _syncingSectionSelection;

        public HomePage()
        {
            InitializeComponent();
            ContentFrame.Navigated += OnContentNavigated;
            NavigationCacheMode = NavigationCacheMode.Required;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            var contentActivation = e.Parameter as LumiaLightroom.MobileCore.LumaContentActivation;
            if (contentActivation != null)
            {
                LumiaLightroom.Services.ContentActivation.Set(contentActivation);
                if (contentActivation.Kind == LumiaLightroom.MobileCore.LumaShareKind.Preset)
                {
                    _selectedSection = null;
                    OpenUserPresets();
                }
                else
                {
                    _selectedSection = null;
                    _syncingSectionSelection = true;
                    try { SectionList.SelectedItem = null; }
                    finally { _syncingSectionSelection = false; }
                    ContentFrame.Navigate(typeof(SharedPhotoHostPage));
                }
                return;
            }
            if (string.Equals(e.Parameter as string, "presets", StringComparison.OrdinalIgnoreCase))
            {
                OpenUserPresets();
                return;
            }
            if (string.Equals(e.Parameter as string, "account", StringComparison.OrdinalIgnoreCase))
            {
                NavigateToSection("account");
                return;
            }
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

        public bool HandleBackRequested()
        {
            if (ContentFrame.CanGoBack)
            {
                ContentFrame.GoBack();
                return true;
            }
            return false;
        }

        private void OnSectionSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncingSectionSelection) return;
            ListViewItem item = SectionList.SelectedItem as ListViewItem;
            if (item == null) return;
            NavigateToSection(item.Tag as string ?? "library");
            if (ShellSplitView.DisplayMode == SplitViewDisplayMode.CompactOverlay)
            {
                ShellSplitView.IsPaneOpen = false;
            }
        }

        private void OnContentNavigated(object sender, NavigationEventArgs e)
        {
            string section;
            if (e.Content is LibraryPage) section = "library";
            else if (e.Content is WorksPage) section = "works";
            else if (e.Content is PresetHostPage) section = "presets";
            else if (e.Content is AboutHostPage) section = "about";
            else if (e.Content is AccountHostPage) section = "account";
            else if (e.Content is ShareHostPage) section = "share";
            else return;

            foreach (ListViewItem item in SectionList.Items)
            {
                if (!string.Equals(item.Tag as string, section, StringComparison.OrdinalIgnoreCase)) continue;
                if (ReferenceEquals(SectionList.SelectedItem, item)) return;
                _syncingSectionSelection = true;
                try { SectionList.SelectedItem = item; }
                finally { _syncingSectionSelection = false; }
                break;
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

            bool navigated;
            if (string.Equals(section, "works", StringComparison.OrdinalIgnoreCase))
            {
                navigated = ContentFrame.Navigate(typeof(WorksPage));
            }
            else if (section == "presets")
            {
                navigated = ContentFrame.Navigate(typeof(PresetHostPage));
            }
            else if (string.Equals(section, "about", StringComparison.OrdinalIgnoreCase))
            {
                navigated = ContentFrame.Navigate(typeof(AboutHostPage));
            }
            else if (string.Equals(section, "account", StringComparison.OrdinalIgnoreCase))
            {
                navigated = ContentFrame.Navigate(typeof(AccountHostPage));
            }
            else if (string.Equals(section, "share", StringComparison.OrdinalIgnoreCase))
            {
                navigated = ContentFrame.Navigate(typeof(ShareHostPage));
            }
            else
            {
                navigated = ContentFrame.Navigate(typeof(LibraryPage));
            }

            if (navigated)
            {
                _selectedSection = section;
            }
            else
            {
                _selectedSection = null;
                ShowContentError(new InvalidOperationException("无法打开页面：" + section));
            }
        }

        public void OpenUserPresets()
        {
            NavigateToSection("presets");
            foreach (ListViewItem item in SectionList.Items)
            {
                if (!string.Equals(item.Tag as string, "presets", StringComparison.OrdinalIgnoreCase)) continue;
                _syncingSectionSelection = true;
                try { SectionList.SelectedItem = item; }
                finally { _syncingSectionSelection = false; }
                break;
            }
        }

        private void OnContentNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            _selectedSection = null;
            string page = e.SourcePageType == null ? "(unknown)" : e.SourcePageType.FullName;
            App.LogCrash("HomePage.ContentNavigationFailed",
                new Exception("Failed to load " + page, e.Exception));
            ShowContentError(e.Exception ?? new InvalidOperationException("无法打开页面：" + page));
            e.Handled = true;
        }

        private void ShowContentError(Exception error)
        {
            var panel = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(24)
            };
            panel.Children.Add(new TextBlock
            {
                Text = "页面加载失败。\n" + (error == null ? "未知错误" : error.Message),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            });
            var retry = new Button { Content = "重试", HorizontalAlignment = HorizontalAlignment.Center };
            retry.Click += OnRetrySectionClick;
            panel.Children.Add(retry);
            ContentFrame.Content = panel;
        }

        private void OnRetrySectionClick(object sender, RoutedEventArgs e)
        {
            _selectedSection = null;
            ListViewItem item = SectionList.SelectedItem as ListViewItem;
            NavigateToSection(item == null ? "library" : item.Tag as string ?? "library");
        }
    }

    // AboutPage is a UserControl; Frame navigation requires a Page host.
    public sealed class AboutHostPage : Page
    {
        public AboutHostPage()
        {
            Content = new AboutPage();
        }
    }

    public sealed class PresetHostPage : Page
    {
        public PresetHostPage() { Content = new PresetPage(); }
    }

    public sealed class AccountHostPage : Page
    {
        public AccountHostPage() { Content = new AccountPage(); }
    }

    public sealed class ShareHostPage : Page
    {
        public ShareHostPage() { Content = new SharePage(); }
    }

    public sealed class SharedPhotoHostPage : Page
    {
        public SharedPhotoHostPage() { Content = new SharedPhotoPage(); }
    }
}
