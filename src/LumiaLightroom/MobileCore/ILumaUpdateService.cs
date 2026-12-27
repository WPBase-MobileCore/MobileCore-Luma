using System.Threading;
using System.Threading.Tasks;

namespace LumiaLightroom.MobileCore
{
    public sealed class LumaUpdateSnapshot
    {
        public bool UpdateAvailable { get; set; }
        public string Version { get; set; }
        public string Notes { get; set; }
        public string Slug { get; set; }
    }

    public interface ILumaUpdateService
    {
        Task<LumaUpdateSnapshot> CheckAsync(CancellationToken cancellationToken);
    }
}
