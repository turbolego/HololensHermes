using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class TelegramSendTrackerTests
    {
        [Fact]
        public void RemembersResolvedTemporaryIdsAndClearsOnChatChange()
        {
            var tracker = new TelegramSendTracker();
            tracker.MarkResolved(-7);
            tracker.MarkResolved(-7);
            Assert.True(tracker.IsResolved(-7));
            Assert.False(tracker.IsResolved(-8));
            tracker.Clear();
            Assert.False(tracker.IsResolved(-7));
        }
    }
}
