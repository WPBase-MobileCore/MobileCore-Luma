using System;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using LumiaLightroom.Services;
using Windows.System;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace LumiaLightroom.Views
{
    /// <summary>Resolves a server share_ref and displays the validated Luma photo payload.</summary>
    public sealed partial class SharedPhotoPage : UserControl
    {
        private CancellationTokenSource _cancellation;
        private string _fullImageUrl;

        public SharedPhotoPage()
        {
            InitializeComponent();
            Loaded += async (sender, args) => await InitializeAsync();
            Unloaded += (sender, args) => { if (_cancellation != null) _cancellation.Cancel(); };
        }

        private async Task InitializeAsync()
        {
            _cancellation = new CancellationTokenSource();
            var activation = ContentActivation.Take(LumaShareKind.Photo);
            if (activation == null) return;
            if (string.IsNullOrEmpty(activation.ShareRef))
            {
                StatusText.Text = "这是本机照片深链。跨设备打开成品图片需要卡片携带服务端 share_ref。";
                return;
            }
            try
            {
                StatusText.Text = "正在向 MobileCore 解析分享内容…";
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
                var content = await social.ResolveSharedContentAsync(activation.ShareRef, _cancellation.Token);
                if (content == null || content.Kind != LumaShareKind.Photo ||
                    !string.Equals(content.ContentId, activation.ContentId, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(content.ShareRef, activation.ShareRef, StringComparison.Ordinal))
                    throw new InvalidOperationException("服务端返回的照片内容与深链不匹配。");
                TitleText.Text = content.Title;
                DescriptionText.Text = content.Description;
                MetadataText.Text = "分辨率：" + content.Resolution + " · 来源：Luma" +
                    (string.IsNullOrWhiteSpace(content.OptionalPresetName) ? "" : " · 附带预设：" + content.OptionalPresetName);
                if (!string.IsNullOrWhiteSpace(content.PreviewImageUrl))
                    PhotoImage.Source = new BitmapImage(new Uri(content.PreviewImageUrl));
                _fullImageUrl = content.FullImageUrl;
                OpenFullButton.IsEnabled = !string.IsNullOrWhiteSpace(_fullImageUrl);
                StatusText.Text = "已通过服务端 share_ref 完成校验。";
            }
            catch (OperationCanceledException) { StatusText.Text = "已取消解析。"; }
            catch (Exception error) { await ShowErrorAsync(error); }
        }

        private async void OnOpenFullClick(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_fullImageUrl)) return;
            try { await Launcher.LaunchUriAsync(new Uri(_fullImageUrl)); }
            catch (Exception error) { await ShowErrorAsync(error); }
        }

        private static async Task ShowErrorAsync(Exception error)
        {
            await new MessageDialog("照片解析失败：" + (error == null ? "未知错误。" : error.Message)).ShowAsync();
        }
    }
}
