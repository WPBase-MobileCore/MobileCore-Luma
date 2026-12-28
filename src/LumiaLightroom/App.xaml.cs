using System;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Phone.UI.Input;
using Windows.UI;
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
            HardwareButtons.BackPressed += OnBackPressed;

            // App.xaml is parsed before OnLaunched. Keep a broken WP-only XAML
            // resource from terminating the process before the fallback screen
            // can be shown and logged.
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
            e.Handled = true;
            if (Window.Current != null)
            {
                Window.Current.Content = CreateStartupFallback(e.Exception);
                Window.Current.Activate();
            }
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

                // WP8.1 设备在 App 构造阶段访问 LocalSettings/视觉树并不稳定，
                // 延迟到窗口建立后再读取主题，避免激活阶段直接退出。
                try { Services.ThemeManager.Initialize(); }
                catch (Exception ex) { LogCrash("ThemeManager.Initialize", ex); }
                InitializeMobileCoreAsync();

                Frame rootFrame = Window.Current.Content as Frame;
                if (rootFrame == null)
                {
                    rootFrame = new Frame();
                    rootFrame.NavigationFailed += OnNavigationFailed;
                    Window.Current.Content = rootFrame;
                }

                if (rootFrame.Content == null)
                {
                    rootFrame.Navigate(typeof(Views.HomePage), e.Arguments);
                }
                Window.Current.Activate();
                Services.LiveTileService.Refresh();
            }
            catch (Exception ex)
            {
                LogCrash("OnLaunched", ex);
                Window.Current.Content = CreateStartupFallback(ex);
                Window.Current.Activate();
            }
        }

        protected override async void OnActivated(IActivatedEventArgs args)
        {
            base.OnActivated(args);

            if (args == null) return;

            var protocol = args as ProtocolActivatedEventArgs;
            if (protocol != null)
            {
                await HandleProtocolActivationAsync(protocol.Uri);
                return;
            }

            if (args.Kind == ActivationKind.PickFileContinuation)
            {
                var continuation = args as FileOpenPickerContinuationEventArgs;
                if (continuation != null)
                {
                    Views.LibraryPage.ContinueFileOpen(continuation);
                    Views.PresetPage.ContinueFileOpen(continuation);
                }
            }
            else if (args.Kind == ActivationKind.PickSaveFileContinuation)
            {
                var continuation = args as FileSavePickerContinuationEventArgs;
                if (continuation != null)
                {
                    Views.ExportPage.ContinueFileSave(continuation);
                    Views.PresetPage.ContinueFileSave(continuation);
                }
            }
        }

        private async void InitializeMobileCoreAsync()
        {
            try
            {
                var runtime = Services.Wp81MobileCoreRuntime.Current;
                await runtime.EnsureInitializedAsync();
                Views.PresetPage.ShareService = runtime.Social;
            }
            catch (Exception error)
            {
                // Optional online services must never block local editing.
                LogCrash("MobileCore.Initialize", error);
            }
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
                var runtime = Services.Wp81MobileCoreRuntime.Current;
                await runtime.EnsureInitializedAsync();
                Views.PresetPage.ShareService = runtime.Social;
                if (isCallback)
                {
                    if (!runtime.Config.IsEnabled) throw new InvalidOperationException(runtime.Config.DisabledReason);
                    await Services.Wp81MobileCoreRuntime.CompleteCallbackAsync(uri);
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
                Window.Current.Content = rootFrame;
            }
            return rootFrame;
        }

        private void OnBackPressed(object sender, BackPressedEventArgs e)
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
