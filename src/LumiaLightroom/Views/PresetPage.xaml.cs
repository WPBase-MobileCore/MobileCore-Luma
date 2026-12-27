using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using MegaApp.Sdk.Uwp;
#if WINDOWS_PHONE_APP
using Windows.ApplicationModel.Activation;
#endif

namespace LumiaLightroom.Views
{
    /// <summary>
    /// User preset library. Every persistence operation goes through PresetStore and
    /// every JSON conversion through PresetCodec; failed writes leave the previous
    /// library state intact and the editor open for correction.
    /// </summary>
    public sealed partial class PresetPage : Page
    {
        private readonly List<PresetDocument> _all = new List<PresetDocument>();
        private readonly List<PresetDocument> _visible = new List<PresetDocument>();
        private PresetDocument _editing;
        private bool _favoritesOnly;
        private bool _busy;
        private CancellationTokenSource _socialCancellation;
        private DataTransferManager _shareManager;
#if WINDOWS_PHONE_APP
        private EventHandler<DataRequestedEventArgs> _shareHandler;
#else
        private TypedEventHandler<DataTransferManager, DataRequestedEventArgs> _shareHandler;
#endif
#if WINDOWS_PHONE_APP
        private static readonly UnicodeEncoding FileEncoding = new UnicodeEncoding(false, false);
#else
        private static readonly Windows.Storage.Streams.UnicodeEncoding FileEncoding = Windows.Storage.Streams.UnicodeEncoding.Utf8;
#endif

        /// <summary>
        /// Optional host-provided service. UWP uses MobileCoreRuntime.Social when null;
        /// WP8.1 reports a clear unsupported reason until a host supplies an implementation.
        /// </summary>
        public static ILumaSocialService ShareService { get; set; }

#if WINDOWS_PHONE_APP
        private static Action<StorageFile> _pendingImport;
        private static Action<StorageFile, string> _pendingExport;
        private static string _pendingExportJson;
#endif

        public PresetPage()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            await RefreshAsync();
            await HandlePendingActivationAsync();
        }

