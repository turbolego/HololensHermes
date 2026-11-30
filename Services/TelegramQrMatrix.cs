using System;
using ZXing;

namespace HololensHermes.Services
{
    internal static class TelegramQrMatrix
    {
        public static byte[] Encode(string link, int size)
        {
            if (string.IsNullOrWhiteSpace(link)) throw new ArgumentException("QR link is required.", "link");
            if (size <= 0) throw new ArgumentOutOfRangeException("size");
            var matrix = new MultiFormatWriter().encode(link, BarcodeFormat.QR_CODE, size, size);
            if (matrix.Width != size || matrix.Height != size)
                throw new InvalidOperationException("The QR link is too large for the display.");
            var pixels = new byte[checked(size * size * 4)];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    var value = matrix[x, y] ? (byte)0 : (byte)255;
                    int offset = (y * size + x) * 4;
                    pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = value;
                    pixels[offset + 3] = 255;
                }
            }
            return pixels;
        }
    }
}
