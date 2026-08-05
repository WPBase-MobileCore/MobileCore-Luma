using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using LumiaLightroom.Models;
using Microsoft.Graphics.Canvas;
using Windows.Storage;
using Windows.Storage.Streams;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 全局照片会话：跨页面共享当前照片、位图、调整参数、LUT、图层与自动对焦掩膜。
    /// 各编辑页的预览画布都读取这里的状态，保证一处修改全局一致。
    /// 本类拥有源位图与 AutoFocusMask 的生命周期，换图时负责 Dispose。
    /// </summary>
    public sealed class PhotoSession
    {
        public static PhotoSession Current { get; } = new PhotoSession();

        /// <summary>共享编辑状态，所有滑块绑定到此。</summary>
        public AdjustmentSettings Adjust { get; } = new AdjustmentSettings();

        /// <summary>编辑撤销栈（换片时清空）。</summary>
        public EditHistory History { get; } = new EditHistory();

        /// <summary>当前照片元数据。初始为内置样张。</summary>
        public Photo Photo { get; private set; } = new Photo
        {
            Title = "示例样张",
            FileName = "SamplePhoto.jpg",
            FileType = "JPG",
            Resolution = "1200 × 800",
        };

        /// <summary>当前照片文件；为 null 时使用内置样张 (Assets/SamplePhoto.jpg)。</summary>
        public StorageFile File { get; private set; }

        /// <summary>当前选中的 LUT 预设。</summary>
        public LutPreset SelectedLut { get; set; }

        /// <summary>叠加图层（文字/贴纸）。</summary>
        public ObservableCollection<OverlayLayer> Layers { get; } = new ObservableCollection<OverlayLayer>();

        /// <summary>图层页当前选中的图层。</summary>
        public OverlayLayer SelectedLayer { get; set; }

        /// <summary>自动对焦虚化的主体掩膜（U²-Net 输出，320×320，白=主体）。换图后失效。</summary>
        public CanvasBitmap AutoFocusMask { get; set; }

        /// <summary>照片源变更（导入新照片）时触发。订阅者负责重载位图与重绘。</summary>
        public event EventHandler SourceChanged;

        /// <summary>任何非 Adjust 属性驱动的预览状态变化（LUT 选择/强度、图层增删等）时触发。</summary>
        public event EventHandler PreviewInvalidated;

        /// <summary>预览画布上点选图层导致选中图层变化时触发（图层面板据此刷新）。</summary>
        public event EventHandler LayerSelectionChanged;

        public void NotifyLayerSelectionChanged()
        {
            LayerSelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        private Task<CanvasBitmap> _bitmapTask;
        private StorageFile _bitmapFile;

        private PhotoSession() { }

        public void InvalidatePreview()
        {
            PreviewInvalidated?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>获取当前照片的共享 CanvasBitmap（懒加载 + 缓存，多画布复用同一份）。</summary>
        public Task<CanvasBitmap> GetSourceBitmapAsync()
        {
            if (_bitmapTask == null || _bitmapFile != File)
            {
                // 若 File 已变但 task 仍指向旧 file 的加载中结果，先释放旧缓存
                if (_bitmapTask != null && _bitmapFile != File)
                {
                    DisposeBitmapTask(_bitmapTask);
                }
                _bitmapFile = File;
                _bitmapTask = LoadBitmapAsync(File);
            }
            return _bitmapTask;
        }

        private static async Task<CanvasBitmap> LoadBitmapAsync(StorageFile file)
        {
            try
            {
                if (file == null)
                {
                    file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/SamplePhoto.jpg"));
                }
                using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read))
                {
                    return await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), stream);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("PhotoSession.LoadBitmapAsync failed: " + ex);
                try
                {
                    string path = System.IO.Path.Combine(
                        ApplicationData.Current.LocalFolder.Path, "crash.log");
                    System.IO.File.AppendAllText(path,
                        "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] LoadBitmapAsync [" +
                        (file != null ? file.Name : "sample") + "]: " + ex + "\r\n\r\n");
                }
                catch { }
                return null;
            }
        }

        /// <summary>
        /// 设置新照片文件：清空编辑状态（参数/图层/LUT/掩膜），通知订阅者丢弃旧引用，
        /// 再释放旧 GPU 资源。Dispose 必须在 SourceChanged 之后，避免预览仍持有已释放位图。
        /// </summary>
        public void SetFile(StorageFile file)
        {
            Task<CanvasBitmap> oldTask = _bitmapTask;
            CanvasBitmap oldMask = AutoFocusMask;

            // 先切断会话侧引用，但暂不 Dispose（订阅者可能仍在用）
            _bitmapTask = null;
            _bitmapFile = null;
            AutoFocusMask = null;

            Adjust.Reset();
            Layers.Clear();
            SelectedLayer = null;
            SelectedLut = null;
            History.Clear();

            File = file;
            if (file != null)
            {
                string ext = file.FileType;
                if (!string.IsNullOrEmpty(ext) && ext.StartsWith(".", StringComparison.Ordinal))
                {
                    ext = ext.Substring(1);
                }
                Photo = new Photo
                {
                    Title = System.IO.Path.GetFileNameWithoutExtension(file.Name),
                    FileName = file.Name,
                    FileType = string.IsNullOrEmpty(ext) ? "IMG" : ext.ToUpperInvariant(),
                    Resolution = "—",
                };
            }
            else
            {
                Photo = new Photo
                {
                    Title = "示例样张",
                    FileName = "SamplePhoto.jpg",
                    FileType = "JPG",
                    Resolution = "1200 × 800",
                };
            }

            // 同步处理器应在此丢弃对旧位图的引用
            SourceChanged?.Invoke(this, EventArgs.Empty);

            DisposeBitmapTask(oldTask);
            SafeDispose(oldMask);
        }

        /// <summary>释放源位图缓存与自动对焦掩膜，并清空编辑态（调色/图层/LUT）。</summary>
        public void ResetSessionResources()
        {
            Task<CanvasBitmap> oldTask = _bitmapTask;
            CanvasBitmap oldMask = AutoFocusMask;
            _bitmapTask = null;
            _bitmapFile = null;
            AutoFocusMask = null;

            Adjust.Reset();
            Layers.Clear();
            SelectedLayer = null;
            SelectedLut = null;
            History.Clear();

            DisposeBitmapTask(oldTask);
            SafeDispose(oldMask);
        }

        /// <summary>在即将修改编辑状态前压栈，供撤销。</summary>
        public void PushHistory()
        {
            History.Push(EditHistory.Capture(this));
        }

        /// <summary>撤销一步；成功返回 true。</summary>
        public bool Undo(System.Collections.Generic.IReadOnlyList<LutPreset> lutCatalog)
        {
            EditSnapshot snap = History.Pop();
            if (snap == null) return false;
            EditHistory.Restore(this, snap, lutCatalog);
            return true;
        }

        /// <summary>替换自动对焦掩膜；会 Dispose 旧掩膜。</summary>
        public void SetAutoFocusMask(CanvasBitmap mask)
        {
            if (ReferenceEquals(AutoFocusMask, mask)) return;
            var old = AutoFocusMask;
            AutoFocusMask = mask;
            SafeDispose(old);
        }

        private static void DisposeBitmapTask(Task<CanvasBitmap> task)
        {
            if (task == null) return;

            if (task.IsCompleted)
            {
                try
                {
                    if (task.Status == TaskStatus.RanToCompletion)
                    {
                        SafeDispose(task.Result);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("PhotoSession.DisposeBitmapTask: " + ex);
                }
                return;
            }

            // 仍在加载：完成后释放，避免泄漏
            task.ContinueWith(t =>
            {
                try
                {
                    if (t.Status == TaskStatus.RanToCompletion)
                    {
                        SafeDispose(t.Result);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("PhotoSession.DisposeBitmapTask(async): " + ex);
                }
            }, TaskContinuationOptions.None);
        }

        private static void SafeDispose(CanvasBitmap bitmap)
        {
            if (bitmap == null) return;
            try { bitmap.Dispose(); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("PhotoSession.SafeDispose: " + ex);
            }
        }
    }
}
