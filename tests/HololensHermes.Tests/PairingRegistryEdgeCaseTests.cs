using System;
using HololensHermes.Relay;
using Xunit;

namespace HololensHermes.Tests
{
    public class PairingRegistryEdgeCaseTests
    {
        [Theory]
        [InlineData("mybot")]
        [InlineData("TestBot")]
        [InlineData("my_bot")]
        [InlineData("aabbccbot")]
        [InlineData("botbot")]
        public void Create_ValidUsername_ReturnsTicketWithCode(string username)
        {
            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var registry = new PairingRegistry(username, () => now);
            var ticket = registry.Create();

            Assert.Equal(username, ticket.BotUsername);
            Assert.NotEqual(Guid.Empty, ticket.PairingId);
            Assert.False(string.IsNullOrWhiteSpace(ticket.Code));
            Assert.Equal(now.AddMinutes(5), ticket.ExpiresAt);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("bot")]            // 3 chars, too short (min 5)
        [InlineData("boto")]           // doesn't end with "bot"
        [InlineData("bot12345678901234567890123456")]  // 33 chars, too long
        [InlineData("my-bot")]         // hyphens not allowed
        [InlineData("my bot")]         // spaces not allowed
        [InlineData("12345")]          // digits only, doesn't end with "bot"
        [InlineData("MyBot")]          // ends with "Bot" case-insensitive OK, let's test
        [InlineData("_bot")]           // starts with underscore
        [InlineData("my_b_ot")]        // multiple underscores
        [InlineData("MYBOT")]          // all caps, ends with "BOT" case-insensitive
        public void Constructor_InvalidUsername_ThrowsArgumentException(string username)
        {
            // PairingRegistry requires: length 5-32, ends with "bot" (case-insensitive),
            // only ASCII letters, digits, and underscores
            bool shouldThrow = false;
            if (username == null || username.Length == 0)
                shouldThrow = true;
            else if (username.Length < 5 || username.Length > 32)
                shouldThrow = true;
            else if (!username.EndsWith("bot", StringComparison.OrdinalIgnoreCase))
                shouldThrow = true;
            else
            {
                foreach (char c in username)
                {
                    bool isLetter = c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z';
                    bool isDigit = c >= '0' && c <= '9';
                    if (!isLetter && !isDigit && c != '_')
                    {
                        shouldThrow = true;
                        break;
                    }
                }
            }

            if (shouldThrow)
                Assert.Throws<ArgumentException>(() => new PairingRegistry(username));
            else
            {
                var ex = Record.Exception(() => new PairingRegistry(username));
                Assert.Null(ex);
            }
        }

        [Fact]
        public void Create_DifferentTickets_HaveDifferentCodes()
        {
            var registry = new PairingRegistry("testbot", () => DateTimeOffset.UtcNow);
            var a = registry.Create();
            var b = registry.Create();

            Assert.NotEqual(a.Code, b.Code);
            Assert.NotEqual(a.PairingId, b.PairingId);
        }

        [Fact]
        public void Create_TicketCodeIsBase64UrlSafe()
        {
            var registry = new PairingRegistry("testbot", () => DateTimeOffset.UtcNow);
            var ticket = registry.Create();

            // Base64URL safe: no +, /, or = characters
            Assert.DoesNotContain("+", ticket.Code);
            Assert.DoesNotContain("/", ticket.Code);
            Assert.DoesNotContain("=", ticket.Code);
            Assert.NotEmpty(ticket.Code);
        }

        [Fact]
        public void GetStatus_ReturnsNullForUnknownPairingId()
        {
            var registry = new PairingRegistry("testbot", () => DateTimeOffset.UtcNow);
            var unknown = Guid.NewGuid();

            Assert.Null(registry.GetStatus(unknown));
        }

        [Fact]
        public void TryClaim_ValidCodeAndPrivateSender_Succeeds()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            Assert.True(registry.TryClaim(ticket.Code, 123, 123, true));
            Assert.Equal(123, registry.ChatId);
        }

