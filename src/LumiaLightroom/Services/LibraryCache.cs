using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.Models;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Search;
using Windows.UI.Xaml.Media.Imaging;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 进程内图库缓存：冷启动只扫一次相机胶卷/图片库。
    /// 缩略图限流加载，避免 W10M 上同时打爆存储 IO。
    /// </summary>
    public static class LibraryCache
    {
        public static readonly string[] ImageExtensions =
        {
            ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".jxr", ".wdp"
        };

        // 首屏只取最近一批，W10M 上 120 张 + 全量缩略图会卡死启动
        public const int MaxFiles = 48;

        // 同时加载的缩略图数量（手机上 2 更稳）
        private const int MaxConcurrentThumbs = 2;

        private static readonly SemaphoreSlim ThumbGate = new SemaphoreSlim(MaxConcurrentThumbs);

        private static List<Photo> _cameraPhotos;
        private static List<Photo> _allPhotos;
        private static DateTimeOffset _cameraLoadedAt;
        private static DateTimeOffset _allLoadedAt;

        // 缓存有效期：同一次运行内足够；超过 2 分钟再滑回可轻量刷新
        private static readonly TimeSpan SoftTtl = TimeSpan.FromMinutes(2);

        public static IReadOnlyList<Photo> GetCached(bool cameraOnly)
        {
            return cameraOnly ? (IReadOnlyList<Photo>)_cameraPhotos : _allPhotos;
        }

        public static bool HasFreshCache(bool cameraOnly)
        {
            if (cameraOnly)
            {
                return _cameraPhotos != null && (DateTimeOffset.Now - _cameraLoadedAt) < SoftTtl;
            }
            return _allPhotos != null && (DateTimeOffset.Now - _allLoadedAt) < SoftTtl;
        }

        public static async Task<IReadOnlyList<Photo>> LoadAsync(bool cameraOnly, bool forceRefresh = false)
        {
            if (!forceRefresh && HasFreshCache(cameraOnly))
            {
                return GetCached(cameraOnly);
            }

            // 有旧缓存先返回旧的，后台可 force 刷新；这里同步路径直接重载
            List<Photo> list = await LoadFilesAsPhotosAsync(cameraOnly).ConfigureAwait(true);
            if (cameraOnly)
            {
                _cameraPhotos = list;
                _cameraLoadedAt = DateTimeOffset.Now;
            }
            else
            {
                _allPhotos = list;
                _allLoadedAt = DateTimeOffset.Now;
            }
            return list;
        }

        /// <summary>导入/拍照后调用，让下次显示最新。</summary>
        public static void Invalidate()
        {
            _cameraPhotos = null;
            _allPhotos = null;
        }

        private static async Task<List<Photo>> LoadFilesAsPhotosAsync(bool cameraOnly)
        {
            var result = new List<Photo>();
            StorageFolder folder = cameraOnly ? KnownFolders.CameraRoll : KnownFolders.PicturesLibrary;

            var options = new QueryOptions(CommonFileQuery.OrderByDate, ImageExtensions)
            {
                // 相机胶卷通常是平铺目录，Deep 在 W10M 上极慢
                FolderDepth = cameraOnly ? FolderDepth.Shallow : FolderDepth.Deep,
                IndexerOption = IndexerOption.UseIndexerWhenAvailable,
            };

            StorageFileQueryResult query = folder.CreateFileQueryWithOptions(options);
            IReadOnlyList<StorageFile> files = await query.GetFilesAsync(0, MaxFiles);

            foreach (StorageFile file in files)
            {
                if (!cameraOnly && ShouldExcludeFromAll(file)) continue;

                string ext = file.FileType.TrimStart('.').ToUpperInvariant();
                result.Add(new Photo
                {
                    File = file,
                    Title = file.DisplayName,
                    FileName = file.Name,
                    FileType = ext,
                    // 先用 DateCreated，避免每张图都 GetImageProperties 阻塞首屏
                    DateTaken = file.DateCreated,
                });
            }
            return result;
        }

        public static async Task LoadThumbnailAsync(Photo photo)
        {
            if (photo == null || photo.File == null || photo.Thumbnail != null) return;

            await ThumbGate.WaitAsync().ConfigureAwait(true);
            try
            {
                if (photo.Thumbnail != null) return;

                // 更小的缩略图，足够磁贴显示，明显更快
                using (StorageItemThumbnail thumb = await photo.File.GetThumbnailAsync(
                    ThumbnailMode.ListView, 160, ThumbnailOptions.UseCurrentScale | ThumbnailOptions.ReturnOnlyIfCached))
                {
                    // 若索引器没有缓存，再请求生成
                    if (thumb == null)
                    {
                        using (StorageItemThumbnail generated = await photo.File.GetThumbnailAsync(
                            ThumbnailMode.ListView, 160, ThumbnailOptions.UseCurrentScale))
                        {
                            if (generated != null)
                            {
                                var image = new BitmapImage();
                                await image.SetSourceAsync(generated);
                                photo.Thumbnail = image;
                            }
                        }
                    }
                    else
                    {
                        var image = new BitmapImage();
                        await image.SetSourceAsync(thumb);
                        photo.Thumbnail = image;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("LibraryCache.LoadThumbnail: " + ex.Message);
            }
            finally
            {
                ThumbGate.Release();
            }
        }

        /// <summary>后台补拍摄时间（不阻塞首屏）。</summary>
        public static async Task EnrichDateAsync(Photo photo)
        {
            if (photo?.File == null) return;
            try
            {
                ImageProperties props = await photo.File.Properties.GetImagePropertiesAsync();
                if (props.Width > 0)
                {
                    photo.Resolution = props.Width + " × " + props.Height;
                }
                if (props.DateTaken != default(DateTimeOffset) && props.DateTaken.Year > 1970)
                {
                    photo.DateTaken = props.DateTaken;
                }
            }
            catch { /* ignore */ }
        }

        private static readonly string[] ExcludeNameHints =
        {
            "screenshot", "screen shot", "screenclip", "screen clip",
            "截图", "屏幕截图", "截屏",
            "saved picture", "saved pictures", "保存的图片",
            "download", "downloads", "下载",
            "whatsapp", "telegram", "wechat", "微信"
        };

        private static readonly string[] ExcludePathHints =
        {
            "screenshots", "screen shots", "截图", "屏幕截图",
            "saved pictures", "保存的图片",
            "downloads", "download", "下载"
        };

        public static bool ShouldExcludeFromAll(StorageFile file)
        {
            if (file == null) return true;
            string name = (file.Name ?? string.Empty).ToLowerInvariant();
            string path = (file.Path ?? string.Empty).ToLowerInvariant();
            foreach (string hint in ExcludeNameHints)
            {
                if (name.Contains(hint)) return true;
            }
            foreach (string hint in ExcludePathHints)
            {
                if (path.Contains(hint)) return true;
            }
            return false;
        }
    }
}
