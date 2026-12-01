using System;
using System.IO;
using System.Net.Http;
using HololensHermes.Relay;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace HololensHermes.Tests
{
    public class TurnBridgeValidationTests
    {
        [Fact]
        public void Constructor_RejectsNullBaseAddress()
        {
            Assert.Throws<ArgumentException>(() => new TurnBridge(null, "token"));
        }

        [Fact]
        public void Constructor_RejectsRelativeUri()
        {
            Assert.Throws<ArgumentException>(
                () => new TurnBridge(new Uri("/api/turn", UriKind.Relative), "token"));
        }

        [Fact]
        public void Constructor_RejectsHttpScheme()
        {
            Assert.Throws<ArgumentException>(
                () => new TurnBridge(new Uri("http://example.com"), "token"));
        }

        [Fact]
        public void Constructor_RejectsUriWithCredentials()
        {
            Assert.Throws<ArgumentException>(
                () => new TurnBridge(new Uri("https://user@example.com"), "token"));
        }

        [Fact]
        public void Constructor_RejectsUriWithQuery()
        {
            Assert.Throws<ArgumentException>(
                () => new TurnBridge(new Uri("https://example.com/?a=1"), "token"));
        }

        [Fact]
        public void Constructor_RejectsUriWithFragment()
        {
            Assert.Throws<ArgumentException>(
                () => new TurnBridge(new Uri("https://example.com/#section"), "token"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Constructor_RejectsNullOrWhitespaceToken(string token)
        {
            Assert.Throws<ArgumentException>(
                () => new TurnBridge(new Uri("https://example.com"), token));
        }

        [Fact]
        public void Constructor_AcceptsValidHttpsAddress()
        {
            using var bridge = new TurnBridge(new Uri("https://agent.internal:443/api"), "valid-token");
            Assert.NotNull(bridge);
        }

        [Fact]
        public void Constructor_DefaultsToSystemHandler()
        {
            // handler=null must not throw
            using var bridge = new TurnBridge(new Uri("https://example.com"), "token");
            Assert.NotNull(bridge);
        }
    }

    public class TurnBridgeHelperTests
    {
        [Theory]
        [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0x00 }, true)]
        [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, true)]
        [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE1 }, true)]
        public static void HasSignature_MatchesJpegSignatures(byte[] data, bool expected)
        {
            Assert.Equal(expected, TurnBridge.HasSignature(data, JpegSignatures));
        }

        [Theory]
        [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0x01 }, false)]
        [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0x00, 0x00 }, false)]
        [InlineData(new byte[0], false)]
        [InlineData(null, false)]
        public static void HasSignature_RejectsNonJpegSignatures(byte[] data, bool expected)
        {
            Assert.Equal(expected, TurnBridge.HasSignature(data, JpegSignatures));
        }

        [Theory]
        [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D }, true)]
        [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x20, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D, 0x20, 0x6D, 0x70, 0x34 }, true)]
        [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x6D, 0x70, 0x34, 0x32 }, true)]
        public static void HasSignature_MatchesMp4Signatures(byte[] data, bool expected)
        {
            Assert.Equal(expected, TurnBridge.HasSignature(data, Mp4Signatures));
        }

        [Theory]
        [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, true)]
        [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0B }, false)]
        [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
        [InlineData(new byte[0], false)]
        public static void HasSignature_MatchesPngSignatures(byte[] data, bool expected)
        {
            Assert.Equal(expected, TurnBridge.HasSignature(data, PngSignatures));
        }

        [Fact]
        public void ReadUniqueFields_ReturnsJObjectForValidJson()
        {
            JObject result = TurnBridge.ReadUniqueFields("{\"a\":1,\"b\":\"c\"}");
            Assert.NotNull(result);
            Assert.Equal(1L, result["a"].Value<long>());
            Assert.Equal("c", result["b"].Value<string>());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ReadUniqueFields_ThrowsForNullOrEmptyJson(string json)
        {
            Assert.ThrowsAny<Exception>(() => TurnBridge.ReadUniqueFields(json));
        }

        [Theory]
        [InlineData("{bad json")]
        [InlineData("nope")]
        [InlineData("123")]
        public void ReadUniqueFields_ThrowsForNonObjectJson(string json)
        {
            Assert.ThrowsAny<Exception>(() => TurnBridge.ReadUniqueFields(json));
        }

        [Fact]
        public void ReadUniqueFields_ThrowsForDuplicateKeys()
        {
            // The duplicate-key JSON throws during parsing
            Assert.ThrowsAny<JsonException>(() => TurnBridge.ReadUniqueFields("{\"a\":1,\"a\":2}"));
        }

        [Theory]
        [InlineData("https://example.com/image", "png", "https://example.com/image")]
        [InlineData("https://example.com/image/", "png", "https://example.com/image")]
        [InlineData("https://example.com/image/?x=1", "png", "https://example.com/image")]
        [InlineData("https://example.com/image#frag", "png", "https://example.com/image")]
        [InlineData("https://example.com/image.png", "png", "https://example.com/image.png")]
        [InlineData("https://example.com/image.png", "jpg", "https://example.com/image")]
        [InlineData("https://example.com/image.png.jpg", "jpg", "https://example.com/image")]
        public void TryString_ReturnsCleanUrlWhenExtensionMatches(string url, string type, string expected)
        {
            var result = JToken.Parse(url);
            Assert.True(TurnBridge.TryString(result, out var cleaned));
            Assert.Equal(expected, cleaned);
        }

        [Theory]
        [InlineData("https://example.com/image", "gif")]
        [InlineData("https://example.com/image.png", "gif")]
        [InlineData("https://example.com/image.mp4", "png")]
        [InlineData("https://example.com/image.png.mp4", "png")]
        [InlineData("not-a-url", "png")]
        public void TryString_ReturnsFalseWhenExtensionDoesNotMatch(string url, string type)
        {
            var result = JToken.Parse(url);
            Assert.False(TurnBridge.TryString(result, out _));
        }

        [Theory]
        [InlineData(42)]
        [InlineData(3.14)]
        [InlineData(true)]
        [InlineData(null)]
        public void TryString_ReturnsFalseForNonStringTokens(JToken token)
        {
            Assert.False(TurnBridge.TryString(token, out _));
        }

        private static readonly byte[][] JpegSignatures =
        {
            new byte[] { 0xFF, 0xD8, 0xFF, 0x00 },
            new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 },
            new byte[] { 0xFF, 0xD8, 0xFF, 0xE1 }
        };

        private static readonly byte[][] Mp4Signatures =
        {
            new byte[] { 0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D },
            new byte[] { 0x00, 0x00, 0x00, 0x20, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D, 0x20, 0x6D, 0x70, 0x34 },
            new byte[] { 0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x6D, 0x70, 0x34, 0x32 }
        };

        private static readonly byte[][] PngSignatures =
        {
            new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
        };
    }
}