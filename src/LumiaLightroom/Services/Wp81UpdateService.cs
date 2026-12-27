using System;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;

namespace LumiaLightroom.Services
{
    public sealed class Wp81UpdateService : ILumaUpdateService
    {
        private readonly LumaMobileCoreConfig _config;
        public Wp81UpdateService(LumaMobileCoreConfig config) { _config = config; }

        public Task<LumaUpdateSnapshot> CheckAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The formal update protocol accepts Windows 10 package/system identities only.
            // Windows Phone 8.1 must not invent a Windows 10 OS version or package identity.
            return Task.FromResult(new LumaUpdateSnapshot
            {
                Notes = _config.IsEnabled
                    ? "统一更新协议面向 Windows 10；Windows Phone 8.1 继续通过商店检查更新。"
                    : _config.DisabledReason
            });
        }
    }
}
