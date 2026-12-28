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
        private static int _revision;

        internal static bool Enabled
        {
            get
            {
                try { return ApplicationData.Current.LocalSettings.Values[Setting] as bool? ?? true; }
                catch (Exception) { return false; }
            }
            set
            {
                try { ApplicationData.Current.LocalSettings.Values[Setting] = value; }
                catch (Exception ex) { CrashLog.Write("LiveTile.Settings", ex); }
                Refresh();
            }
        }

        // Called on the UI thread. A later export or switch change supersedes an in-flight read.
        internal static async void Refresh()
        {
            int revision = ++_revision;
            try
            {
                var updater = TileUpdateManager.CreateTileUpdaterForApplication();
                if (!Enabled)
                {
                    updater.Clear();
                    return;
                }
                if (updater.Setting != NotificationSetting.Enabled) return;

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
                Publish(updater, title, detail);
            }
            catch (Exception ex)
            {
                // Unsupported or blocked notifications must not interrupt startup or saving.
                System.Diagnostics.Debug.WriteLine("LiveTile.Refresh: " + ex.HResult);
            }
        }

        private static void Publish(TileUpdater updater, string title, string detail)
        {
            // Only fixed labels, numbers and dates enter the payload. Never include filenames or photos.
#if WINDOWS_PHONE_APP
            string text = "<text id='1'>" + title + "</text><text id='2'>" + detail + "</text>";
            var tile = new XmlDocument();
            tile.LoadXml("<tile><visual version='3' branding='none'>" +
                "<binding template='TileSquare150x150PeekImageAndText02'>" +
                "<image id='1' src='ms-appx:///Assets/Square150x150Logo.png'/>" + text + "</binding>" +
                "<binding template='TileWide310x150PeekImage01'>" +
                "<image id='1' src='ms-appx:///Assets/Wide310x150Logo.png'/>" + text + "</binding>" +
                "</visual></tile>");
            updater.Update(new TileNotification(tile));
#else
            // Reuse the same two tags so each update replaces the preceding summary.
            var logo = new XmlDocument();
            var works = new XmlDocument();
            string images = "", summary = "";
            foreach (var size in new[] { "Medium", "Wide", "Large" })
            {
                string asset = size == "Medium" ? "Square150x150" :
                               size == "Wide" ? "Wide310x150" : "Square310x310";
                string binding = "<binding template='Tile" + size + "'";
                images += binding + "><image placement='background' hint-overlay='0' " +
                    "src='ms-appx:///Assets/" + asset + "Logo.png'/></binding>";
                summary += binding + " hint-textStacking='center'>" +
                    "<text hint-align='center' hint-style='" + (size == "Medium" ? "subtitle" : "title") +
                    "'>" + title + "</text>" +
                    "<text hint-align='center' hint-style='caption' hint-wrap='true'>" +
                    detail + "</text></binding>";
            }
            logo.LoadXml("<tile><visual branding='none'>" + images + "</visual></tile>");
            works.LoadXml("<tile><visual branding='logo'>" + summary + "</visual></tile>");
            updater.EnableNotificationQueue(true);
            updater.Update(new TileNotification(logo) { Tag = "logo" });
            updater.Update(new TileNotification(works) { Tag = "works" });
#endif
        }
    }
}
