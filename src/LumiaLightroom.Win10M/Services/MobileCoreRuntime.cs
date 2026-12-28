using System;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Storage;

namespace LumiaLightroom.Services
{
    /// <summary>UWP composition root for the real MobileCore SDK. Never throws for missing local config.</summary>
    public sealed class MobileCoreRuntime
    {
        private static readonly Lazy<MobileCoreRuntime> CurrentValue = new Lazy<MobileCoreRuntime>(() => new MobileCoreRuntime());
        public static MobileCoreRuntime Current { get { return CurrentValue.Value; } }

        private readonly object _gate = new object();
        private Task _initialization;
        public LumaMobileCoreConfig Config { get; private set; }
        public MobileCoreClient Client { get; private set; }
        public UwpAccountService Account { get; private set; }
        public UwpSocialService Social { get; private set; }
        public UwpUpdateService Updates { get; private set; }

        public Task EnsureInitializedAsync()
        {
            lock (_gate)
            {
                if (_initialization == null || _initialization.IsFaulted)
                    _initialization = InitializeAsync();
                return _initialization;
            }
        }

        private async Task InitializeAsync()
        {
            Config = await LoadConfigAsync();
            if (Config.IsEnabled)
            {
                try
                {
                    var options = new MobileCoreClientOptions
                    {
                        ClientId = Config.ClientId,
                        RedirectUri = Config.RedirectUri,
                        ApiBaseUrl = Config.ApiBaseUrl,
                        DeviceId = Config.DeviceId,
                        AllowInsecureTransport = false
                    };
                    Client = new MobileCoreClient(options, new WindowsMegaApiTransport(),
                        new DurableTokenStore(Config.ClientId), new WindowsOAuthBrowserLauncher(),
                        new DurableAuthorizationStore(Config.ClientId));
                    Social = new UwpSocialService(Config, new UwpResumableMediaUploader());
                    Social.Attach(Client);
                }
                catch (Exception error)
                {
                    App.LogCrash("MobileCore.Initialize", new Exception(error.GetType().Name + " " + error.HResult));
                    Client = null;
                    Social = null;
                    Config = LumaMobileCoreConfig.Disabled("无法初始化应用授权，本地编辑仍可使用。");
                }
            }
            Account = new UwpAccountService(Config);
            if (Client != null) Account.Attach(Client);
            Updates = new UwpUpdateService(Config);
        }

        private static async Task<LumaMobileCoreConfig> LoadConfigAsync()
        {
            try
            {
                var file = await Package.Current.InstalledLocation.TryGetItemAsync("mobilecore.config.json") as StorageFile;
                if (file == null)
                    return LumaMobileCoreConfig.Disabled("此安装包未配置应用授权。可使用本地编辑，暂时无法登录 Luma 或分享到 Social。");
                if ((await file.GetBasicPropertiesAsync()).Size > 16384)
                    return LumaMobileCoreConfig.Disabled("mobilecore.config.json 超过 16 KiB。");
                JsonObject root;
                if (!JsonObject.TryParse(await FileIO.ReadTextAsync(file), out root))
                    return LumaMobileCoreConfig.Disabled("无法解析应用授权配置，本地编辑仍可使用。");
                var config = new LumaMobileCoreConfig
                {
                    ClientId = Text(root, "ClientId"),
                    RedirectUri = Text(root, "RedirectUri"),
                    ApiBaseUrl = Text(root, "ApiBaseUrl"),
                    DeviceId = Text(root, "DeviceId")
                };
                config.Validate();
                return config.IsEnabled ? config : LumaMobileCoreConfig.Disabled(config.DisabledReason);
            }
            catch (Exception)
            {
                return LumaMobileCoreConfig.Disabled("无法读取应用授权配置，本地编辑仍可使用。");
            }
        }

        private static string Text(JsonObject root, string name)
        {
            IJsonValue value;
            return root.TryGetValue(name, out value) && value.ValueType == JsonValueType.String
                ? value.GetString() : "";
        }
    }
}
