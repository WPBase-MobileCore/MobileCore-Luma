using System;
using Windows.ApplicationModel.DataTransfer;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>WP8.1 Runtime projection of the SDK system-share package.</summary>
    public static class MegaSystemShare
    {
        public const string CustomFormat = "MegaApp.ShareEnvelope";

        public static DataPackage CreatePackage(ShareEnvelope envelope)
        {
            if (envelope == null) throw new ArgumentNullException("envelope");
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.Properties.Title = envelope.FallbackTitle;
            package.SetText(envelope.ShareRef);
            package.SetData(CustomFormat, envelope.ToJson());
            return package;
        }
    }
}
