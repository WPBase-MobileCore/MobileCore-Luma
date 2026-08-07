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

namespace LumiaLightroom
{
    /// <summary>
    /// 提供应用程序特定行为，以补充默认的应用程序类。
    /// 导航模式：图库（首页）→ 编辑器，系统返回键回退。
    /// </summary>
    sealed partial class App : Application
    {
        public App()
        {
            InitializeComponent();
            UnhandledException += OnUnhandledException;
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException +=
                (s, e) => LogCrash("UnobservedTask", e.Exception);
            Suspending += OnSuspending;
        }

        /// <summary>崩溃写入 LocalState\crash.log，可经设备门户文件 API 取回。</summary>
        public static void LogCrash(string tag, Exception ex)
        {
            try
            {
                string path = System.IO.Path.Combine(
                    Windows.Storage.ApplicationData.Current.LocalFolder.Path, "crash.log");
                System.IO.File.AppendAllText(path,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + tag + ": " +
                    (ex != null ? ex.ToString() : "(null)") + "\r\n\r\n");
            }
            catch { }
        }

        private void OnUnhandledException(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            LogCrash("UnhandledException [" + e.Message + "]", e.Exception);
            System.Diagnostics.Debug.WriteLine(">>>>> LUMIALIGHTROOM UNHANDLED >>>>>");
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
                Text = "Lumia Lightroom\n启动失败，错误已记录到 crash.log。\n" +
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
