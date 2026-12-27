using System;

namespace LumiaLightroom.MobileCore
{
    public sealed class LumaContentActivation
    {
        public LumaShareKind Kind { get; set; }
        public string ContentId { get; set; }
        public string ShareRef { get; set; }
    }
}
