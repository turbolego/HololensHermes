using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    /// <summary>
    /// Tests for the chat loader used by the refresh that runs right after a
    /// Telegram QR-code scan. Regression focus: one bad chat (deleted chat,
    /// transient TDLib error) must not fail the entire login-time chat list
    /// refresh, and an aborted refresh must not apply partial results.
    /// </summary>
    public class TelegramChatsLoaderTests
    {
        private static Task<int> LoadOk(long id) => Task.FromResult((int)id);

        private static Task<int> LoadThrow(long id) => throw new InvalidOperationException("chat " + id + " unavailable");

        [Fact]
        public async Task AllSuccessKeepsOrderAndRecordsNoFailures()
        {
            var ids = new long[] { 11, 22, 33 };

            var result = await TelegramChatsLoader.LoadAsync(ids, LoadOk);

            Assert.Equal(new long[] { 11, 22, 33 }, result.Loaded.Select(c => (long)c));
            Assert.Empty(result.FailedIds);
            Assert.True(result.AllSucceeded);
        }

        [Fact]
        public async Task SingleFailingChatIsSkippedAndOthersStillLoad()
        {
            var ids = new long[] { 11, 22, 33 };

            var result = await TelegramChatsLoader.LoadAsync(
                ids,
                id => id == 22 ? LoadThrow(id) : LoadOk(id));

            Assert.Equal(new long[] { 11, 33 }, result.Loaded.Select(c => (long)c));
            Assert.Equal(new long[] { 22 }, result.FailedIds);
            Assert.False(result.AllSucceeded);
        }

        [Fact]
        public async Task MiddleFailureDoesNotLoseLaterChats()
        {
            var ids = Enumerable.Range(1, 10).Select(i => (long)i).ToArray();

            var result = await TelegramChatsLoader.LoadAsync(
                ids,
                id => id == 5 ? LoadThrow(id) : LoadOk(id));

            Assert.Equal(9, result.Loaded.Count);
            Assert.Equal(new long[] { 5 }, result.FailedIds);
            Assert.Equal(ids.Where(i => i != 5), result.Loaded.Select(c => (long)c));
        }

        [Fact]
        public async Task AllFailuresYieldEmptyLoadAndEveryIdFailed()
        {
            var ids = new long[] { 7, 8, 9 };

            var result = await TelegramChatsLoader.LoadAsync(ids, id => LoadThrow(id));

            Assert.Empty(result.Loaded);
            Assert.Equal(ids, result.FailedIds);
            Assert.False(result.AllSucceeded);
        }

        [Fact]
        public async Task EmptyIdListSucceedsWithNoCalls()
        {
            int calls = 0;
            var result = await TelegramChatsLoader.LoadAsync(
                new long[0],
                id => { calls++; return Task.FromResult(id); });

            Assert.Empty(result.Loaded);
            Assert.Empty(result.FailedIds);
            Assert.Equal(0, calls);
            Assert.False(result.HadAnything);
        }

        [Fact]
        public async Task AbortedRefreshThrowsAndLoadsNothingApplied()
        {
            var ids = new long[] { 1, 2, 3, 4 };
            var abortedAfter = 2;
            int loaded = 0;

            await Assert.ThrowsAsync<OperationCanceledException>(() => TelegramChatsLoader.LoadAsync(
                ids,
                id => { loaded++; return LoadOk(id); },
                () => loaded >= abortedAfter));

            Assert.Equal(abortedAfter, loaded);
        }

        [Fact]
        public async Task LoadChatIsCalledExactlyOncePerId()
        {
            var ids = new long[] { 1, 2, 3 };
            var seen = new List<long>();

            await TelegramChatsLoader.LoadAsync(ids, id =>
            {
                seen.Add(id);
                return LoadOk(id);
            });

            Assert.Equal(ids, seen);
        }

        [Fact]
        public async Task AnyExceptionTypePerChatIsTreatedAsFailure()
        {
            var ids = new long[] { 1, 2, 3 };

            var result = await TelegramChatsLoader.LoadAsync(
                ids,
                id => id switch
                {
                    1 => Task.FromException<int>(new ObjectDisposedException("db")),
                    2 => Task.FromException<int>(new TimeoutException()),
                    _ => LoadOk(id),
                });

            Assert.Equal(new[] { 3 }, result.Loaded);
            Assert.Equal(new long[] { 1, 2 }, result.FailedIds);
        }

        [Fact]
        public async Task NullArgumentsThrow()
        {
            await Assert.ThrowsAsync<ArgumentNullException>(() => TelegramChatsLoader.LoadAsync<int>(null, LoadOk));
            await Assert.ThrowsAsync<ArgumentNullException>(() => TelegramChatsLoader.LoadAsync<int>(new long[0], null));
        }
    }
}