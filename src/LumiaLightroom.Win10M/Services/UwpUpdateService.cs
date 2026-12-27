using System;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;

namespace LumiaLightroom.Services
{
    public sealed class UwpUpdateService : ILumaUpdateService
    {
        private readonly LumaMobileCoreConfig _config;
        public UwpUpdateService(LumaMobileCoreConfig config) { _config = config; }

        public async Task<LumaUpdateSnapshot> CheckAsync(CancellationToken cancellationToken)
        {
            if (!_config.IsEnabled)
                return new LumaUpdateSnapshot { Notes = _config.DisabledReason };
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await UpdateCheckService.CurrentAsync(UpdateChannel.Stable,
                    cancellationToken, apiBaseUrl: _config.ApiBaseUrl);
                return result == null ? new LumaUpdateSnapshot { Notes = "当前已是最新版本。" } :
                    new LumaUpdateSnapshot { UpdateAvailable = true, Version = result.Version,
                        Notes = result.Notes, Slug = result.Slug };
            }
            catch (NotSupportedException)
            {
                return new LumaUpdateSnapshot { Notes = "该部署不提供统一更新接口。" };
            }
        }
    }
}
