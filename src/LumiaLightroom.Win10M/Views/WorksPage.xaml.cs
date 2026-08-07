using System;
using System.Collections.ObjectModel;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// 作品页：展示本应用导出过的成片（LocalFolder\Works）。
    /// 点击可重新打开编辑。
    /// </summary>
    public sealed partial class WorksPage : Page
    {
        public ObservableCollection<Photo> Works => WorksLibrary.Current.Works;

        public WorksPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Required;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            Loaded += (s, e) =>
            {
                if (WorkGrid != null)
                {
                    WorkGrid.PointerPressed += OnPhotoPointerPressed;
                    WorkGrid.PointerMoved += OnPhotoPointerMoved;
                    WorkGrid.PointerReleased += OnPhotoPointerReleased;
                    WorkGrid.PointerCaptureLost += OnPhotoPointerReleased;
                }
            };
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            WorksLibrary.Current.Changed += OnWorksChanged;
            await WorksLibrary.Current.ReloadAsync();
            UpdateEmptyState();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            WorksLibrary.Current.Changed -= OnWorksChanged;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            await WorksLibrary.Current.ReloadAsync();
            UpdateEmptyState();
        }

        private void OnWorksChanged(object sender, EventArgs e) => UpdateEmptyState();

        private void UpdateEmptyState()
        {
            try
            {
                if (EmptyText == null || WorkGrid == null || CountText == null) return;
                int n = Works != null ? Works.Count : 0;
                EmptyText.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
                WorkGrid.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
                CountText.Text = n == 0
                    ? "导出后的成片会出现在这里"
                    : ("共 " + n + " 个作品 · 点按可继续编辑");
            }
            catch (Exception ex)
            {
                App.LogCrash("WorksPage.UpdateEmptyState", ex);
            }
        }

        private async void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            await WorksLibrary.Current.ReloadAsync();
            UpdateEmptyState();
        }

        private bool _listScrolling;
        private DispatcherTimer _scrollSettleTimer;
        private Windows.Foundation.Point _pressPos;
        private bool _pressTracking;

        private void MarkScrolling()
        {
            _listScrolling = true;
            if (WorkGrid != null) WorkGrid.IsItemClickEnabled = false;
            if (_scrollSettleTimer == null)
            {
                _scrollSettleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _scrollSettleTimer.Tick += (s, args) =>
                {
                    _scrollSettleTimer.Stop();
                    _listScrolling = false;
                    if (WorkGrid != null) WorkGrid.IsItemClickEnabled = true;
                };
            }
            _scrollSettleTimer.Stop();
            _scrollSettleTimer.Start();
        }

        private void OnPhotoPointerPressed(object sender, Windows.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            _pressTracking = true;
            _pressPos = e.GetCurrentPoint(null).Position;
        }

        private void OnPhotoPointerMoved(object sender, Windows.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (!_pressTracking) return;
            var p = e.GetCurrentPoint(null).Position;
            double dx = p.X - _pressPos.X;
            double dy = p.Y - _pressPos.Y;
            if (dx * dx + dy * dy > 100)
            {
                _pressTracking = false;
                MarkScrolling();
            }
        }

        private void OnPhotoPointerReleased(object sender, Windows.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            _pressTracking = false;
        }

        private async void OnWorkClick(object sender, ItemClickEventArgs e)
        {
            if (_listScrolling) return;
            Photo photo = e.ClickedItem as Photo;
            if (photo == null || photo.File == null) return;
            try
            {
                PhotoSession.Current.SetFile(photo.File);
                if (Frame != null)
                {
                    // 作品页嵌在 HomePage 的 Frame 里时，用根 Frame 导航到编辑器
                    var root = Window.Current.Content as Frame;
                    if (root != null)
                    {
                        root.Navigate(typeof(EditorPage));
                    }
                    else
                    {
                        Frame.Navigate(typeof(EditorPage));
                    }
                }
            }
            catch (Exception ex)
            {
                App.LogCrash("WorksPage.Open", ex);
                var dlg = new ContentDialog
                {
                    Title = "无法打开作品",
                    Content = ex.Message,
                    SecondaryButtonText = "确定",
                };
                try { await dlg.ShowAsync(); } catch { }
            }
        }
    }
}
