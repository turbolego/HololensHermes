using System;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace HololensHermes.Services
{
    internal static class TelegramQrCode
    {
        public static async Task<byte[]> EncodeAsync(string link)
        {
            const int size = ConversationGestureLayout.FooterTop;
            var pixels = TelegramQrMatrix.Encode(link, size);

            using (var stream = new InMemoryRandomAccessStream())
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                    size, size, 96, 96, pixels);
                await encoder.FlushAsync();
                if (stream.Size == 0 || stream.Size > int.MaxValue)
                    throw new InvalidOperationException("The QR image could not be encoded.");
                var result = new byte[(int)stream.Size];
                using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                {
                    if (await reader.LoadAsync((uint)result.Length) != result.Length)
                        throw new InvalidOperationException("The QR image could not be read.");
                    reader.ReadBytes(result);
                }
                return result;
            }
        }
    }
}
