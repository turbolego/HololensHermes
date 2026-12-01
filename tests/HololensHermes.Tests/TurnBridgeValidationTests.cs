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
        public static void HasSignature_MatchesJpeg(byte[] data, bool expected)
        {
            Assert.Equal(expected, TurnBridge.HasSignature(data, "image/jpeg"));
        }

        [Theory]
        [InlineData(new byte[] { 0xFF, 0xD8, 0x00, 0x01 }, false)]
        [InlineData(new byte[0], false)]
        [InlineData(null, false)]
        public static void HasSignature_RejectsNonJpeg(byte[] data, bool expected)
        {
            Assert.Equal(expected, TurnBridge.HasSignature(data, "image/jpeg"));
        }

        [Theory]
        [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D }, true)]
        [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x20, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D, 0x20, 0x6D, 0x70, 0x34 }, true)]
        [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x6D, 0x70, 0x34, 0x32 }, true)]
        public static void HasSignature_MatchesMp4(byte[] data, bool expected)
        {
            Assert.Equal(expected, TurnBridge.HasSignature(data, "audio/mp4"));
        }

        [Theory]
        [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, true)]
        [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0B }, false)]
        [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
        [InlineData(new byte[0], false)]
        public static void HasSignature_MatchesPng(byte[] data, bool expected)
        {
            Assert.Equal(expected, TurnBridge.HasSignature(data, "image/png"));
        }

        [Fact]
        public void ReadUniqueFields_ReturnsFieldsForValidJson()
        {
            using var doc = System.Text.Json.JsonDocument.Parse("{\"a\":1,\"b\":\"c\"}");
            var result = TurnBridge.ReadUniqueFields(doc.RootElement);
            Assert.Equal(2, result.Count);
            Assert.Equal(1, result["a"].GetInt32());
            Assert.Equal("c", result["b"].GetString());
        }

        [Theory]
        [InlineData("{bad json")]
        [InlineData("nope")]
        public void ReadUniqueFields_ThrowsForMalformedJson(string json)
        {
            Assert.ThrowsAny<System.Text.Json.JsonException>(
                () => TurnBridge.ReadUniqueFields(System.Text.Json.JsonDocument.Parse(json).RootElement));
        }

        [Theory]
        [InlineData("123")]
        [InlineData("[]")]
        [InlineData("null")]
        public void ReadUniqueFields_ThrowsForNonObjectJson(string json)
        {
            Assert.ThrowsAny<Exception>(
                () => TurnBridge.ReadUniqueFields(System.Text.Json.JsonDocument.Parse(json).RootElement));
        }

        [Fact]
        public void ReadUniqueFields_ThrowsForDuplicateKeys()
        {
            Assert.Throws<InvalidOperationException>(() =>
                TurnBridge.ReadUniqueFields(System.Text.Json.JsonDocument.Parse("{\"a\":1,\"a\":2}").RootElement));
        }

        [Fact]
        public void TryString_ReturnsValueForStringField()
        {
            using var doc = System.Text.Json.JsonDocument.Parse("{\"name\":\"hermes\"}");
            var fields = TurnBridge.ReadUniqueFields(doc.RootElement);
            Assert.True(TurnBridge.TryString(fields, "name", out var value));
            Assert.Equal("hermes", value);
        }

        [Fact]
        public void TryString_ReturnsFalseForMissingOrNullField()
        {
            using var doc = System.Text.Json.JsonDocument.Parse("{\"name\":null}");
            var fields = TurnBridge.ReadUniqueFields(doc.RootElement);
            Assert.False(TurnBridge.TryString(fields, "name", out var v1));
            Assert.Null(v1);
            Assert.False(TurnBridge.TryString(fields, "missing", out var v2));
            Assert.Null(v2);
        }

        [Fact]
        public void TryString_ThrowsForNonStringField()
        {
            using var doc = System.Text.Json.JsonDocument.Parse("{\"n\":42}");
            var fields = TurnBridge.ReadUniqueFields(doc.RootElement);
            Assert.Throws<InvalidOperationException>(() => TurnBridge.TryString(fields, "n", out _));
        }
    }
}
