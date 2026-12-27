using System;
using System.Globalization;
using System.IO;
using System.Text;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Core;
using Windows.Storage.Streams;

namespace LumiaLightroom.MobileCore
{
    /// <summary>Windows Phone 8.1 WinRT cryptography; System.Security.Cryptography is not available.</summary>
    internal static class Wp81Crypto
    {
        public static byte[] RandomBytes(int count)
        {
            return ToBytes(CryptographicBuffer.GenerateRandom((uint)count));
        }

        public static byte[] Sha256(byte[] value)
        {
            if (value == null) throw new ArgumentNullException("value");
            var hash = HashAlgorithmProvider.OpenAlgorithm("SHA256").CreateHash();
            hash.Append(CryptographicBuffer.CreateFromByteArray(value));
            return ToBytes(hash.GetValueAndReset());
        }

        public static string Sha256Hex(byte[] value)
        {
            return ToHex(Sha256(value));
        }

        public static string Sha256Hex(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            var hash = HashAlgorithmProvider.OpenAlgorithm("SHA256").CreateHash();
            var buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                var chunk = new byte[read];
                Array.Copy(buffer, chunk, read);
                hash.Append(CryptographicBuffer.CreateFromByteArray(chunk));
            }
            return ToHex(ToBytes(hash.GetValueAndReset()));
        }

        private static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var value in bytes) builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        private static byte[] ToBytes(IBuffer buffer)
        {
            var bytes = new byte[buffer.Capacity];
            using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(bytes);
            return bytes;
        }
    }
}
