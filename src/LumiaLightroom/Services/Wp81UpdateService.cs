using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LumiaLightroom.MobileCore;
using MegaApp.Sdk.Uwp;
using Windows.ApplicationModel;

namespace LumiaLightroom.Services
{
    public sealed class Wp81UpdateService : ILumaUpdateService
    {
        private readonly LumaMobileCoreConfig _config;
        public Wp81UpdateService(LumaMobileCoreConfig config) { _config = config; }
        public async Task<LumaUpdateSnapshot> CheckAsync(CancellationToken cancellationToken)
        {
            if (!_config.IsEnabled) return new LumaUpdateSnapshot { Notes = _config.DisabledReason };
            cancellationToken.ThrowIfCancellationRequested();
            // The formal update protocol accepts Windows 10 package/system identities only.
            // Do not invent a Windows 10 OS version for a Windows Phone 8.1 device.
            var system = Environment.OSVersion.Version;
            if (system.Major < 10)
                return new LumaUpdateSnapshot { Notes = "统一更新协议面向 Windows 10；Windows Phone 8.1 不伪装系统版本，继续通过商店检查更新。" };
            try
            {
                var package = Package.Current.Id;
                var version = package.Version;
                var installed = new Version(version.Major, version.Minor, version.Build, version.Revision);
                var origin = ServiceDirectory.Current.Origin(MobileService.Updates, _config.ApiBaseUrl);
                var url = origin + "/api/v1/updates/check";
                if (!DynamicCardProtocol.IsSafeHttpsUrl(url, new[] { "mobilecore.win" })) throw new InvalidOperationException("更新服务未通过 HTTPS 白名单。");
                var body = UpdateProtocol.CreateRequest(package.Name, installed, package.Architecture.ToString(), system.ToString(),
                    package.Publisher, UpdateChannel.Stable, null, "Windows.Mobile");
                using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
                {
                    http.Timeout = TimeSpan.FromSeconds(16);
                    using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                    {
                        HttpResponseMessage response;
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                        {
                            timeout.CancelAfter(TimeSpan.FromSeconds(16));
                            response = await http.PostAsync(url, content, timeout.Token);
                        }
                        using (response)
                        {
                            if ((int)response.StatusCode == 404 || (int)response.StatusCode == 405 || (int)response.StatusCode == 501)
                                return new LumaUpdateSnapshot { Notes = "该部署不提供统一更新接口。" };
                            if (!response.IsSuccessStatusCode) return new LumaUpdateSnapshot { Notes = "更新服务暂时不可用（HTTP " + (int)response.StatusCode + "）。" };
                            if (response.Content == null) throw new InvalidDataException("更新响应为空。");
                            var json = await response.Content.ReadAsStringAsync();
                            if (json.Length > 262144) throw new InvalidDataException("更新响应超过 256 KiB。");
                            var result = UpdateProtocol.Select(json, package.Name, installed, package.Architecture.ToString(), system.ToString(),
                                package.Publisher, UpdateChannel.Stable, "Windows.Mobile");
                            return result == null ? new LumaUpdateSnapshot { Notes = "当前已是最新版本。" } :
                                new LumaUpdateSnapshot { UpdateAvailable = true, Version = result.Version, Notes = result.Notes, Slug = result.Slug };
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                return new LumaUpdateSnapshot { Notes = "更新检查失败：" + error.Message + " 本地编辑不受影响。" };
            }
        }
    }
}
