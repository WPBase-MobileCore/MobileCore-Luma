using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using LumiaLightroom.Services;
using MegaApp.Sdk.Uwp;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace LumiaLightroom.Views
{
    public sealed partial class AccountPage : UserControl
    {
        internal Uri SignInCallback { private get; set; }
        private MobileCoreRuntime _runtime;
        private CancellationTokenSource _lifetime;
        private bool _busy;

        public AccountPage()
        {
            InitializeComponent();
            AccountPageBox.SelectedIndex = 0;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs args)
        {
            if (_lifetime != null) return;
            _lifetime = new CancellationTokenSource();
            var callback = SignInCallback;
            SignInCallback = null;
            await RunAsync(callback == null ? "读取账户配置" : "完成登录", async token =>
            {
                _runtime = MobileCoreRuntime.Current;
                await _runtime.EnsureInitializedAsync();
                token.ThrowIfCancellationRequested();
                ServicesPanel.Visibility = Visibility.Visible;
                if (!_runtime.Account.IsEnabled)
                {
                    IdentityText.Text = _runtime.Account.DisabledReason;
                    OnlinePanel.Visibility = Visibility.Collapsed;
                    return;
                }

                OnlinePanel.Visibility = Visibility.Visible;
                IdentityText.Text = "登录可查看账户资料。已有授权可直接刷新登录状态。";
                if (callback != null)
                {
                    var result = await _runtime.Account.CompleteCallbackAsync(callback, token);
                    token.ThrowIfCancellationRequested();
                    ShowIdentity(result);
                }
            });
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            var lifetime = _lifetime;
            _lifetime = null;
            _busy = false;
            if (lifetime == null) return;
            try { lifetime.Cancel(); }
            catch (AggregateException) { }
            finally { lifetime.Dispose(); }
        }

        private async Task RunAsync(string action, Func<CancellationToken, Task> operation)
        {
            if (_busy || _lifetime == null) return;
            var token = _lifetime.Token;
            try
            {
                SetBusy(true);
                StatusText.Text = "";
                await operation(token);
            }
            catch (OperationCanceledException)
            {
                if (!token.IsCancellationRequested) StatusText.Text = action + "已取消。";
            }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) return;
                App.LogCrash("Account." + action, new Exception(error.GetType().Name + " " + error.HResult));
                if (_runtime == null || _runtime.Account == null)
                    IdentityText.Text = "账户暂不可用。请重新进入账户页，本地编辑仍可使用。";
                StatusText.Text = action + "失败，请稍后重试。";
            }
            finally
            {
                if (!token.IsCancellationRequested) SetBusy(false);
            }
        }

        private void SetBusy(bool value)
        {
            _busy = value;
            OnlinePanel.IsHitTestVisible = ServicesPanel.IsHitTestVisible = !value;
            Progress.IsIndeterminate = value;
            Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowIdentity(LumaAccountSnapshot account)
        {
            bool signedIn = account != null && account.IsSignedIn;
            IdentityText.Text = signedIn ? "已登录 · " +
                (string.IsNullOrWhiteSpace(account.DisplayName) ? account.UserName : account.DisplayName) : "尚未登录";
            if (signedIn) StatusText.Text = account.CanShare ? "已获得分享授权。" : "需要分享时，可在「分享到 Social」中单独授权。";
            SignInButton.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
            SignOutButton.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void OnSignInClick(object sender, RoutedEventArgs e)
        {
            await RunAsync("启动登录", async token =>
            {
                await _runtime.Account.LaunchSignInAsync(token);
                token.ThrowIfCancellationRequested();
                StatusText.Text = "请在浏览器完成授权，然后返回 Luma。";
            });
        }

        private async void OnRestoreClick(object sender, RoutedEventArgs e)
        {
            await RunAsync("刷新登录状态", async token =>
            {
                var account = await _runtime.Account.RestoreAsync(token);
                token.ThrowIfCancellationRequested();
                ShowIdentity(account);
            });
        }

        private async void OnSignOutClick(object sender, RoutedEventArgs e)
        {
            await RunAsync("退出登录", async token =>
            {
                var answer = await new ContentDialog
                {
                    Title = "退出 MobileCore？",
                    Content = "将撤销 Luma 的授权并清除本机登录令牌。",
                    PrimaryButtonText = "退出", SecondaryButtonText = "取消"
                }.ShowAsync();
                if (answer != ContentDialogResult.Primary) return;
                token.ThrowIfCancellationRequested();
                await _runtime.Account.SignOutAsync(token);
                token.ThrowIfCancellationRequested();
                ShowIdentity(null);
            });
        }

        private async void OnAccountCenterClick(object sender, RoutedEventArgs e)
        {
            await RunAsync("打开账户中心", async token =>
            {
                var item = AccountPageBox.SelectedItem as ComboBoxItem;
                var result = await _runtime.Account.OpenAccountCenterAsync(item?.Tag as string, token);
                token.ThrowIfCancellationRequested();
                WebStatus.Text = result;
            });
        }

        private async void OnDiscoverClick(object sender, RoutedEventArgs e)
        {
            await RunAsync("刷新服务目录", async token =>
            {
                var changed = await _runtime.Account.RefreshServicesAsync(token);
                token.ThrowIfCancellationRequested();
                ServicesText.Text = string.Join(Environment.NewLine,
                    Enum.GetValues(typeof(MobileService)).Cast<MobileService>()
                        .Select(service => service + "  " + ServiceDirectory.Current.Origin(service)));
                UpdateText.Text = changed ? "服务目录已刷新，下次启动生效。" : "继续使用当前服务目录。";
            });
        }

        private async void OnUpdateClick(object sender, RoutedEventArgs e)
        {
            await RunAsync("检查更新", async token =>
            {
                var update = await _runtime.Updates.CheckAsync(token);
                token.ThrowIfCancellationRequested();
                UpdateText.Text = (update.UpdateAvailable ? "发现新版 " + update.Version + "。" : "") + update.Notes;
            });
        }
    }
}
