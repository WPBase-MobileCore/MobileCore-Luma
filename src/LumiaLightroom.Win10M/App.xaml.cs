using System;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Popups;

namespace LumiaLightroom
{
    /// <summary>
    /// 提供应用程序特定行为，以补充默认的应用程序类。
    /// 导航模式：图库（首页）→ 编辑器，系统返回键回退。
    /// </summary>
    sealed partial class App : Application
    {
        private Exception _startupException;

        public App()
        {
            UnhandledException += OnUnhandledException;
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException +=
                (s, e) => LogCrash("UnobservedTask", e.Exception);
            Suspending += OnSuspending;

            // Subscribe before parsing App.xaml so resource/activation failures are logged.
            try
            {
                InitializeComponent();
            }
            catch (Exception ex)
            {
                _startupException = ex;
                LogCrash("InitializeComponent", ex);
            }
        }

        /// <summary>崩溃写入 LocalState\crash.log，可经设备门户文件 API 取回。</summary>
        public static void LogCrash(string tag, Exception ex)
        {
            Services.CrashLog.Write(tag, ex);
        }

        private void OnUnhandledException(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            LogCrash("UnhandledException [" + e.Message + "]", e.Exception);
            System.Diagnostics.Debug.WriteLine(">>>>> MOBILECORE LUMA UNHANDLED >>>>>");
            System.Diagnostics.Debug.WriteLine("MESSAGE: " + e.Message);
            System.Diagnostics.Debug.WriteLine("EXCEPTION: " + (e.Exception != null ? e.Exception.ToString() : "(null)"));
            System.Diagnostics.Debug.WriteLine(">>>>> END >>>>>");
            // 不吞掉 Win2D 绘制异常：吞掉后 CanvasDrawingSession 无法正常收尾，
            // 会连续产生 "last drawing session must be disposed"。保留日志并让系统结束异常实例。
            e.Handled = false;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            try
            {
                if (_startupException != null)
                {
                    Window.Current.Content = CreateStartupFallback(_startupException);
                    Window.Current.Activate();
                    return;
                }

                // Theme persistence is optional; a settings failure must not block the home page.
                try { Services.ThemeManager.Initialize(); }
                catch (Exception ex) { LogCrash("ThemeManager.Initialize", ex); }

                Frame rootFrame = Window.Current.Content as Frame;
                if (rootFrame == null)
                {
                    rootFrame = new Frame();
                    rootFrame.NavigationFailed += OnNavigationFailed;
                    rootFrame.Navigated += OnNavigated;
                    SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
                    Window.Current.Content = rootFrame;
                }

                if (e.PrelaunchActivated == false)
                {
                    if (rootFrame.Content == null)
                    {
                        rootFrame.Navigate(typeof(Views.HomePage), e.Arguments);
                    }
                    Window.Current.Activate();
                }
            }
            catch (Exception ex)
            {
                LogCrash("OnLaunched", ex);
                Window.Current.Content = CreateStartupFallback(ex);
                Window.Current.Activate();
            }
        }

        private void OnNavigated(object sender, NavigationEventArgs e)
        {
            Frame frame = sender as Frame;
            if (frame != null)
            {
                SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility =
                    frame.CanGoBack ? AppViewBackButtonVisibility.Visible : AppViewBackButtonVisibility.Collapsed;
            }
        }

        protected override async void OnActivated(IActivatedEventArgs args)
        {
            base.OnActivated(args);
            var protocol = args as ProtocolActivatedEventArgs;
            if (protocol != null)
            {
                await HandleProtocolActivationAsync(protocol.Uri);
                return;
            }
            // UWP preset import/export normally awaits its picker. Keep the same
            // root-callable continuation surface for host/activation integrations.
            var open = args as FileOpenPickerContinuationEventArgs;
            if (open != null) Views.PresetPage.ContinueFileOpen(open);
            var save = args as FileSavePickerContinuationEventArgs;
            if (save != null) Views.PresetPage.ContinueFileSave(save);
        }

