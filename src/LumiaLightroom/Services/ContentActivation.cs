using LumiaLightroom.MobileCore;

namespace LumiaLightroom.Services
{
    /// <summary>One-shot handoff from protocol activation to the cached content page.</summary>
    public static class ContentActivation
    {
        private static readonly object Gate = new object();
        private static LumaContentActivation _pending;

        public static void Set(LumaContentActivation activation)
        {
            lock (Gate) { _pending = activation; }
        }

        public static LumaContentActivation Take(LumaShareKind kind)
        {
            lock (Gate)
            {
                if (_pending == null || _pending.Kind != kind) return null;
                var value = _pending;
                _pending = null;
                return value;
            }
        }
    }
}