        private async Task HandlePendingActivationAsync()
        {
            var activation = ContentActivation.Take(LumaShareKind.Preset);
            if (activation == null) return;
            if (string.IsNullOrEmpty(activation.ShareRef))
            {
                var local = await PresetStore.Current.FindAsync(activation.ContentId);
                StatusText.Text = local == null ? "本机没有这张卡片对应的预设。" : "已定位本机预设：" + local.Name;
                return;
            }
            SetBusy(true);
            try
            {
                StatusText.Text = "正在从 MobileCore 解析预设分享…";
                ILumaSocialService social;
#if !WINDOWS_PHONE_APP
                var runtime = MobileCoreRuntime.Current;
                await runtime.EnsureInitializedAsync();
                if (!runtime.Config.IsEnabled) throw new InvalidOperationException(runtime.Config.DisabledReason);
                social = runtime.Social;
#else
                var runtime = Wp81MobileCoreRuntime.Current;
                await runtime.EnsureInitializedAsync();
                if (!runtime.Config.IsEnabled) throw new InvalidOperationException(runtime.Config.DisabledReason);
                social = runtime.Social;
#endif
                if (social == null) throw new InvalidOperationException("Social 内容解析服务不可用。");
                var content = await social.ResolveSharedContentAsync(activation.ShareRef, System.Threading.CancellationToken.None);
                if (content == null || content.Kind != LumaShareKind.Preset ||
                    !string.Equals(content.ContentId, activation.ContentId, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(content.ShareRef, activation.ShareRef, StringComparison.Ordinal))
                    throw new InvalidOperationException("服务端返回的预设内容与深链不匹配。");
                var preset = PresetCodec.Deserialize(content.DetailsJson);
                if (!string.Equals(preset.Id, activation.ContentId, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("预设 JSON 的 id 与深链不匹配。");
                string preview = "预设：" + preset.Name + Environment.NewLine +
                    "说明：" + preset.Description + Environment.NewLine +
                    "作者：" + content.Author + Environment.NewLine +
                    "参数摘要：" + content.ParameterSummary + Environment.NewLine + Environment.NewLine +
                    "导入后会保存到本机预设库；同 id 已存在时将覆盖。";
                if (!await ConfirmAsync("导入 Luma 预设", preview, "确认导入")) return;
                await PresetStore.Current.SaveAsync(preset);
                StatusText.Text = "已导入预设：" + preset.Name;
            }
            catch (Exception error) { await ShowErrorAsync("预设导入失败。", error); }
            finally { SetBusy(false); await RefreshAsync(); }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            EditorPopup.IsOpen = false;
            if (_socialCancellation != null)
            {
                _socialCancellation.Cancel();
                _socialCancellation = null;
            }
            if (_shareManager != null && _shareHandler != null)
                _shareManager.DataRequested -= _shareHandler;
            _shareManager = null;
            _shareHandler = null;
        }

        private async Task RefreshAsync()
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                IReadOnlyList<PresetDocument> documents = await PresetStore.Current.LoadAllAsync();
                _all.Clear();
                _all.AddRange(documents);
                ApplyFilter();
                StatusText.Text = _all.Count == 0 ? "尚无预设。调整照片后点击“保存当前”。" : "已加载 " + _all.Count + " 个预设。";
            }
            catch (Exception error)
            {
                // Keep the last known list usable; do not delete or replace files on read failure.
                StatusText.Text = "预设库读取失败，现有列表已保留。" + Environment.NewLine + FriendlyError(error);
            }
            finally { SetBusy(false); }
        }

        private void ApplyFilter()
        {
            _visible.Clear();
            foreach (PresetDocument preset in _all)
            {
                if (!_favoritesOnly || preset.Favorite) _visible.Add(preset);
            }
            PresetList.ItemsSource = null;
            PresetList.ItemsSource = _visible;
            FavoriteFilterButton.Content = _favoritesOnly ? "显示全部" : "收藏筛选";
        }

        private void OnFilterClick(object sender, RoutedEventArgs e)
        {
            _favoritesOnly = !_favoritesOnly;
            ApplyFilter();
        }

        private async void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            await RefreshAsync();
        }