        private async System.Threading.Tasks.Task HandleProtocolActivationAsync(Uri uri)
        {
            try
            {
                if (_startupException != null) throw _startupException;
                Frame rootFrame = EnsureRootFrame();
                string requestedSection;
                bool isCallback;
                if (!LumiaLightroom.MobileCore.LumaSharePolicy.TryGetActivationRoute(uri, out requestedSection, out isCallback))
                    throw new InvalidOperationException("不是 Luma 注册的深链接。");
                var runtime = Services.MobileCoreRuntime.Current;
                if (isCallback)
                {
                    await runtime.EnsureInitializedAsync();
                    if (!runtime.Config.IsEnabled) throw new InvalidOperationException(runtime.Config.DisabledReason);
                    await runtime.Account.CompleteCallbackAsync(uri, System.Threading.CancellationToken.None);
                }
                object parameter = requestedSection;
                if (!isCallback)
                {
                    LumiaLightroom.MobileCore.LumaShareKind kind;
                    string contentId;
                    string shareRef;
                    if (!LumiaLightroom.MobileCore.LumaSharePolicy.TryParseContentDeepLink(uri, out kind, out contentId, out shareRef))
                        throw new InvalidOperationException("不是 Luma 注册的内容深链接。");
                    parameter = new LumiaLightroom.MobileCore.LumaContentActivation
                    {
                        Kind = kind, ContentId = contentId, ShareRef = shareRef
                    };
                }
                rootFrame.Navigate(typeof(Views.HomePage), parameter);
                Window.Current.Activate();
            }
            catch (Exception error)
            {
                LogCrash("ProtocolActivation", error);
                try
                {
                    Frame rootFrame = EnsureRootFrame();
                    rootFrame.Navigate(typeof(Views.HomePage), "library");
                    Window.Current.Activate();
                    await new MessageDialog("协议激活失败：" + error.Message).ShowAsync();
                }
                catch (Exception fallbackError)
                {
                    LogCrash("ProtocolActivation.Fallback", fallbackError);
                }
            }
        }

        private Frame EnsureRootFrame()
        {
            Frame rootFrame = Window.Current.Content as Frame;
            if (rootFrame == null)
            {
                rootFrame = new Frame();
                rootFrame.NavigationFailed += OnNavigationFailed;
                rootFrame.Navigated += OnNavigated;
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
                Window.Current.Content = rootFrame;
            }
            return rootFrame;
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Frame frame = Window.Current.Content as Frame;
            if (frame != null)
            {
                Views.EditorPage editor = frame.Content as Views.EditorPage;
                if (editor != null && editor.HandleBackRequested())
                {
                    e.Handled = true;
                    return;
                }

                Views.HomePage home = frame.Content as Views.HomePage;
                if (home != null && home.HandleBackRequested())
                {
                    e.Handled = true;
                    return;
                }

                if (frame.CanGoBack)
                {
                    e.Handled = true;
                    frame.GoBack();
                }
            }
        }

        private void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            Exception error = e.Exception ?? new Exception("Failed to load Page " + e.SourcePageType.FullName);
            LogCrash("NavigationFailed", error);
            Frame frame = sender as Frame;
            if (frame != null)
            {
                frame.Content = CreateStartupFallback(error);
            }
        }

        private static UIElement CreateStartupFallback(Exception error)
        {
            var panel = new Grid
            {
                Background = new SolidColorBrush(Colors.Black),
            };
            panel.Children.Add(new TextBlock
            {
                Text = "MobileCore Luma\n启动失败，错误已记录到 crash.log。\n" +
                       (error != null ? error.Message : "未知错误"),
                Foreground = new SolidColorBrush(Colors.White),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24),
                VerticalAlignment = VerticalAlignment.Center,
            });
            return panel;
        }

        private void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            // 暂无需要持久化的状态；保留挂起钩子供后续使用
            deferral.Complete();
        }
    }
}
