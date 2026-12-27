using System;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Storage;

namespace LumiaLightroom.Services
{
    /// <summary>WP8.1 composition root. Missing configuration disables online features only.</summary>
    public sealed class Wp81MobileCoreRuntime
    {
        private static readonly Lazy<Wp81MobileCoreRuntime> CurrentValue = new Lazy<Wp81MobileCoreRuntime>(() => new Wp81MobileCoreRuntime());
        public static Wp81MobileCoreRuntime Current { get { return CurrentValue.Value; } }
        private readonly object _gate = new object();
        private Task _initialization;
        public LumaMobileCoreConfig Config { get; private set; }
        public Wp81MobileCoreClient Client { get; private set; }
        public Wp81AccountService Account { get; private set; }
        public Wp81SocialService Social { get; private set; }
        public Wp81UpdateService Updates { get; private set; }

        public async Task EnsureInitializedAsync()
        {
            if (_initialization != null) { await _initialization; return; }
            lock (_gate) { if (_initialization == null) _initialization = InitializeAsync(); }
            await _initialization;
        }

        private async Task InitializeAsync()
        {
            Config = await LoadConfigAsync();
            Account = new Wp81AccountService(Config);
            Updates = new Wp81UpdateService(Config);
            Social = new Wp81SocialService(Config, new Wp81ResumableMediaUploader(this));
            if (!Config.IsEnabled) return;
            Client = new Wp81MobileCoreClient(Config.ClientId, Config.RedirectUri, Config.ApiBaseUrl);
            Account.Attach(Client);
            Social.Attach(Client);
        }

        /// <summary>Root App.OnActivated calls this only after Uri.IsAllowedRedirect checks.</summary>
        public static async Task<LumaAccountSnapshot> CompleteCallbackAsync(Uri callback)
        {
            if (callback == null) throw new ArgumentNullException("callback");
            var runtime = Current;
            await runtime.EnsureInitializedAsync();
            if (!runtime.Config.IsEnabled) return new LumaAccountSnapshot();
            return await runtime.Account.CompleteCallbackAsync(callback, default(System.Threading.CancellationToken));
        }

        private static async Task<LumaMobileCoreConfig> LoadConfigAsync()
        {
            try
            {
                var file = await Package.Current.InstalledLocation.GetFileAsync("mobilecore.config.json");
                if ((await file.GetBasicPropertiesAsync()).Size > 16384)
                    return LumaMobileCoreConfig.Disabled("mobilecore.config.json 超过 16 KiB。");
                var root = JsonObject.Parse(await FileIO.ReadTextAsync(file));
                var config = new LumaMobileCoreConfig
                {
                    ClientId = Text(root, "ClientId"), RedirectUri = Text(root, "RedirectUri"),
                    ApiBaseUrl = Text(root, "ApiBaseUrl"), DeviceId = Text(root, "DeviceId")
                };
                if (string.IsNullOrWhiteSpace(config.DeviceId)) config.DeviceId = "luma-wp81";
                config.Validate();
                return config;
            }
            catch (Exception error)
            {
                var hresult = error.HResult & 0xffff;
                if (hresult == 0x80070002 || error is JsonException)
                    return LumaMobileCoreConfig.Disabled("缺少或无法解析 mobilecore.config.json；在线服务已禁用，本地编辑不受影响。");
                return LumaMobileCoreConfig.Disabled("无法读取 mobilecore.config.json；在线服务已禁用，本地编辑不受影响。");
            }
        }
        private static string Text(JsonObject root, string name)
        {
            IJsonValue value;
            return root.TryGetValue(name, out value) && value.ValueType == JsonValueType.String ? value.GetString() : "";
        }
    }
}
