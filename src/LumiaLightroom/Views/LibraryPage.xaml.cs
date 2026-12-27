using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Popups;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// 首页图库：默认相机胶卷；有进程内缓存，冷启动只全量扫一次。
    /// 列表先出，缩略图限流后台加载。
    /// </summary>
    public sealed partial class LibraryPage : Page
    {
        public static LibraryPage Current { get; private set; }
        public ObservableCollection<Photo> Photos { get; } = new ObservableCollection<Photo>();

        private readonly List<Photo> _allPhotos = new List<Photo>();

        private int _viewMode;           // 0=磁贴 1=缩略图 2=列表
        private bool _cameraOnly = true; // 默认相机胶卷
        private bool _newestFirst = true;
        private bool _loading;
        private int _loadGeneration;
        private bool _canImportFromEmptyText;

        public LibraryPage()
        {
            InitializeComponent();
            ThemeManager.ApplyVisuals(this);
            Current = this;
            DataContext = this;
            NavigationCacheMode = NavigationCacheMode.Required;
            UpdateViewModeButtons();
            UpdateSourceButtons();
            UpdateSortButton();
            EmptyText.Tapped += OnEmptyTextTapped;
            Loaded += OnPageLoaded;
            Loaded += (s, e) =>
            {
                if (PhotoGrid != null)
                {
                    PhotoGrid.PointerPressed += OnPhotoPointerPressed;
                    PhotoGrid.PointerMoved += OnPhotoPointerMoved;
                    PhotoGrid.PointerReleased += OnPhotoPointerReleased;
                    PhotoGrid.PointerCaptureLost += OnPhotoPointerReleased;
                }
                if (PhotoList != null)
                {
                    PhotoList.PointerPressed += OnPhotoPointerPressed;
                    PhotoList.PointerMoved += OnPhotoPointerMoved;
                    PhotoList.PointerReleased += OnPhotoPointerReleased;
                    PhotoList.PointerCaptureLost += OnPhotoPointerReleased;
                }
            };
        }

        private async void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            // 有缓存：瞬间显示；无缓存：加载
            if (_allPhotos.Count > 0)
            {
                // 页面被缓存时列表已在，无需重扫
                return;
            }

            // 先尝试进程缓存（从编辑器返回 / 再次进入）
            if (LibraryCache.HasFreshCache(_cameraOnly))
            {
                BindFromCache(LibraryCache.GetCached(_cameraOnly));
                // 后台轻量补缩略图（已有的会跳过）
                StartBackgroundDetails(_allPhotos);
                return;
            }

            await ReloadAsync(forceRefresh: false);
        }

        private void BindFromCache(IReadOnlyList<Photo> source)
        {
            _allPhotos.Clear();
            if (source != null)
            {
                foreach (Photo p in source) _allPhotos.Add(p);
            }
            ApplySortAndBind();
            _canImportFromEmptyText = false;
            EmptyText.Foreground = (SolidColorBrush)Application.Current.Resources["TextSecondaryBrush"];
            EmptyText.Visibility = Photos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (Photos.Count == 0)
            {
                EmptyText.Text = _cameraOnly
                    ? "相机胶卷里还没有照片。\n可点「全部图片」或「导入照片」。"
                    : "没有可显示的照片。";
            }
        }

        private async Task ReloadAsync(bool forceRefresh)
        {
            if (_loading) return;
            _loading = true;
            int gen = ++_loadGeneration;

            try
            {
                // 有旧缓存时先显示旧数据，避免白屏
                if (!forceRefresh && LibraryCache.GetCached(_cameraOnly) != null && _allPhotos.Count == 0)
                {
                    BindFromCache(LibraryCache.GetCached(_cameraOnly));
                }
                else if (_allPhotos.Count == 0)
                {
                    EmptyText.Text = _cameraOnly ? "正在读取相机胶卷…" : "正在读取图片库…";
                    EmptyText.Visibility = Visibility.Visible;
                }

                IReadOnlyList<Photo> loaded = await LibraryCache.LoadAsync(_cameraOnly, forceRefresh);
                if (gen != _loadGeneration) return;

                BindFromCache(loaded);
                StartBackgroundDetails(loaded);
            }
            catch (UnauthorizedAccessException ex)
            {
                App.LogCrash("ReloadAsync.Unauthorized", ex);
                ShowImportFallback("没有图片库权限。可到系统设置 → 隐私 → 图片中允许本应用访问。");
            }
            catch (Exception ex)
            {
                App.LogCrash("ReloadAsync", ex);
                ShowImportFallback("无法访问图库：" + ex.Message);
            }
            finally
            {
                _loading = false;
                UpdateSourceButtons();
                UpdateSortButton();
            }
        }

        private void ShowImportFallback(string message)
        {
            _canImportFromEmptyText = true;
            EmptyText.Text = message + "\n\n点这里直接导入照片（无需图库权限）。";
            EmptyText.Foreground = (SolidColorBrush)Application.Current.Resources["AccentBrush"];
            EmptyText.Visibility = Visibility.Visible;
        }

        private void OnEmptyTextTapped(object sender, TappedRoutedEventArgs e)
        {
            if (_canImportFromEmptyText)
            {
                OnImportClick(EmptyText, new RoutedEventArgs());
            }
        }

        private void StartBackgroundDetails(IReadOnlyList<Photo> photos)
        {
            if (photos == null || photos.Count == 0) return;
            // fire-and-forget：限流缩略图 + 可选元数据
            var _ = LoadDetailsBatchAsync(photos);
        }

        private async Task LoadDetailsBatchAsync(IReadOnlyList<Photo> photos)
        {
            // 先缩略图（用户最关心），再补日期/分辨率
            foreach (Photo photo in photos)
            {
                await LibraryCache.LoadThumbnailAsync(photo);
            }
            // 只给前 12 张补拍摄时间，足够排序修正，避免全量 IO
            int enrich = Math.Min(12, photos.Count);
            for (int i = 0; i < enrich; i++)
            {
                await LibraryCache.EnrichDateAsync(photos[i]);
            }
            // 若当前是按时间排序，日期补完后重排一次
            if (_newestFirst && Photos.Count > 0)
            {
                ApplySortAndBind();
            }
        }

        private void ApplySortAndBind()
        {
            IEnumerable<Photo> ordered = _newestFirst
                ? _allPhotos.OrderByDescending(p => p.DateTaken)
                : _allPhotos.OrderBy(p => p.DateTaken);

            Photos.Clear();
            foreach (Photo p in ordered)
            {
                Photos.Add(p);
            }
        }

        private async void OnSourceClick(object sender, RoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            if (element == null || element.Tag == null) return;
            bool camera = string.Equals(element.Tag as string, "camera", StringComparison.OrdinalIgnoreCase);
            if (camera == _cameraOnly && _allPhotos.Count > 0) return;
            _cameraOnly = camera;
            UpdateSourceButtons();

            // 切换来源：有缓存秒开，无缓存再扫
            _allPhotos.Clear();
            Photos.Clear();
            if (LibraryCache.HasFreshCache(_cameraOnly))
            {
                BindFromCache(LibraryCache.GetCached(_cameraOnly));
                StartBackgroundDetails(_allPhotos);
            }
            else
            {
                await ReloadAsync(forceRefresh: false);
            }
        }

        private void OnSortClick(object sender, RoutedEventArgs e)
        {
            _newestFirst = !_newestFirst;
            UpdateSortButton();
            if (_allPhotos.Count == 0) return;
            ApplySortAndBind();
        }

        private void UpdateSourceButtons()
        {
            var accent = (SolidColorBrush)Application.Current.Resources["AccentBrush"];
            var secondary = (SolidColorBrush)Application.Current.Resources["TextSecondaryBrush"];

            if (SourceCameraButton != null)
            {
                SourceCameraButton.IsChecked = _cameraOnly;
                SourceCameraButton.Foreground = _cameraOnly ? accent : secondary;
            }
            if (SourceAllButton != null)
            {
                SourceAllButton.IsChecked = !_cameraOnly;
                SourceAllButton.Foreground = !_cameraOnly ? accent : secondary;
            }
        }

        private void UpdateSortButton()
        {
            if (SortButton == null) return;
            var accent = (SolidColorBrush)Application.Current.Resources["AccentBrush"];
            SortButton.Label = _newestFirst ? "最新在前" : "最旧在前";
            SortButton.Foreground = accent;
        }

        private void OnViewModeClick(object sender, RoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            if (element != null && element.Tag != null)
            {
                _viewMode = int.Parse((string)element.Tag);
                ApplyViewMode();
            }
        }

        private void ApplyViewMode()
        {
            switch (_viewMode)
            {
                case 1:
                    PhotoGrid.ItemTemplate = (DataTemplate)Resources["ThumbTemplate"];
                    PhotoGrid.Visibility = Visibility.Visible;
                    PhotoList.Visibility = Visibility.Collapsed;
                    break;
                case 2:
                    PhotoGrid.Visibility = Visibility.Collapsed;
                    PhotoList.Visibility = Visibility.Visible;
                    break;
                default:
                    PhotoGrid.ItemTemplate = (DataTemplate)Resources["TileTemplate"];
                    PhotoGrid.Visibility = Visibility.Visible;
                    PhotoList.Visibility = Visibility.Collapsed;
                    break;
            }
            UpdateViewModeButtons();
        }

        private void UpdateViewModeButtons()
        {
            var accent = (SolidColorBrush)Application.Current.Resources["AccentBrush"];
            var secondary = (SolidColorBrush)Application.Current.Resources["TextSecondaryBrush"];
            ViewTilesButton.IsChecked = _viewMode == 0;
            ViewThumbsButton.IsChecked = _viewMode == 1;
            ViewListButton.IsChecked = _viewMode == 2;
            ViewTilesButton.Foreground = _viewMode == 0 ? accent : secondary;
            ViewThumbsButton.Foreground = _viewMode == 1 ? accent : secondary;
            ViewListButton.Foreground = _viewMode == 2 ? accent : secondary;
        }

        private async void OnImportClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FileOpenPicker
                {
                    ViewMode = PickerViewMode.Thumbnail,
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                };
                foreach (string ext in LibraryCache.ImageExtensions)
                {
                    picker.FileTypeFilter.Add(ext);
                }

                #if WINDOWS_PHONE_APP
                picker.PickSingleFileAndContinue();
                await Task.Yield();
                return;
                #else
                ImportSelectedFileAsync(picker);
                #endif
            }
            catch (Exception ex)
            {
                App.LogCrash("ImportClick", ex);
                await ShowErrorAsync("导入失败", FormatException(ex));
            }
        }

        #if !WINDOWS_PHONE_APP
        private async void ImportSelectedFileAsync(FileOpenPicker picker)
        {
            try
            {
                StorageFile file = await picker.PickSingleFileAsync();
                if (file != null) await OpenPhotoAsync(file);
            }
            catch (Exception ex)
            {
                App.LogCrash("ImportClick", ex);
                await ShowErrorAsync("导入失败", FormatException(ex));
            }
        }
        #endif

        public static async void ContinueFileOpen(FileOpenPickerContinuationEventArgs args)
        {
            LibraryPage page = Current;
            if (page == null || args == null || args.Files == null || args.Files.Count == 0) return;

            try
            {
                await page.OpenPhotoAsync(args.Files[0]);
            }
            catch (Exception ex)
            {
                App.LogCrash("ImportContinuation", ex);
                await ShowErrorAsync("导入失败", FormatException(ex));
            }
        }

        private bool _listScrolling;
        private DispatcherTimer _scrollSettleTimer;
        private Windows.Foundation.Point _pressPos;
        private bool _pressTracking;

        private void MarkScrolling()
        {
            _listScrolling = true;
            if (PhotoGrid != null) PhotoGrid.IsItemClickEnabled = false;
            if (PhotoList != null) PhotoList.IsItemClickEnabled = false;
            if (_scrollSettleTimer == null)
            {
                _scrollSettleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _scrollSettleTimer.Tick += (s, args) =>
                {
                    _scrollSettleTimer.Stop();
                    _listScrolling = false;
                    if (PhotoGrid != null) PhotoGrid.IsItemClickEnabled = true;
                    if (PhotoList != null) PhotoList.IsItemClickEnabled = true;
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

        private async void OnPhotoClick(object sender, ItemClickEventArgs e)
        {
            if (_listScrolling) return;
            try
            {
                Photo photo = e.ClickedItem as Photo;
                if (photo == null) return;
                if (photo.File == null)
                {
                    await ShowErrorAsync("无法打开", "这张照片没有关联的文件。");
                    return;
                }
                photo.IsOpened = true;
                await OpenPhotoAsync(photo.File);
            }
            catch (Exception ex)
            {
                App.LogCrash("PhotoClick", ex);
                await ShowErrorAsync("打开失败", FormatException(ex));
            }
        }

        private async Task OpenPhotoAsync(StorageFile file)
        {
            try
            {
                using (var stream = await file.OpenReadAsync())
                {
                    if (stream.Size == 0)
                    {
                        await ShowErrorAsync("无法打开", "文件是空的：" + file.Name);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                App.LogCrash("OpenPhotoAsync.precheck", ex);
                await ShowErrorAsync("无法读取文件", file.Name + "\n" + FormatException(ex));
                return;
            }

            PhotoSession.Current.SetFile(file);
            Frame root = Window.Current.Content as Frame;
            if (root != null)
            {
                root.Navigate(typeof(EditorPage));
            }
            else if (Frame != null)
            {
                Frame.Navigate(typeof(EditorPage));
            }
        }

        private static string FormatException(Exception ex)
        {
            if (ex == null) return "未知错误";
            string msg = ex.Message;
            if (ex.InnerException != null && !string.IsNullOrEmpty(ex.InnerException.Message))
            {
                msg += "\n" + ex.InnerException.Message;
            }
            return msg;
        }

        private static async Task ShowErrorAsync(string title, string content)
        {
            try
            {
                await new MessageDialog(content, title).ShowAsync();
            }
            catch { }
        }
    }
}
