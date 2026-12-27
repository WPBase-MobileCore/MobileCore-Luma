using System;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;
using Newtonsoft.Json;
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

        public async Task EnsureInitializedAsync()
        {
            if (_initialization != null) { await _initialization; return; }
            lock (_gate)
            {
                if (_initialization == null) _initialization = InitializeAsync();
            }
            await _initialization;
        }

        private async Task InitializeAsync()
        {
            Config = await LoadConfigAsync();
            Account = new UwpAccountService(Config);
            Updates = new UwpUpdateService(Config);
            Social = new UwpSocialService(Config, new UwpResumableMediaUploader());
            if (!Config.IsEnabled) return;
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
            Account.Attach(Client);
            Social.Attach(Client);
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
                    ClientId = Text(root, "ClientId"),
                    RedirectUri = Text(root, "RedirectUri"),
                    ApiBaseUrl = Text(root, "ApiBaseUrl"),
                    DeviceId = Text(root, "DeviceId")
                };
                config.Validate();
                return config;
            }
            catch (Exception error)
            {
                var hresult = error.HResult & 0xffff;
                if (hresult == 0x80070002 || error is JsonException)
                    return LumaMobileCoreConfig.Disabled("缺少或无法解析 mobilecore.config.json；在线服务已禁用。");
                return LumaMobileCoreConfig.Disabled("无法读取 mobilecore.config.json；在线服务已禁用。");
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
