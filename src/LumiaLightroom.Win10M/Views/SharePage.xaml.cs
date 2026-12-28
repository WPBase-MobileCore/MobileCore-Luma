using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using LumiaLightroom.MobileCore;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using MegaApp.Sdk.Uwp;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace LumiaLightroom.Views
{
    public sealed partial class SharePage : UserControl
    {
        private readonly MobileCoreRuntime _runtime = MobileCoreRuntime.Current;
        private readonly List<PresetDocument> _presets = new List<PresetDocument>();
        private CancellationTokenSource _cancellation;
        private LumaRenderedPhoto _renderedPhoto;
        private string _photoContentId;
        private string _author = "本地预设";
        private LumaPreparedShare _preview;
        private DataTransferManager _shareManager;
        private TypedEventHandler<DataTransferManager, DataRequestedEventArgs> _shareHandler;
        private bool _busy;
        private bool _loadingPresets;
        private bool _initializing = true;

        public SharePage()
        {
            InitializeComponent();
            KindBox.SelectedIndex = 0;
            _initializing = false;
            Loaded += async (sender, args) => await InitializeAsync();
            Unloaded += (sender, args) =>
            {
                if (_cancellation != null) _cancellation.Cancel();
                if (_shareManager != null && _shareHandler != null)
                    _shareManager.DataRequested -= _shareHandler;
            };
        }

        private async Task InitializeAsync()
        {
            var lifetime = _cancellation = new CancellationTokenSource();
            ShareAuthorization.Visibility = FormPanel.Visibility = Visibility.Collapsed;
            InvalidatePreview();
            SetBusy(true);
            try
            {
                await _runtime.EnsureInitializedAsync();
                lifetime.Token.ThrowIfCancellationRequested();
                if (!_runtime.Config.IsEnabled)
                {
                    StatusText.Text = _runtime.Config.DisabledReason;
                    return;
                }
                var account = await _runtime.Account.RestoreAsync(lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                if (!account.IsSignedIn)
                {
                    StatusText.Text = "请先在「账户」中登录 MobileCore，再返回这里分享。";
                    return;
                }
                if (!account.CanShare)
                {
                    StatusText.Text = "分享需要单独授权。若平台仍在审核分享权限，请在通过后重试。";
                    ShareAuthorization.Visibility = Visibility.Visible;
                    return;
                }
                _author = string.IsNullOrWhiteSpace(account.DisplayName) ? account.UserName : account.DisplayName;
                await LoadPresetsAsync();
                lifetime.Token.ThrowIfCancellationRequested();
                AuthorText.Text = "作者：" + _author;
                StatusText.Text = "选择内容并生成预览。确认后才会创建分享草稿。";
                FormPanel.Visibility = Visibility.Visible;
            }
            catch (Exception error) { ShowError(error); }
            finally { if (!lifetime.IsCancellationRequested) SetBusy(false); }
        }

        private async void OnAuthorizeClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                await _runtime.Account.LaunchShareAuthorizationAsync(_cancellation.Token);
                StatusText.Text = "请在浏览器完成授权，再回到「分享到 Social」。";
            }
            catch (Exception error) { ShowError(error); }
            finally { SetBusy(false); }
        }

        private async Task LoadPresetsAsync()
        {
            _loadingPresets = true;
            try
            {
                _presets.Clear();
                _presets.AddRange(await PresetStore.Current.LoadAllAsync());
                PresetBox.Items.Clear();
                PhotoPresetBox.Items.Clear();
                foreach (var preset in _presets)
                {
                    PresetBox.Items.Add(new ComboBoxItem { Content = preset.Name, Tag = preset });
                    PhotoPresetBox.Items.Add(new ComboBoxItem { Content = preset.Name, Tag = preset });
                }
            }
            finally { _loadingPresets = false; }
        }

        private async void OnChoosePhotoClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                _renderedPhoto = await SharePhotoRenderer.RenderCurrentAsync();
                if (_renderedPhoto.Bytes == null || _renderedPhoto.Bytes.Length == 0 ||
                    _renderedPhoto.Bytes.Length > 10 * 1024 * 1024)
                    throw new InvalidOperationException("渲染成品为空或超过 10 MiB。");
                using (var stream = new InMemoryRandomAccessStream())
                {
                    await stream.WriteAsync(_renderedPhoto.Bytes.AsBuffer());
                    stream.Seek(0);
                    var bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(stream);
                    PhotoPreviewImage.Source = bitmap;
                }
            }
            catch (Exception error) { ShowError(error); return; }
            finally { SetBusy(false); }
            _photoContentId = Guid.NewGuid().ToString("D");
            PhotoNameText.Text = _renderedPhoto.FileName + " · " + _renderedPhoto.Width + " × " + _renderedPhoto.Height;
            InvalidatePreview();
        }

        private void OnInputChanged(object sender, RoutedEventArgs e)
        {
            if (_initializing || _loadingPresets) return;
            var photo = KindBox.SelectedIndex == 0;
            ChoosePhotoButton.Visibility = photo ? Visibility.Visible : Visibility.Collapsed;
            PhotoNameText.Visibility = photo ? Visibility.Visible : Visibility.Collapsed;
            PhotoPreviewImage.Visibility = photo ? Visibility.Visible : Visibility.Collapsed;
            PresetBox.Visibility = photo ? Visibility.Collapsed : Visibility.Visible;
            PhotoPresetBox.Visibility = photo ? Visibility.Visible : Visibility.Collapsed;
            AuthorText.Visibility = photo ? Visibility.Collapsed : Visibility.Visible;
            InvalidatePreview();
        }

        private async void OnPreviewClick(object sender, RoutedEventArgs e)
        {
            if (_busy || !_runtime.Config.IsEnabled) return;
            SetBusy(true);
            try
            {
                var content = BuildContent();
                var answer = await new ContentDialog
                {
                    Title = "生成预览？",
                    Content = "照片会先上传到 MobileCore Storage。此步骤不会创建分享或发帖。",
                    PrimaryButtonText = "继续", SecondaryButtonText = "取消"
                }.ShowAsync();
                if (answer != ContentDialogResult.Primary) return;
                _cancellation.Token.ThrowIfCancellationRequested();
                InvalidatePreview();
                UploadProgress.Visibility = Visibility.Visible;
                var progress = new Progress<int>(value => UploadProgress.Value = value);
                _preview = await _runtime.Social.PrepareAsync(content, progress, _cancellation.Token);
                _cancellation.Token.ThrowIfCancellationRequested();
                PreviewPanel.Visibility = Visibility.Visible;
                PreviewTitleText.Text = content.Title;
                PreviewDescriptionText.Text = content.Description;
                PreviewMetadataText.Text = "卡片：" + _preview.CardTypeId + " · 模板 " + _preview.TemplateVersion +
                    " · 协议 v2 · 哈希 " + _preview.TemplateHash + Environment.NewLine +
                    "打开深链：" + LumaSharePolicy.CardType(content.Kind).Replace("luma.", "luma://") + "/" + content.ContentId;
                ConfirmBox.IsChecked = false;
                ShareButton.IsEnabled = false;
                StatusText.Text = "预览已生成，尚未创建 share_ref。请核对后确认。";
            }
            catch (Exception error) { InvalidatePreview(); ShowError(error); }
            finally { UploadProgress.Visibility = Visibility.Collapsed; SetBusy(false); }
        }

        private async void OnShareClick(object sender, RoutedEventArgs e)
        {
            if (_busy || _preview == null || ConfirmBox.IsChecked != true) return;
            SetBusy(true);
            try
            {
                var answer = await new ContentDialog
                {
                    Title = "确认创建分享草稿？",
                    Content = "将创建 Social 草稿并打开系统分享面板。由你选择目标，应用不会自动发帖。",
                    PrimaryButtonText = "确认分享", SecondaryButtonText = "取消"
                }.ShowAsync();
                if (answer != ContentDialogResult.Primary || _preview == null || ConfirmBox.IsChecked != true) return;
                _cancellation.Token.ThrowIfCancellationRequested();
                var draft = await _runtime.Social.CreateConfirmedDraftAsync(_preview, true, _cancellation.Token);
                _cancellation.Token.ThrowIfCancellationRequested();
                InvalidatePreview();
                ShareEnvelope envelope;
                if (!ShareEnvelope.TryParse(draft.ShareEnvelopeJson, out envelope))
                {
                    StatusText.Text = "分享草稿 " + draft.ShareRef + " 已创建，但分享 envelope 无效，无法打开系统分享面板。";
                    return;
                }
                try
                {
                    _shareManager = DataTransferManager.GetForCurrentView();
                    if (_shareHandler != null) _shareManager.DataRequested -= _shareHandler;
                    _shareHandler = (s, args) => args.Request.Data = MegaSystemShare.CreatePackage(envelope);
                    _shareManager.DataRequested += _shareHandler;
                    DataTransferManager.ShowShareUI();
                    StatusText.Text = "已创建 Social 草稿 " + draft.ShareRef + "；系统分享面板已打开。没有自动发布。";
                }
                catch (Exception shareError)
                {
                    StatusText.Text = "分享草稿 " + draft.ShareRef + " 已创建，但系统分享面板打开失败：" + shareError.Message;
                }
                if (!string.IsNullOrWhiteSpace(draft.Warning)) StatusText.Text += Environment.NewLine + draft.Warning;
            }
            catch (Exception error) { ShowError(error); }
            finally { SetBusy(false); }
        }

        private LumaShareContent BuildContent()
        {
            if (string.IsNullOrWhiteSpace(TitleBox.Text)) throw new ArgumentException("请填写标题。");
            if (KindBox.SelectedIndex == 0)
            {
                if (_renderedPhoto == null) throw new ArgumentException("请先渲染当前编辑成品；不能直接上传原图。");
                var selectedPhotoPreset = PhotoPresetBox.SelectedItem as ComboBoxItem;
                var optionalPreset = selectedPhotoPreset == null ? null : selectedPhotoPreset.Tag as PresetDocument;
                return new LumaShareContent { Kind = LumaShareKind.Photo, ContentId = _photoContentId,
                    Title = TitleBox.Text.Trim(), Description = DescriptionBox.Text.Trim(),
                    Message = MessageBox.Text.Trim(), PhotoSource = _renderedPhoto.ToMediaSource(),
                    Resolution = _renderedPhoto.Width + " × " + _renderedPhoto.Height,
                    OptionalPresetName = optionalPreset == null ? null : optionalPreset.Name,
                    DetailsJson = optionalPreset == null ? "" : PresetCodec.Serialize(optionalPreset) };
            }
            var selected = PresetBox.SelectedItem as ComboBoxItem;
            var preset = selected == null ? null : selected.Tag as PresetDocument;
            if (preset == null) throw new ArgumentException("请选择本地预设。");
            return new LumaShareContent { Kind = LumaShareKind.Preset, ContentId = preset.Id,
                Title = TitleBox.Text.Trim(), Description = DescriptionBox.Text.Trim(),
                Message = MessageBox.Text.Trim(), DetailsJson = PresetCodec.Serialize(preset), Author = _author,
                ParameterSummary = ParameterSummary(preset) };
        }

        private static string ParameterSummary(PresetDocument preset)
        {
            var a = preset.Adjustments;
            return string.Format(CultureInfo.InvariantCulture,
                "曝光 {0:0.##} · 对比 {1:0.##} · 高光 {2:0.##} · 阴影 {3:0.##} · 色温 {4:0.##} · 饱和 {5:0.##} · 锐化 {6:0.##}",
                a.Exposure, a.Contrast, a.Highlights, a.Shadows, a.Temperature, a.Saturation, a.Sharpness);
        }
        private void InvalidatePreview()
        {
            _preview = null;
            PreviewPanel.Visibility = Visibility.Collapsed;
            ConfirmBox.IsChecked = false;
            ShareButton.IsEnabled = false;
        }
        private void OnConfirmationChanged(object sender, RoutedEventArgs e)
        {
            if (!_initializing) UpdateConfirmation();
        }

        private void UpdateConfirmation()
        {
            ShareButton.IsEnabled = !_busy && _preview != null && ConfirmBox.IsChecked == true;
        }

        private void SetBusy(bool value)
        {
            _busy = value;
            ShareAuthorization.IsEnabled = PreviewButton.IsEnabled = ChoosePhotoButton.IsEnabled = KindBox.IsEnabled =
                PresetBox.IsEnabled = PhotoPresetBox.IsEnabled = TitleBox.IsEnabled =
                DescriptionBox.IsEnabled = MessageBox.IsEnabled = ConfirmBox.IsEnabled = !value;
            UpdateConfirmation();
        }

        private void ShowError(Exception error)
        {
            if (error is OperationCanceledException) return;
            StatusText.Text = error is ArgumentException ? error.Message : "操作失败，请检查登录状态和网络后重试。";
        }
    }
}
