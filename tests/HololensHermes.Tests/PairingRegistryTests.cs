using System;
using HololensHermes.Relay;
using Xunit;

namespace HololensHermes.Tests
{
    public class PairingRegistryTests
    {
        [Fact]
        public void OnlyPrivateSenderCanClaimCodeOnce()
        {
            var registry = new PairingRegistry("HermesTestBot");
            var ticket = registry.Create();
            Assert.False(registry.TryClaim(ticket.Code, 123, 123, false));
            Assert.False(registry.TryClaim(ticket.Code, 123, 456, true));
            Assert.True(registry.TryClaim(ticket.Code, 123, 123, true));
            Assert.False(registry.TryClaim(ticket.Code, 456, 456, true));
            Assert.Equal(123, registry.ChatId);
            Assert.Equal("paired", registry.GetStatus(ticket.PairingId).Status);
        }

        [Fact]
        public void NewOrExpiredCodeCannotBeReused()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("HermesTestBot", () => now);
            var old = registry.Create();
            var current = registry.Create();
            Assert.Null(registry.GetStatus(old.PairingId));
            Assert.False(registry.TryClaim(old.Code, 1, 1, true));
            now = now.AddMinutes(5);
            Assert.False(registry.TryClaim(current.Code, 1, 1, true));
            Assert.Equal("expired", registry.GetStatus(current.PairingId).Status);
            Assert.Null(registry.ChatId);
        }

        [Fact]
        public void RateLimitsFailedClaimsPerSenderAndRecovers()
        {
            var now = DateTimeOffset.UtcNow;
            var registry = new PairingRegistry("HermesTestBot", () => now);
            var ticket = registry.Create();
            for (int i = 0; i < 5; i++)
                Assert.False(registry.TryClaim(new string('a', 43), 123, 123, true));
            Assert.False(registry.TryClaim(ticket.Code, 123, 123, true));
            now = now.AddMinutes(1);
            Assert.True(registry.TryClaim(ticket.Code, 123, 123, true));
        }

        [Fact]
        public void StartingReplacementClearsExistingChat()
        {
            var registry = new PairingRegistry("HermesTestBot");
            var ticket = registry.Create();
            Assert.True(registry.TryClaim(ticket.Code, 123, 123, true));
            registry.Create();
            Assert.Null(registry.ChatId);
        }
    }
}
