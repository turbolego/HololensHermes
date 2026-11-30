using System;
using HololensHermes.Services;
using Xunit;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace HololensHermes.Tests
{
    public class TelegramQrMatrixTests
    {
        [Fact]
        public void LoginLinkRoundTripsAtPanelResolution()
        {
            const string link = "tg://login?token=sample-test-token_1234567890";
            const int size = ConversationGestureLayout.FooterTop;
            var pixels = TelegramQrMatrix.Encode(link, size);
            var source = new RGBLuminanceSource(pixels, size, size, RGBLuminanceSource.BitmapFormat.BGRA32);
            var result = new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)));
            Assert.NotNull(result);
            Assert.Equal(link, result.Text);
        }

        [Fact]
        public void RejectsEmptyLinksAndImagesTooSmallForTheCode()
        {
            Assert.Throws<ArgumentException>(() => TelegramQrMatrix.Encode("", 432));
            Assert.Throws<InvalidOperationException>(() => TelegramQrMatrix.Encode("tg://login?token=test", 1));
        }
    }
}
