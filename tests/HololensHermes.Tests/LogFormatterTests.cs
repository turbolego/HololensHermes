using System;
using System.Collections.Generic;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class LogFormatterTests
    {
        private static readonly DateTime Utc = new DateTime(2026, 12, 13, 13, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void FormatLine_ContainsTimestampLevelSessionCategoryAndMessage()
        {
            var line = LogFormatter.FormatLine(Utc, "a1b2c3d4", "INFO", "Startup", "hello", null);
            Assert.StartsWith("2026-12-13T13:00:00.000Z", line);
            Assert.Contains("[INFO]", line);
            Assert.Contains("[Session:a1b2c3d4]", line);
            Assert.Contains("[Startup]", line);
            Assert.EndsWith("hello", line);
        }

        [Fact]
        public void FormatLine_AppendsFullException_WhenSupplied()
        {
            var ex = new InvalidOperationException("boom");
            var withEx = LogFormatter.FormatLine(Utc, "s1", "ERROR", "Telegram", "failed", ex);
            var withoutEx = LogFormatter.FormatLine(Utc, "s1", "ERROR", "Telegram", "failed", null);
            Assert.EndsWith(ex.ToString(), withEx);
            Assert.False(withoutEx.EndsWith(ex.ToString()));
            Assert.Contains("boom", withEx);
        }

        [Fact]
        public void NewSessionId_IsEightHexCharacters()
        {
            var id = LogFormatter.NewSessionId();
            Assert.Equal(8, id.Length);
            Assert.All(id, c => Assert.True(Uri.IsHexDigit(c)));
        }

        [Fact]
        public void FileNames_UseDailyAndArchiveFormats()
        {
            Assert.Equal("HololensHermes-2026-12-13.log", LogFormatter.LogFileName(Utc));
            Assert.Equal("HololensHermes-2026-12-13-130000.previous.log", LogFormatter.ArchiveFileName(Utc));
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(4 * 1024 * 1024, false)]
        [InlineData(5 * 1024 * 1024, false)] // exactly at the cap: not yet rotated
        [InlineData(5 * 1024 * 1024 + 1, true)]
        public void NeedsRotation_RespectsMaxBytes(long length, bool expected)
        {
            Assert.Equal(expected, LogFormatter.NeedsRotation(length));
        }

        [Fact]
        public void FilesToDelete_RetainsRecentAndDeletesOlderThanRetention()
        {
            var entries = new[]
            {
                new KeyValuePair<string, DateTime>("HololensHermes-2026-12-01.log", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)),
                new KeyValuePair<string, DateTime>("HololensHermes-2026-12-13.log", Utc),
                new KeyValuePair<string, DateTime>("HololensHermes-2026-11-01-000000.previous.log", new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc)),
            };
            var deleted = LogFormatter.FilesToDelete(entries, Utc);
            Assert.Contains("HololensHermes-2026-12-01.log", deleted);
            Assert.Contains("HololensHermes-2026-11-01-000000.previous.log", deleted);
            Assert.DoesNotContain("HololensHermes-2026-12-13.log", deleted);
        }
    }
}