        private async void OnSaveCurrentClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            OpenSaveCurrent(PhotoSession.Current.Adjust);
        }

        /// <summary>Shared editor entry point for the EditPage toolbar.</summary>
        public static void ShowSaveCurrentEditor(AdjustmentSettings source)
        {
            var page = new PresetPage();
            page.OpenSaveCurrent(source);
        }

        private async void OpenSaveCurrent(AdjustmentSettings source)
        {
            try
            {
                _editing = PresetDocument.FromAdjustments(source, "未命名预设", string.Empty, false);
                NameBox.Text = _editing.Name;
                DescriptionBox.Text = string.Empty;
                FavoriteBox.IsChecked = false;
                EditorErrorText.Text = string.Empty;
                EditorTitle.Text = "保存当前编辑为预设";
                EditorPopup.IsOpen = true;
                NameBox.Focus(FocusState.Programmatic);
                NameBox.SelectAll();
            }
            catch (Exception error) { await ShowErrorAsync("无法读取当前编辑。", error); }
        }

        private void OnEditClick(object sender, RoutedEventArgs e)
        {
            var preset = (sender as Button)?.Tag as PresetDocument;
            if (_busy || preset == null) return;
            _editing = preset;
            NameBox.Text = preset.Name;
            NameBox.MaxLength = PresetCodec.MaxNameLength;
            DescriptionBox.Text = preset.Description ?? string.Empty;
            DescriptionBox.MaxLength = PresetCodec.MaxDescriptionLength;
            FavoriteBox.IsChecked = preset.Favorite;
            EditorErrorText.Text = string.Empty;
            EditorTitle.Text = "编辑预设信息";
            EditorPopup.IsOpen = true;
            NameBox.Focus(FocusState.Programmatic);
            NameBox.SelectAll();
        }

        private void OnCancelEditClick(object sender, RoutedEventArgs e)
        {
            EditorPopup.IsOpen = false;
            _editing = null;
        }

        private async void OnConfirmEditClick(object sender, RoutedEventArgs e)
        {
            if (_busy || _editing == null) return;
            PresetDocument target = _editing;
            string oldName = target.Name;
            string oldDescription = target.Description ?? string.Empty;
            bool oldFavorite = target.Favorite;
            string name = (NameBox.Text ?? string.Empty).Trim();
            string description = (DescriptionBox.Text ?? string.Empty).Trim();
            bool favorite = FavoriteBox.IsChecked == true;
            if (target.Name != name) target.Name = name;
            if (target.Description != description) target.Description = description;
            if (target.Favorite != favorite) target.Favorite = favorite;
            SetBusy(true);
            try
            {
                // Validation and atomic replacement happen before any UI state is committed.
                PresetCodec.Validate(target);
                await PresetStore.Current.SaveAsync(target);
                EditorPopup.IsOpen = false;
                _editing = null;
                StatusText.Text = "已保存预设：" + target.Name;
                try { await LoadListQuietAsync(); }
                catch (Exception refreshError)
                {
                    StatusText.Text = "预设已保存，但列表刷新失败；返回此页可重试。" + Environment.NewLine + FriendlyError(refreshError);
                }
            }
            catch (Exception error)
            {
                target.Name = oldName;
                target.Description = oldDescription;
                target.Favorite = oldFavorite;
                ApplyFilter();
                EditorErrorText.Text = "保存失败，输入已保留，可修改后重试。" + Environment.NewLine + FriendlyError(error);
            }
            finally { SetBusy(false); }
        }

        private async void OnFavoriteClick(object sender, RoutedEventArgs e)
        {
            var preset = (sender as Button)?.Tag as PresetDocument;
            if (_busy || preset == null) return;
            bool previous = preset.Favorite;
            preset.Favorite = !previous;
            SetBusy(true);
            try
            {
                await PresetStore.Current.SaveAsync(preset);
                StatusText.Text = preset.Favorite ? "已收藏：" + preset.Name : "已取消收藏：" + preset.Name;
                ApplyFilter();
            }
            catch (Exception error)
            {
                preset.Favorite = previous;
                StatusText.Text = "收藏状态保存失败，已恢复原状态。" + Environment.NewLine + FriendlyError(error);
                ApplyFilter();
            }
            finally { SetBusy(false); }
        }

        private async void OnApplyClick(object sender, RoutedEventArgs e)
        {
            var preset = (sender as Button)?.Tag as PresetDocument;
            if (_busy || preset == null) return;
            try
            {
                PhotoSession.Current.PushHistory();
                preset.ApplyTo(PhotoSession.Current.Adjust);
                PhotoSession.Current.InvalidatePreview();
                StatusText.Text = "已应用“" + preset.Name + "”。可返回编辑器查看，或从图库选择其他照片后再次应用。";
            }
            catch (Exception error) { await ShowErrorAsync("预设应用失败，当前编辑未被替换。", error); }
        }

        private async void OnDeleteClick(object sender, RoutedEventArgs e)
        {
            var preset = (sender as Button)?.Tag as PresetDocument;
            if (_busy || preset == null) return;
            if (!await ConfirmAsync("删除预设？", "将删除“" + preset.Name + "”。此操作不会删除照片，且无法撤销。", "删除")) return;
            SetBusy(true);
            try
            {
                await PresetStore.Current.DeleteAsync(preset.Id);
                StatusText.Text = "已删除：" + preset.Name;
                await LoadListQuietAsync();
            }
            catch (Exception error) { await ShowErrorAsync("删除失败，预设仍保留在库中。", error); }
            finally { SetBusy(false); }
        }

        private async void OnImportClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
#if !WINDOWS_PHONE_APP
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, ViewMode = PickerViewMode.List };
                picker.FileTypeFilter.Add(".json");
                StorageFile file = await picker.PickSingleFileAsync();
                if (file != null) await ImportFileAsync(file);
#else
                var picker = new FileOpenPicker
                {
                    ViewMode = PickerViewMode.List,
                    SuggestedStartLocation = PickerLocationId.DocumentsLibrary
                };
                picker.FileTypeFilter.Add(".json");
                _pendingImport = ImportFileAsync;
                PresetPageContinueOpen(picker);
