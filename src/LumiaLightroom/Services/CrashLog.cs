using System;
using Windows.Storage;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// UI-independent crash logging shared by the Win10M and WP8.x front ends.
    /// </summary>
    public static class CrashLog
    {
        public static async void Write(string tag, Exception ex)
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    "crash.log", CreationCollisionOption.OpenIfExists);
                string old = await FileIO.ReadTextAsync(file);
                await FileIO.WriteTextAsync(file,
                    old + "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + tag + ": " +
                    (ex != null ? ex.ToString() : "(null)") + "\r\n\r\n");
            }
            catch { }
        }
    }
}
