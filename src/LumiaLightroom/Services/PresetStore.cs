using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.Models;
using Windows.Storage;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 用户预设库：LocalFolder\Presets\&lt;guid&gt;.luma.json。
    /// 同目录临时文件写完后再替换，不直接覆写目标，避免写出半个 JSON。
    /// </summary>
    public sealed class PresetStore
    {
        public static PresetStore Current { get; } = new PresetStore();

        public const string FolderName = "Presets";
        public const string FileExtension = ".luma.json";
        private const string TemporaryExtension = ".tmp";
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
#if WINDOWS_PHONE_APP
        private static readonly UnicodeEncoding FileEncoding = new UnicodeEncoding(false, false);
#else
        private static readonly Windows.Storage.Streams.UnicodeEncoding FileEncoding = Windows.Storage.Streams.UnicodeEncoding.Utf8;
#endif

        private PresetStore() { }

        public async Task<IReadOnlyList<PresetDocument>> LoadAllAsync()
        {
            await _gate.WaitAsync();
            try
            {
                StorageFolder folder = await GetFolderAsync();
                IReadOnlyList<StorageFile> files = await folder.GetFilesAsync();
                var result = new List<PresetDocument>();
                foreach (StorageFile file in files)
                {
                    if (!string.Equals(file.FileType, ".json", StringComparison.OrdinalIgnoreCase) ||
                        !file.DisplayName.EndsWith(".luma", StringComparison.OrdinalIgnoreCase))
                        continue;

                    PresetDocument document = await ReadDocumentAsync(file);
                    result.Add(document);
                }
                result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
                return result;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<PresetDocument> FindAsync(string id)
        {
            ValidateId(id);
            await _gate.WaitAsync();
            try
            {
                StorageFolder folder = await GetFolderAsync();
                StorageFile file = await folder.GetFileAsync(FileNameForId(id));
                return await ReadDocumentAsync(file);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>新增或按 id 覆盖。验证失败时不会触碰现有文件。</summary>
        public async Task<PresetDocument> SaveAsync(PresetDocument document)
        {
            if (document == null) throw new ArgumentNullException("document");
            ValidateId(document.Id);
            string json = PresetCodec.Serialize(document);

            await _gate.WaitAsync();
            try
            {
                StorageFolder folder = await GetFolderAsync();
                string finalName = FileNameForId(document.Id);
                string temporaryName = "." + document.Id + "." + Guid.NewGuid().ToString("N") + TemporaryExtension;
                StorageFile temporary = null;
                try
                {
                    temporary = await folder.CreateFileAsync(temporaryName, CreationCollisionOption.FailIfExists);
                    await FileIO.WriteTextAsync(temporary, json, FileEncoding);

                    // 目标存在时使用平台提供的同目录移动替换；不存在时才允许移动。
                    IReadOnlyList<StorageFile> existing = await folder.GetFilesAsync();
                    StorageFile destination = null;
                    foreach (StorageFile file in existing)
                    {
                        if (file.Name == finalName)
                        {
                            destination = file;
                            break;
                        }
                    }
                    if (destination != null)
                    {
#if !WINDOWS_PHONE_APP
                        await temporary.MoveAndReplaceAsync(destination);
#else
                        await temporary.MoveAsync(folder, finalName, NameCollisionOption.ReplaceExisting);
#endif
                    }
                    else
                    {
                        await temporary.MoveAsync(folder, finalName, NameCollisionOption.FailIfExists);
                    }
                    temporary = null;
                    return document;
                }
                finally
                {
                    if (temporary != null)
                    {
                        try { await temporary.DeleteAsync(StorageDeleteOption.PermanentDelete); }
                        catch { }
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task DeleteAsync(string id)
        {
            ValidateId(id);
            await _gate.WaitAsync();
            try
            {
                StorageFolder folder = await GetFolderAsync();
                try
                {
                    StorageFile file = await folder.GetFileAsync(FileNameForId(id));
                    await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
                }
                catch (Exception ex)
                {
                    uint hr = (uint)ex.HResult;
                    const uint NotFound = 0x80070002;
                    if (hr != NotFound) throw;
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>严格导入外部 JSON，先验证再按平台移动/替换语义保存；不读取原图或路径。</summary>
        public async Task<PresetDocument> ImportAsync(string json)
        {
            PresetDocument document = PresetCodec.Deserialize(json);
            return await SaveAsync(document);
        }

        /// <summary>导出已验证预设的标准 JSON；可安全通过分享面板发送。</summary>
        public async Task<string> ExportAsync(string id)
        {
            return PresetCodec.Serialize(await FindAsync(id));
        }

        private static async Task<StorageFolder> GetFolderAsync()
        {
            StorageFolder root = ApplicationData.Current.LocalFolder;
            return await root.CreateFolderAsync(FolderName, CreationCollisionOption.OpenIfExists);
        }

        private static async Task<string> ReadBoundedAsync(StorageFile file)
        {
            ulong size = (await file.GetBasicPropertiesAsync()).Size;
            if (size > (ulong)PresetCodec.MaxJsonBytes)
                throw new PresetFormatException("document", "预设文件超过 256 KiB。");
            string json = await FileIO.ReadTextAsync(file, FileEncoding);
            if (Encoding.UTF8.GetByteCount(json) > PresetCodec.MaxJsonBytes)
                throw new PresetFormatException("document", "预设文件超过 256 KiB。");
            return json;
        }

        private static async Task<PresetDocument> ReadDocumentAsync(StorageFile file)
        {
            PresetDocument document = PresetCodec.Deserialize(await ReadBoundedAsync(file));
            if (FileNameForId(document.Id) != file.Name)
                throw new PresetFormatException("id", "预设文件名与内容 id 不一致。");
            return document;
        }

        private static string FileNameForId(string id)
        {
            return id.ToLowerInvariant() + FileExtension;
        }

        private static void ValidateId(string id)
        {
            Guid value;
            if (string.IsNullOrEmpty(id) || !Guid.TryParse(id, out value) || value == Guid.Empty)
                throw new PresetFormatException("id", "id 必须为非空 GUID。");
            // 解码器已要求标准 D 格式；这里防止目录穿越和意外别名。
            if (value.ToString("D") != id.ToLowerInvariant())
                throw new PresetFormatException("id", "id 必须为标准 GUID。");
        }
    }
}
