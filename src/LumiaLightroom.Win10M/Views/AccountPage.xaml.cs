using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using LumiaLightroom.Services;
using MegaApp.Sdk.Uwp;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace LumiaLightroom.Views
{
    public sealed partial class AccountPage : UserControl
    {
        private readonly MobileCoreRuntime _runtime = MobileCoreRuntime.Current;
        private CancellationTokenSource _cancellation;
        private bool _busy;

        public AccountPage()
        {
            InitializeComponent();
            Loaded += async (sender, args) => await InitializeAsync();
            Unloaded += (sender, args) => { if (_cancellation != null) _cancellation.Cancel(); };
        }

        private async Task InitializeAsync()
        {
            SetBusy(true);
            _cancellation = new CancellationTokenSource();
            try
            {
                await _runtime.EnsureInitializedAsync();
                if (!_runtime.Config.IsEnabled)
                {
                    StatusText.Text = _runtime.Config.DisabledReason;
                    OnlinePanel.Visibility = Visibility.Collapsed;
                    return;
                }
                OnlinePanel.Visibility = Visibility.Visible;
                StatusText.Text = "在线服务已配置。登录与分享只在你主动操作时执行。";
                ShowServices();
                await RestoreAsync();
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private async void OnSignInClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                await _runtime.Account.LaunchSignInAsync(_cancellation.Token);
                IdentityText.Text = "已打开系统浏览器；完成授权后点击“恢复登录状态”。";
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private async void OnRestoreClick(object sender, RoutedEventArgs e) { if (!_busy) await RestoreAsync(); }

        private async Task RestoreAsync()
        {
            SetBusy(true);
            try
            {
                var account = await _runtime.Account.RestoreAsync(_cancellation.Token);
                IdentityText.Text = account.IsSignedIn ?
                    "已登录：" + (string.IsNullOrWhiteSpace(account.DisplayName) ? account.UserName : account.DisplayName) :
                    "未登录。可以登录，也可以直接使用本地编辑与预设。";
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private async void OnSignOutClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var answer = await new ContentDialog { Title = "退出 MobileCore？",
                Content = "将撤销本应用授权并清除设备上的登录令牌。", PrimaryButtonText = "退出",
                SecondaryButtonText = "取消" }.ShowAsync();
            if (answer != ContentDialogResult.Primary) return;
            SetBusy(true);
            try { await _runtime.Account.SignOutAsync(_cancellation.Token); await RestoreAsync(); }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private async void OnAccountCenterClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                var names = new[] { "Overview", "Login", "Register", "Recovery", "Privacy", "Devices" };
                var result = await _runtime.Account.OpenAccountCenterAsync(names[AccountPageBox.SelectedIndex], _cancellation.Token);
                await new MessageDialog(result).ShowAsync();
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private async void OnDiscoverClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                var changed = await _runtime.Account.RefreshServicesAsync(_cancellation.Token);
                ShowServices();
                UpdateText.Text = changed ? "服务目录已刷新，下次启动生效。" : "服务目录未更新；继续使用当前已固定地址。";
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private async void OnUpdateClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                var update = await _runtime.Updates.CheckAsync(_cancellation.Token);
                UpdateText.Text = (update.UpdateAvailable ? "发现新版 " + update.Version + "。" : "") + update.Notes;
            }
            catch (Exception error) { await ShowErrorAsync(error); }
            finally { SetBusy(false); }
        }

        private void ShowServices()
        {
            ServicesText.Text = string.Join(Environment.NewLine,
                Enum.GetValues(typeof(MobileService)).Cast<MobileService>()
                    .Select(service => service + ": " + ServiceDirectory.Current.Origin(service)));
        }
        private void SetBusy(bool value)
        {
            _busy = value;
            SignInButton.IsEnabled = RestoreButton.IsEnabled = SignOutButton.IsEnabled =
                DiscoverButton.IsEnabled = UpdateButton.IsEnabled = !value;
        }
        private static async Task ShowErrorAsync(Exception error)
        {
            await new MessageDialog(error.Message).ShowAsync();
        }
    }
}
