using System;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Notifications;

namespace LumiaLightroom.Services
{
    internal static class LiveTileService
    {
        private const string Setting = "LiveTileEnabled";
        private const string BackgroundSetting = "LiveTileBackground";
        private const string Assets = "ms-appx:///Assets/";
        internal enum Background { Transparent, Navy, Blue, Teal, Violet, Coral }
        private static int _revision;

        internal static bool Enabled
        {
            get
            {
                try { return ApplicationData.Current.LocalSettings.Values[Setting] as bool? ?? true; }
                catch (Exception) { return false; }
            }
        }

        internal static Background SelectedBackground
        {
            get
            {
                try
                {
                    var saved = ApplicationData.Current.LocalSettings.Values[BackgroundSetting] as string;
                    Background value;
                    if (Enum.TryParse(saved, out value) && Enum.IsDefined(typeof(Background), value))
                        return value;
                }
                catch (Exception ex) { CrashLog.Write("LiveTile.Background", ex); }
                return Background.Transparent;
            }
        }

        internal static bool SetBackground(Background value)
        {
            return Save(BackgroundSetting, value.ToString());
        }

        internal static bool SetEnabled(bool enabled)
        {
            return Save(Setting, enabled);
        }

        private static bool Save(string key, object value)
        {
            try { ApplicationData.Current.LocalSettings.Values[key] = value; }
            catch (Exception ex)
            {
                CrashLog.Write("LiveTile.Settings", ex);
                return false;
            }
            Refresh(reset: true);
            return true;
        }

        internal static string ImagePath(Background background, string asset)
        {
            string prefix = background == Background.Transparent ? "" : "Tiles/" + background;
            return Assets + prefix + asset + ".png";
        }

        // Called on the UI thread. A later export or switch change supersedes an in-flight read.
        internal static async void Refresh(bool reset = false)
        {
            int revision = ++_revision;
            try
            {
                var updater = TileUpdateManager.CreateTileUpdaterForApplication();
                bool statistics = Enabled;
                var background = SelectedBackground;
                // Changing style must drop both queued faces, even if a gallery read is pending.
                if (reset || !statistics) updater.Clear();
                if (!statistics && background == Background.Transparent) return;
                if (updater.Setting != NotificationSetting.Enabled) return;

                PublishLogo(updater, background, statistics);
                if (!statistics) return;

                // The gallery may not have opened yet. Read only local file metadata.
                int count = 0;
                var latest = DateTimeOffset.MinValue;
                await Task.Run(async () =>
                {
                    foreach (var file in await WorksLibrary.GetFilesAsync())
                    {
                        if (!WorksLibrary.IsImage(file)) continue;
                        count++;
                        if (file.DateCreated > latest) latest = file.DateCreated;
                    }
                });
                if (revision != _revision) return;

                string title = count == 0 ? "开始创作" : count + " 张作品";
                string detail = count == 0 ? "导出第一张作品吧" :
                    "最近导出 " + latest.ToLocalTime().ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
                PublishStatistics(updater, background, title, detail);
            }
            catch (Exception ex)
            {
                // Unsupported or blocked notifications must not interrupt startup or saving.
                System.Diagnostics.Debug.WriteLine("LiveTile.Refresh: " + ex.HResult);
            }
        }

        private static TileNotification Notification(string bindings, string tag)
        {
            var xml = new XmlDocument();
#if WINDOWS_PHONE_APP
            xml.LoadXml("<tile><visual version='3' branding='none'>" + bindings + "</visual></tile>");
#else
            xml.LoadXml("<tile><visual branding='none'>" + bindings + "</visual></tile>");
#endif
            return new TileNotification(xml) { Tag = tag };
        }

        private static void PublishLogo(TileUpdater updater, Background background, bool statistics)
        {
#if WINDOWS_PHONE_APP
            updater.Update(Notification(PhoneBindings(background, null), "logo"));
#else
            updater.EnableNotificationQueue(statistics);
            string bindings = LogoBinding("Small", "Square71x71Logo", background) +
                LogoBinding("Medium", "Square150x150Logo", background) +
                LogoBinding("Wide", "Wide310x150Logo", background) +
                LogoBinding("Large", "Square310x310Logo", background);
            updater.Update(Notification(bindings, "logo"));
#endif
        }

        private static void PublishStatistics(TileUpdater updater, Background background, string title, string detail)
        {
            // Only fixed labels, numbers and dates enter the payload. Never include filenames or photos.
#if WINDOWS_PHONE_APP
            string text = "<text id='1'>" + title + "</text><text id='2'>" + detail + "</text>";
            updater.Update(Notification(PhoneBindings(background, text), "logo"));
#else
            string fill = background == Background.Transparent ? "" : BackgroundImage(background, "Background");
            string summary = LogoBinding("Small", "Square71x71Logo", background);
            foreach (var size in new[] { "Medium", "Wide", "Large" })
            {
                summary += "<binding template='Tile" + size + "' hint-textStacking='center'>" + fill +
                    "<text hint-align='center' hint-style='" + (size == "Medium" ? "subtitle" : "title") +
                    "'>" + title + "</text>" +
                    "<text hint-align='center' hint-style='caption' hint-wrap='true'>" +
                    detail + "</text></binding>";
            }
            updater.Update(Notification(summary, "works"));
#endif
        }

#if WINDOWS_PHONE_APP
        private static string PhoneBindings(Background background, string text)
        {
            string square = text == null ? "Image" : "PeekImageAndText02";
            string wide = text == null ? "Image" : "PeekImage01";
            return "<binding template='TileSquare150x150" + square + "'>" +
                "<image id='1' src='" + ImagePath(background, "Square150x150Logo") + "'/>" + text + "</binding>" +
                "<binding template='TileWide310x150" + wide + "'>" +
                "<image id='1' src='" + ImagePath(background, "Wide310x150Logo") + "'/>" + text + "</binding>";
        }
#else
        private static string BackgroundImage(Background background, string asset)
        {
            return "<image placement='background' hint-overlay='0' src='" + ImagePath(background, asset) + "'/>";
        }

        private static string LogoBinding(string size, string asset, Background background)
        {
            return "<binding template='Tile" + size + "'>" + BackgroundImage(background, asset) + "</binding>";
        }
#endif
    }
}
