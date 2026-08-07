using System;
using Windows.Storage;
using Windows.UI.Xaml.Media;

namespace LumiaLightroom.Models
{
    /// <summary>
    /// 照片模型：图片库里的真实文件 + 系统缩略图（异步加载后通知刷新）。
    /// </summary>
    public sealed class Photo : BindableBase
    {
        public StorageFile File { get; set; }

        public string Title { get; set; }
        public string FileName { get; set; }
        public string FileType { get; set; }

        private string _resolution = "—";
        public string Resolution { get { return _resolution; } set { SetProperty(ref _resolution, value); } }

        private DateTimeOffset _dateTaken;
        public DateTimeOffset DateTaken
        {
            get { return _dateTaken; }
            set
            {
                if (SetProperty(ref _dateTaken, value))
                {
                    OnPropertyChanged(nameof(DateDisplay));
                }
            }
        }

        private ImageSource _thumbnail;
        public ImageSource Thumbnail { get { return _thumbnail; } set { SetProperty(ref _thumbnail, value); } }

        public bool IsOpened { get; set; }

        public string DateDisplay => DateTaken == default(DateTimeOffset) ? "" : DateTaken.LocalDateTime.ToString("yyyy/MM/dd HH:mm");
    }
}
