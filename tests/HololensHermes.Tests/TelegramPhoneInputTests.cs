using System;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class TelegramPhoneInputTests
    {
        [Theory]
        [InlineData("+1 555 123 4567", "+15551234567")]
        [InlineData("15551234567", "15551234567")]
        [InlineData("  +44-20-7946-0958  ", "+442079460958")]
        [InlineData("(555) 123-4567", "5551234567")]
        [InlineData("+1.555.123.4567", "+15551234567")]
        public void NormalizesInternationalFormat(string input, string expected)
        {
            Assert.Equal(expected, TelegramPhoneInput.Normalize(input));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        [InlineData("123")]
        [InlineData("1234567890123456")] // 16 digits, above E.164 max
        [InlineData("abc")]
        [InlineData("+12345abcde67")]
        [InlineData("++1234567890")]
        [InlineData("12+34567890")]
        public void RejectsInvalidInput(string input)
        {
            Assert.Null(TelegramPhoneInput.Normalize(input));
        }
    }
}