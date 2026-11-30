using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class HologramSenderPolicyTests
    {
        [Theory]
        [InlineData(42, 42, false, true)]
        [InlineData(0, 42, false, false)]
        [InlineData(42, 41, false, false)]
        [InlineData(42, 42, true, false)]
        public void IsTrustedMessage_RequiresIncomingMessageFromSelectedBot(
            long selectedBotUserId, long senderUserId, bool isOutgoing, bool expected)
        {
            Assert.Equal(expected, HologramSenderPolicy.IsTrustedMessage(
                selectedBotUserId, senderUserId, isOutgoing));
        }
    }
}
