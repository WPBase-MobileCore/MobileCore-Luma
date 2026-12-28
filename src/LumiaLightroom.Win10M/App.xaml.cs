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
using LumiaLightroom.MobileCore;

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

                Frame rootFrame = EnsureRootFrame();
                if (e.PrelaunchActivated == false)
                {
                    if (rootFrame.Content == null)
                    {
                        rootFrame.Navigate(typeof(Views.HomePage), e.Arguments);
                    }
                    Window.Current.Activate();
                    Services.LiveTileService.Refresh();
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
            UpdateBackButton(sender as Frame);
        }

        internal static void UpdateBackButton(Frame frame)
        {
            if (frame == null) return;
            var home = frame.Content as Views.HomePage;
            try
            {
                SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility =
                    frame.CanGoBack || (home != null && home.CanGoBack)
                    ? AppViewBackButtonVisibility.Visible : AppViewBackButtonVisibility.Collapsed;
            }
            catch (Exception ex) { LogCrash("BackButtonVisibility", ex); }
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            base.OnActivated(args);
            var protocol = args as ProtocolActivatedEventArgs;
            if (protocol != null)
            {
                HandleProtocolActivation(protocol.Uri);
                return;
            }
        }

        private void HandleProtocolActivation(Uri uri)
        {
            try
            {
                if (_startupException != null) throw _startupException;
                string requestedSection;
                bool isCallback;
                if (!LumaSharePolicy.TryGetActivationRoute(uri, out requestedSection, out isCallback)) return;

                var root = EnsureRootFrame();
                var home = root.Content as Views.HomePage;
                if (home == null)
                {
                    if (root.CanGoBack && root.BackStack[root.BackStack.Count - 1].SourcePageType == typeof(Views.HomePage))
                        root.GoBack();
                    else
                        root.Navigate(typeof(Views.HomePage), "library");
                    home = root.Content as Views.HomePage;
                }
                Window.Current.Activate();
                if (home == null) return;
                if (isCallback)
                {
                    home.CompleteSignIn(uri);
                    return;
                }

                LumaShareKind kind;
                string contentId, shareRef;
                if (LumaSharePolicy.TryParseContentDeepLink(uri, out kind, out contentId, out shareRef))
                    home.ActivateSection(new LumaContentActivation
                    {
                        Kind = kind, ContentId = contentId, ShareRef = shareRef
                    });
            }
            catch (Exception error)
            {
                // Never write the callback URI, code or state to the crash log.
                LogCrash("ProtocolActivation", new Exception(error.GetType().Name + " " + error.HResult));
                if (Window.Current.Content == null)
                    Window.Current.Content = CreateStartupFallback(new Exception("无法打开链接。"));
                Window.Current.Activate();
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
                try { SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested; }
                catch (Exception ex) { LogCrash("BackRequested", ex); }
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
            Exception error = e.Exception ?? new Exception("Failed to load page " + e.SourcePageType);
            LogCrash("NavigationFailed", error);
            Frame frame = sender as Frame;
            if (frame != null)
            {
                frame.Content = CreateStartupFallback(error);
                e.Handled = true;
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
