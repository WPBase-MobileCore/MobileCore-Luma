using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using LumiaLightroom.MobileCore;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using MegaApp.Sdk.Uwp;
using Windows.Storage.Streams;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace LumiaLightroom.Views
{
    /// <summary>WP8.1 Social draft flow: re-render, preview, explicit confirmation, then one share_ref.</summary>
    public sealed partial class Wp81SharePage : UserControl
    {
        private readonly Wp81MobileCoreRuntime _runtime = Wp81MobileCoreRuntime.Current;
        private readonly List<PresetDocument> _presets = new List<PresetDocument>();
        private CancellationTokenSource _cancellation;
        private LumaRenderedPhoto _renderedPhoto;
        private LumaPreparedShare _preview;
        private DataTransferManager _shareManager;
        private TypedEventHandler<DataTransferManager, DataRequestedEventArgs> _shareHandler;
        private bool _busy;

        public Wp81SharePage()
        {
            InitializeComponent();
            Loaded += async (sender, args) => await InitializeAsync();
            Unloaded += (sender, args) =>
            {
                if (_cancellation != null) _cancellation.Cancel();
                if (_shareManager != null && _shareHandler != null)
                    _shareManager.DataRequested -= _shareHandler;
            };
            TitleBox.TextChanged += OnInputChanged;
            DescriptionBox.TextChanged += OnInputChanged;
            PresetBox.SelectionChanged += OnInputChanged;
        }

        private async Task InitializeAsync()
        {
            _cancellation = new CancellationTokenSource();
            SetBusy(true);
            try
            {
                await _runtime.EnsureInitializedAsync();
                if (!_runtime.Config.IsEnabled)
                {
                    StatusText.Text = _runtime.Config.DisabledReason;
                    return;
                }
                StatusText.Text = "先渲染当前编辑成品并预览；只有确认后才会创建 Social 草稿。";
                _presets.Clear();
                _presets.AddRange(await PresetStore.Current.LoadAllAsync());
                foreach (var preset in _presets)
                    PresetBox.Items.Add(new ComboBoxItem { Content = preset.Name, Tag = preset });
                try
                {
                    var account = await _runtime.Account.RestoreAsync(_cancellation.Token);
                    StatusText.Text = account.IsSignedIn
                        ? "已登录：" + (string.IsNullOrWhiteSpace(account.DisplayName) ? account.UserName : account.DisplayName)
                        : "未登录；请先在 MobileCore 账户页登录。";
                }
                catch (InvalidOperationException) { /* Local editing remains available. */ }
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private async void OnRenderClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                _renderedPhoto = await SharePhotoRenderer.RenderCurrentAsync();
                using (var stream = new InMemoryRandomAccessStream())
                {
                    using (var writer = new DataWriter(stream))
                    {
                        writer.WriteBytes(_renderedPhoto.Bytes);
                        await writer.StoreAsync();
                    }
                    stream.Seek(0);
                    var bitmap = new BitmapImage();
                    bitmap.SetSource(stream);
                    PhotoImage.Source = bitmap;
                }
                StatusText.Text = string.Format("已生成无 EXIF/GPS 的 {0}×{1} JPEG。", _renderedPhoto.Width, _renderedPhoto.Height);
                InvalidatePreview();
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private async void OnPreviewClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            UploadProgress.Visibility = Visibility.Visible;
            try
            {
                if (_renderedPhoto == null) _renderedPhoto = await SharePhotoRenderer.RenderCurrentAsync();
                var preset = PresetBox.SelectedItem as ComboBoxItem;
                var selectedPreset = preset == null ? null : preset.Tag as PresetDocument;
                var content = new LumaShareContent
                {
                    Kind = LumaShareKind.Photo,
                    ContentId = Guid.NewGuid().ToString("D"),
                    Title = string.IsNullOrWhiteSpace(TitleBox.Text) ? "Luma 照片" : TitleBox.Text.Trim(),
                    Description = DescriptionBox.Text ?? string.Empty,
                    Message = string.Empty,
                    DetailsJson = string.Empty,
                    Resolution = _renderedPhoto.Width + " × " + _renderedPhoto.Height,
                    OptionalPresetName = selectedPreset == null ? null : selectedPreset.Name,
                    PhotoSource = _renderedPhoto.ToMediaSource()
                };
                var progress = new Progress<int>(value => UploadProgress.Value = value);
                _preview = await _runtime.Social.PrepareAsync(content, progress, _cancellation.Token);
                string deepLink;
                LumaSharePolicy.TryBuildDeepLink(content.Kind, content.ContentId, out deepLink);
                PreviewText.Text = "标题：" + content.Title + Environment.NewLine +
                    "说明：" + content.Description + Environment.NewLine +
                    "分辨率：" + content.Resolution + Environment.NewLine +
                    "卡片：" + _preview.CardTypeId + " · 模板 " + _preview.TemplateVersion +
                    " · 哈希 " + _preview.TemplateHash + Environment.NewLine +
                    "打开链接：" + deepLink;
                PreviewPanel.Visibility = Visibility.Visible;
                StatusText.Text = "预览已生成，尚未创建分享。请核对后点击“确认创建 Social 草稿”。";
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { UploadProgress.Visibility = Visibility.Collapsed; SetBusy(false); }
        }

        private async void OnConfirmClick(object sender, RoutedEventArgs e)
        {
            if (_busy || _preview == null) return;
            var dialog = new MessageDialog("确认创建 Social 分享草稿？只生成 share_ref，不会自动发布。", "确认分享预览");
            bool confirmed = false;
            dialog.Commands.Add(new UICommand("确认创建", command => confirmed = true));
            dialog.Commands.Add(new UICommand("取消"));
            await dialog.ShowAsync();
            if (!confirmed) return;
            SetBusy(true);
            try
            {
                var draft = await _runtime.Social.CreateConfirmedDraftAsync(_preview, true, _cancellation.Token);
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
                    DataTransferManager.ShowShareUI();
                    StatusText.Text = "已创建 Social 分享草稿 " + draft.ShareRef + "，系统分享面板已打开；不会自动发布。";
                }
                catch (Exception shareError)
                {
                    StatusText.Text = "分享草稿 " + draft.ShareRef + " 已创建，但系统分享面板打开失败：" + shareError.Message;
                }
                _preview = null;
                PreviewPanel.Visibility = Visibility.Collapsed;
                if (!string.IsNullOrWhiteSpace(draft.Warning)) StatusText.Text += Environment.NewLine + draft.Warning;
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private void OnInputChanged(object sender, RoutedEventArgs e) { InvalidatePreview(); }
        private void InvalidatePreview()
        {
            _preview = null;
            PreviewPanel.Visibility = Visibility.Collapsed;
        }
        private void SetBusy(bool value)
        {
            _busy = value;
            RenderButton.IsEnabled = PreviewButton.IsEnabled = ConfirmButton.IsEnabled =
                TitleBox.IsEnabled = DescriptionBox.IsEnabled = PresetBox.IsEnabled = !value;
        }
        private static async Task ShowErrorAsync(Exception error)
        {
            await new MessageDialog("分享失败：" + (error == null ? "未知错误。" : error.Message)).ShowAsync();
        }
    }
}
