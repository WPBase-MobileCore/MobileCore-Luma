using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// UI-independent crash logging shared by the Win10M and WP8.x front ends.
    /// </summary>
    public static class CrashLog
    {
        private static readonly SemaphoreSlim WriteGate = new SemaphoreSlim(1, 1);

        public static async void Write(string tag, Exception ex)
        {
            bool entered = false;
            try
            {
                await WriteGate.WaitAsync();
                entered = true;
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    "crash.log", CreationCollisionOption.OpenIfExists);
                await FileIO.AppendTextAsync(file,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + tag + ": " +
                    (ex != null ? ex.ToString() : "(null)") + "\r\n\r\n");
            }
            catch
            {
                // Crash reporting must never cause a second startup failure.
            }
            finally
            {
                if (entered)
                {
                    WriteGate.Release();
                }
            }
        }
    }
}