#endif
            }
            catch (Exception error) { await ShowErrorAsync("无法打开导入选择器。", error); }
            finally { SetBusy(false); }
        }

        private async void OnExportClick(object sender, RoutedEventArgs e)
        {
            var preset = (sender as Button)?.Tag as PresetDocument;
            if (_busy || preset == null) return;
            SetBusy(true);
            try
            {
                string json = await PresetStore.Current.ExportAsync(preset.Id);
                string fileName = SafeFileName(preset.Name) + PresetStore.FileExtension;
#if !WINDOWS_PHONE_APP
                var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeChoices.Add("Luma 预设 JSON", new List<string> { ".json" });
                picker.SuggestedFileName = fileName;
                StorageFile file = await picker.PickSaveFileAsync();
                if (file != null)
                {
                    await FileIO.WriteTextAsync(file, json, FileEncoding);
                    StatusText.Text = "已导出：" + file.Name;
                }
#else
                _pendingExport = ExportFileAsync;
                _pendingExportJson = null;
                PresetPageContinueSave(fileName, json);
#endif
            }
            catch (Exception error) { await ShowErrorAsync("导出失败，现有预设未改变。", error); }
            finally { SetBusy(false); }
        }

        private async Task ImportFileAsync(StorageFile file)
        {
            if (file == null) { StatusText.Text = "已取消导入。"; return; }
            SetBusy(true);
            try
            {
                ulong size = (await file.GetBasicPropertiesAsync()).Size;
                if (size == 0 || size > (ulong)PresetCodec.MaxJsonBytes)
                    throw new PresetFormatException("document", "请选择 1 字节至 256 KiB 的 JSON 文件。");
                string json = await FileIO.ReadTextAsync(file, FileEncoding);
                if (Encoding.UTF8.GetByteCount(json) > PresetCodec.MaxJsonBytes)
                    throw new PresetFormatException("document", "预设文件超过 256 KiB。");
                PresetDocument imported = await PresetStore.Current.ImportAsync(json);
                await LoadListQuietAsync();
                StatusText.Text = "已导入：" + imported.Name;
            }
            catch (Exception error)
            {
                StatusText.Text = "导入失败，未写入无效预设。" + Environment.NewLine + FriendlyError(error);
            }
            finally { SetBusy(false); }
        }

        private async Task ExportFileAsync(StorageFile file, string json)
        {
            if (file == null) { StatusText.Text = "已取消导出。"; return; }
            SetBusy(true);
            try
            {
                await FileIO.WriteTextAsync(file, json, FileEncoding);
                StatusText.Text = "已导出：" + file.Name;
            }
            catch (Exception error) { StatusText.Text = "导出失败，预设库未改变。" + Environment.NewLine + FriendlyError(error); }
            finally { SetBusy(false); }
        }

        private async Task LoadListQuietAsync()
        {
            IReadOnlyList<PresetDocument> documents = await PresetStore.Current.LoadAllAsync();
            _all.Clear();
            _all.AddRange(documents);
            ApplyFilter();
        }

#if WINDOWS_PHONE_APP
        // Root App.OnActivated forwards all picker activations here, even after process recreation.
        // A different page may have owned the picker; null callbacks make forwarding harmless.
        public static void ContinueFileOpen(FileOpenPickerContinuationEventArgs args)
        {
            Action<StorageFile> pending = _pendingImport;
            _pendingImport = null;
            StorageFile file = args == null ? null : args.Files.Count == 0 ? null : args.Files[0];
            if (pending != null) pending(file);
        }

        public static void ContinueFileSave(FileSavePickerContinuationEventArgs args)
        {
            Action<StorageFile, string> pending = _pendingExport;
            string json = _pendingExportJson;
            _pendingExport = null;
            _pendingExportJson = null;
            if (pending != null) pending(args == null ? null : args.File, json);
        }

        // Separate helpers keep the JSON outside platform picker state and make the continuation API explicit.
        private static void PresetPageContinueOpen(FileOpenPicker picker) { picker.PickSingleFileAndContinue(); }

        private static void PresetPageContinueSave(string fileName, string json)
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeChoices.Add("Luma 预设 JSON", new List<string> { ".json" });
            picker.SuggestedFileName = fileName;
            picker.SuggestedSaveFile = null;
            _pendingExportJson = json;
            picker.PickSaveFileAndContinue();
        }
