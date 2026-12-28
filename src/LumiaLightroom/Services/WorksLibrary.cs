using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using LumiaLightroom.Models;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 本机「作品」库：导出成功的成片副本保存在 LocalFolder\Works，
    /// 主页右侧作品页读取并展示。
    /// </summary>
    public sealed class WorksLibrary
    {
        public static WorksLibrary Current { get; } = new WorksLibrary();

        public const string FolderName = "Works";

        public ObservableCollection<Photo> Works { get; } = new ObservableCollection<Photo>();

        public event EventHandler Changed;

        private int _reloadGeneration;
        private bool _reloading;

        private WorksLibrary() { }

        internal static async Task<IReadOnlyList<StorageFile>> GetFilesAsync()
        {
            var folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                FolderName, CreationCollisionOption.OpenIfExists);
            return await folder.GetFilesAsync();
        }

        internal static bool IsImage(StorageFile file)
        {
            switch ((file.FileType ?? "").ToUpperInvariant())
            {
                case ".JPG":
                case ".JPEG":
                case ".PNG":
                case ".TIF":
                case ".TIFF":
                    return true;
                default:
                    return false;
            }
        }

        public async Task ReloadAsync()
        {
            // 避免切换作品 tab / 导出后并发 Reload 互相 Clear 导致 GridView 闪退
            if (_reloading) return;
            _reloading = true;
            int gen = ++_reloadGeneration;

            try
            {
                IReadOnlyList<StorageFile> files = await GetFilesAsync();
                if (gen != _reloadGeneration) return;

                var list = new List<Photo>();
                foreach (StorageFile file in files)
                {
                    if (!IsImage(file)) continue;
                    string ext = file.FileType.TrimStart('.').ToUpperInvariant();
                    list.Add(new Photo
                    {
                        File = file,
                        Title = file.DisplayName,
                        FileName = file.Name,
                        FileType = ext == "JPEG" ? "JPG" : ext,
                        DateTaken = file.DateCreated,
                    });
                }

                // 最新在前
                list.Sort((a, b) => b.DateTaken.CompareTo(a.DateTaken));

                // 先组好再替换，缩短 UI 集合处于中间态的时间
                Works.Clear();
                foreach (Photo p in list)
                {
                    Works.Add(p);
                    LoadDetailsAsync(p);
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("WorksLibrary.ReloadAsync", ex);
                System.Diagnostics.Debug.WriteLine("WorksLibrary.ReloadAsync: " + ex);
            }
            finally
            {
                _reloading = false;
            }

            if (gen == _reloadGeneration)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>把刚导出的文件复制进作品库，并刷新列表。</summary>
        public async Task<StorageFile> AddFromExportAsync(StorageFile exportedFile)
        {
            if (exportedFile == null) return null;
            try
            {
                StorageFolder root = ApplicationData.Current.LocalFolder;
                StorageFolder folder = await root.CreateFolderAsync(FolderName, CreationCollisionOption.OpenIfExists);

                string baseName = System.IO.Path.GetFileNameWithoutExtension(exportedFile.Name);
                string ext = exportedFile.FileType;
                if (string.IsNullOrEmpty(ext)) ext = ".jpg";
                if (!ext.StartsWith(".", StringComparison.Ordinal)) ext = "." + ext;
                ext = ext.ToLowerInvariant();
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string desired = baseName + "_" + stamp + ext;

                StorageFile copy = await exportedFile.CopyAsync(folder, desired, NameCollisionOption.GenerateUniqueName);
                if (copy == null) return null;

                LiveTileService.Refresh();

                // 插到列表头部
                var photo = new Photo
                {
                    File = copy,
                    Title = copy.DisplayName,
                    FileName = copy.Name,
                    FileType = (copy.FileType ?? ".JPG").TrimStart('.').ToUpperInvariant(),
                    DateTaken = copy.DateCreated,
                };
                Works.Insert(0, photo);
                LoadDetailsAsync(photo);
                Changed?.Invoke(this, EventArgs.Empty);
                return copy;
            }
            catch (Exception ex)
            {
                CrashLog.Write("WorksLibrary.AddFromExportAsync", ex);
                System.Diagnostics.Debug.WriteLine("WorksLibrary.AddFromExportAsync: " + ex);
                return null;
            }
        }

        public async Task DeleteAsync(Photo photo)
        {
            if (photo?.File == null) return;
            try
            {
                await photo.File.DeleteAsync();
                LiveTileService.Refresh();
            }
            catch (Exception ex)
            {
                CrashLog.Write("WorksLibrary.DeleteAsync", ex);
                System.Diagnostics.Debug.WriteLine("WorksLibrary.DeleteAsync: " + ex);
            }
            Works.Remove(photo);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private static async void LoadDetailsAsync(Photo photo)
        {
            try
            {
                if (photo?.File == null) return;
                using (StorageItemThumbnail thumb = await photo.File.GetThumbnailAsync(
                    ThumbnailMode.PicturesView, 240, ThumbnailOptions.UseCurrentScale))
                {
                    if (thumb != null)
                    {
                        var image = new BitmapImage();
                        await image.SetSourceAsync(thumb);
                        photo.Thumbnail = image;
                    }
                }
                ImageProperties props = await photo.File.Properties.GetImagePropertiesAsync();
                if (props.Width > 0)
                {
                    photo.Resolution = props.Width + " × " + props.Height;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("WorksLibrary.LoadDetails: " + ex);
            }
        }
    }
}
