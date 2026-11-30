using System;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class TelegramApiCredentialsTests
    {
        [Fact]
        public void CreatesCredentialsFromPositiveIdAndHexHash()
        {
            var credentials = TelegramApiCredentials.Create(
                " 12345 ", "ABCDEF0123456789ABCDEF0123456789");

            Assert.Equal(12345, credentials.ApiId);
            Assert.Equal("abcdef0123456789abcdef0123456789", credentials.ApiHash);
        }

        [Theory]
        [InlineData(null, "0123456789abcdef0123456789abcdef")]
        [InlineData("0", "0123456789abcdef0123456789abcdef")]
        [InlineData("-1", "0123456789abcdef0123456789abcdef")]
        [InlineData("abc", "0123456789abcdef0123456789abcdef")]
        [InlineData("1", "short")]
        [InlineData("1", "0123456789abcdef0123456789abcdeg")]
        public void RejectsInvalidCredentials(string apiId, string apiHash)
        {
            Assert.Throws<ArgumentException>(() => TelegramApiCredentials.Create(apiId, apiHash));
        }

        [Fact]
        public void StoredValueRoundTripsAndRejectsMalformedData()
        {
            var credentials = TelegramApiCredentials.Create(
                "12345", "0123456789abcdef0123456789abcdef");

            var restored = TelegramApiCredentials.FromStorageValue(credentials.ToStorageValue());
            Assert.Equal(credentials.ApiId, restored.ApiId);
            Assert.Equal(credentials.ApiHash, restored.ApiHash);
            Assert.Throws<InvalidOperationException>(
                () => TelegramApiCredentials.FromStorageValue("not-valid"));
        }
    }
}