#endif

        private async void OnShareClick(object sender, RoutedEventArgs e)
        {
            var preset = (sender as Button)?.Tag as PresetDocument;
            if (_busy || preset == null) return;
            var cancellation = new CancellationTokenSource();
            _socialCancellation = cancellation;
            CancellationToken token = cancellation.Token;
            SetBusy(true);
            try
            {
#if !WINDOWS_PHONE_APP
                var runtime = MobileCoreRuntime.Current;
                await runtime.EnsureInitializedAsync();
                if (!runtime.Config.IsEnabled)
                    throw new InvalidOperationException("分享服务未配置：" + (runtime.Config.DisabledReason ?? "MobileCore 已禁用。"));
                ILumaSocialService social = ShareService ?? runtime.Social;
                if (social == null) throw new InvalidOperationException("分享服务未实现：ILumaSocialService 不可用。");
#else
                await Task.Yield();
                var wpRuntime = Wp81MobileCoreRuntime.Current;
                await wpRuntime.EnsureInitializedAsync();
                ShareService = ShareService ?? wpRuntime.Social;
                ILumaSocialService social = ShareService;
                if (social == null)
                    throw new InvalidOperationException("WP8.1 分享服务未配置：请先完成 MobileCore 账户与开发者平台登记。可先导出 JSON。");
#endif
                var content = new LumaShareContent
                {
                    Kind = LumaShareKind.Preset,
                    ContentId = preset.Id,
                    Title = preset.Name,
                    Description = preset.Description ?? string.Empty,
                    Message = string.Empty,
                    DetailsJson = PresetCodec.Serialize(preset),
                    PhotoSource = null,
                    Author = "本地预设",
                    ParameterSummary = DescribeParameters(preset.Adjustments)
                };
                StatusText.Text = "正在生成分享预览，尚未创建分享。";
                var progress = new Progress<int>(value => StatusText.Text = "正在准备分享预览：" + value + "%");
                LumaPreparedShare preview = await social.PrepareAsync(content, progress, token);
                string deepLink;
                LumaSharePolicy.TryBuildDeepLink(content.Kind, content.ContentId, out deepLink);
                string previewText = "预设：" + content.Title + Environment.NewLine +
                    content.Description + Environment.NewLine + Environment.NewLine +
                    "卡片：" + preview.CardTypeId + " · 模板 " + preview.TemplateVersion +
                    " · 哈希 " + preview.TemplateHash + Environment.NewLine +
                    "打开链接：" + deepLink + Environment.NewLine + Environment.NewLine +
                    "只有确认后才会创建 Social 分享草稿；不会自动发布。";
                bool confirmed = await ConfirmAsync("确认分享预览", previewText, "确认分享");
                if (!confirmed)
                {
                    StatusText.Text = "已取消分享，未创建分享草稿。";
                    return;
                }
                // This is the only CreateConfirmedDraftAsync call; it is strictly after explicit preview confirmation.
                LumaShareDraft draft = await social.CreateConfirmedDraftAsync(preview, true, token);
                ShareEnvelope envelope;
                if (!ShareEnvelope.TryParse(draft.ShareEnvelopeJson, out envelope))
                {
                    StatusText.Text = "分享草稿 " + draft.ShareRef + " 已创建，但分享 envelope 无效，无法打开系统分享面板。";
                    return;
                }
                try
                {
                    if (_shareManager != null && _shareHandler != null)
                        _shareManager.DataRequested -= _shareHandler;
                    _shareManager = DataTransferManager.GetForCurrentView();
                    _shareHandler = (s, args) => args.Request.Data = MegaSystemShare.CreatePackage(envelope);
                    _shareManager.DataRequested += _shareHandler;
#if WINDOWS_PHONE_APP
                    _shareManager.ShowShareUI();
#else
                    DataTransferManager.ShowShareUI();
#endif
                    StatusText.Text = "已创建分享草稿 " + draft.ShareRef + "，系统分享面板已打开；不会自动发布。";
                }
                catch (Exception shareError)
                {
                    StatusText.Text = "分享草稿 " + draft.ShareRef + " 已创建，但系统分享面板打开失败：" + shareError.Message;
                }
                if (!string.IsNullOrWhiteSpace(draft.Warning)) StatusText.Text += Environment.NewLine + draft.Warning;
            }
            catch (OperationCanceledException) { StatusText.Text = "已取消分享，未创建新的分享草稿。"; }
            catch (Exception error) { await ShowErrorAsync("分享失败。", error); }
            finally
            {
                if (ReferenceEquals(_socialCancellation, cancellation)) _socialCancellation = null;
                cancellation.Dispose();
                SetBusy(false);
            }
        }

        private static string DescribeParameters(PresetAdjustmentSettings a)
        {
            if (a == null) return string.Empty;
            return string.Format("曝光 {0:0.##} · 对比 {1:0.##} · 高光 {2:0.##} · 阴影 {3:0.##} · 色温 {4:0.##} · 饱和 {5:0.##} · 锐化 {6:0.##}",
                a.Exposure, a.Contrast, a.Highlights, a.Shadows, a.Temperature, a.Saturation, a.Sharpness);
        }

        private static string SafeFileName(string name)
        {
            var result = new StringBuilder();
            foreach (char c in (name ?? string.Empty).Trim())
            {
                if (c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' || c == '"' ||
                    c == '<' || c == '>' || c == '|' || char.IsControl(c)) result.Append('_');
                else result.Append(c);
            }
            string value = result.ToString().Trim().TrimEnd('.');
            return value.Length == 0 ? "preset" : value;
        }

        private static string FriendlyError(Exception error)
        {
            var format = error as PresetFormatException;
            if (format != null) return format.Field + "：" + format.Message;
            return error == null ? "未知错误。" : error.Message;
        }

        private static Task<bool> ConfirmAsync(string title, string message, string confirmText)
        {
#if WINDOWS_PHONE_APP
            var dialog = new MessageDialog(title + Environment.NewLine + Environment.NewLine + message);
            bool accepted = false;
            dialog.Commands.Add(new UICommand(confirmText, command => accepted = true));
            dialog.Commands.Add(new UICommand("取消"));
            var completion = new TaskCompletionSource<bool>();
            dialog.Completed += (s, args) =>
            {
                completion.TrySetResult(args.Result != UICommandResult.None && accepted);
            };
            dialog.ShowAsync();
            return completion.Task;
#else
            var dialog = new ContentDialog
            {
                Title = title,
                Content = message,
                PrimaryButtonText = confirmText,
                CloseButtonText = "取消"
            };
            return ConfirmDialogAsync(dialog);
#endif
        }

        private static async Task ShowErrorAsync(string context, Exception error)
        {
#if WINDOWS_PHONE_APP
            await new MessageDialog(context + Environment.NewLine + FriendlyError(error)).ShowAsync();
#else
            await new ContentDialog { Title = context, Content = FriendlyError(error), CloseButtonText = "关闭" }.ShowAsync();
#endif
        }

#if !WINDOWS_PHONE_APP
        private static async Task<bool> ConfirmDialogAsync(ContentDialog dialog)
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
#endif

        private void SetBusy(bool value)
        {
            _busy = value;
            PresetList.IsEnabled = !value;
            SaveCurrentButton.IsEnabled = !value;
            ImportButton.IsEnabled = !value;
            FavoriteFilterButton.IsEnabled = !value;
            RefreshButton.IsEnabled = !value;
        }
    }

    public sealed class FavoriteTextConverter : Windows.UI.Xaml.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            return value is bool && (bool)value ? "★" : "☆";
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            return string.Equals(value as string, "★", StringComparison.Ordinal);
        }
    }
}
