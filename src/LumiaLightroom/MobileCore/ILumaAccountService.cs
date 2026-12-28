using System;
using System.Threading;
using System.Threading.Tasks;

namespace LumiaLightroom.MobileCore
{
    public sealed class LumaAccountSnapshot
    {
        public bool IsSignedIn { get; set; }
        public bool CanShare { get; set; }
        public string DisplayName { get; set; }
        public string UserName { get; set; }
        public string Subject { get; set; }
    }

    public interface ILumaAccountService
    {
        bool IsEnabled { get; }
        string DisabledReason { get; }
        Task<LumaAccountSnapshot> RestoreAsync(CancellationToken cancellationToken);
        Task LaunchSignInAsync(CancellationToken cancellationToken);
        Task<LumaAccountSnapshot> CompleteCallbackAsync(Uri callback, CancellationToken cancellationToken);
        Task SignOutAsync(CancellationToken cancellationToken);
        Task<bool> RefreshServicesAsync(CancellationToken cancellationToken);
        Task<string> OpenAccountCenterAsync(string page, CancellationToken cancellationToken);
    }
}
