using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class ConversationMessageFlowLayoutTests
    {
        [Fact]
        public void SelectLatest_KeepsNewestRowsThatFit()
        {
            var rows = ConversationMessageFlowRow.SelectLatest(new[] { 32, 96, 32, 64 }, 192);

            Assert.Collection(rows,
                row => { Assert.Equal(1, row.MessageIndex); Assert.Equal(0, row.Top); Assert.Equal(96, row.Height); },
                row => { Assert.Equal(2, row.MessageIndex); Assert.Equal(96, row.Top); Assert.Equal(32, row.Height); },
                row => { Assert.Equal(3, row.MessageIndex); Assert.Equal(128, row.Top); Assert.Equal(64, row.Height); });
        }

        [Fact]
        public void SelectLatest_DoesNotAllowOldShortRowAboveUnfittingNewerRow()
        {
            var rows = ConversationMessageFlowRow.SelectLatest(new[] { 16, 100 }, 40);

            Assert.Empty(rows);
        }
    }
}