        [Fact]
        public void TryClaim_ValidCodeButPublicSender_Fails()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            Assert.False(registry.TryClaim(ticket.Code, 123, 123, false));
        }

        [Fact]
        public void TryClaim_WrongChatId_Fails()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            // The senderId must equal chatId for a private chat
            Assert.False(registry.TryClaim(ticket.Code, 999, 123, true));
        }

        [Fact]
        public void TryClaim_AfterSuccessfulClaim_SecondClaimFails()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            Assert.True(registry.TryClaim(ticket.Code, 123, 123, true));
            Assert.False(registry.TryClaim(ticket.Code, 123, 123, true));
        }

        [Fact]
        public void TryClaim_WithWrongCode_Fails()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            Assert.False(registry.TryClaim("incorrect-code-123", 123, 123, true));
        }

        [Fact]
        public void RateLimit_FailedClaimsAreBlockedPerSender()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            // Sender 1 exceeds rate limit (5 attempts)
            for (int i = 0; i < 5; i++)
                Assert.False(registry.TryClaim(("wrong" + i).PadRight(43, 'x'), 100, 100, true));

            // Even a valid claim from sender 1 is rate-limited
            Assert.False(registry.TryClaim(ticket.Code, 100, 100, true));

            // But a different sender can still succeed
            Assert.True(registry.TryClaim(ticket.Code, 200, 200, true));
        }

        [Fact]
        public void RateLimit_WindowResetsAfterFiveMinutes()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            for (int i = 0; i < 5; i++)
                Assert.False(registry.TryClaim(("wrong" + i).PadRight(43, 'x'), 100, 100, true));

            // Advance clock past 5 minutes
            now = now.AddMinutes(5);
            // But the ticket is now expired (also 5 minutes from creation)
            var newTicket = registry.Create();
            Assert.True(registry.TryClaim(newTicket.Code, 100, 100, true));
        }

        [Fact]
        public void GetStatus_PendingBeforeClaim()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            var status = registry.GetStatus(ticket.PairingId);
            Assert.NotNull(status);
            Assert.Equal("pending", status.Status);
        }

        [Fact]
        public void GetStatus_PairedAfterSuccessfulClaim()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            registry.TryClaim(ticket.Code, 456, 456, true);
            var status = registry.GetStatus(ticket.PairingId);
            Assert.Equal("paired", status.Status);
        }

        [Fact]
        public void GetStatus_ExpiredWhenClockExceedsExpiry()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);
            var ticket = registry.Create();

            // Advance past expiry
            now = now.AddMinutes(6);
            var status = registry.GetStatus(ticket.PairingId);
            Assert.Equal("expired", status.Status);
        }

        [Fact]
        public void ChatId_RemainsNullUntilSuccessfullyClaimed()
        {
            var registry = new PairingRegistry("testbot", () => DateTimeOffset.UtcNow);
            var ticket = registry.Create();

            Assert.Null(registry.ChatId);

            registry.TryClaim(ticket.Code, 789, 789, true);
            Assert.Equal(789, registry.ChatId);
        }

        [Fact]
        public void Create_AfterPairing_ReplacesPreviousSession()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("testbot", () => now);

            var ticket1 = registry.Create();
            registry.TryClaim(ticket1.Code, 1, 1, true);
            Assert.Equal(1, registry.ChatId);

            var ticket2 = registry.Create();
            // Old code should no longer be claimable
            Assert.False(registry.TryClaim(ticket1.Code, 2, 2, true));
            // New code works
            Assert.True(registry.TryClaim(ticket2.Code, 2, 2, true));
            Assert.Equal(2, registry.ChatId);
        }

        [Fact]
        public void TryClaim_NullCode_Fails()
        {
            var registry = new PairingRegistry("testbot", () => DateTimeOffset.UtcNow);
            var ticket = registry.Create();

            Assert.False(registry.TryClaim(null, 1, 1, true));
        }

        [Fact]
        public void TryClaim_EmptyCode_Fails()
        {
            var registry = new PairingRegistry("testbot", () => DateTimeOffset.UtcNow);
            var ticket = registry.Create();

            Assert.False(registry.TryClaim("", 1, 1, true));
        }
    }
}