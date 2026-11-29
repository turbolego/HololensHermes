using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Relay;
using Xunit;

namespace HololensHermes.Tests
{
    public class TelegramPairingPollerTests
    {
        private sealed class Handler : HttpMessageHandler
        {
            public string Json { get; set; }
            public Uri LastUri { get; private set; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                LastUri = request.RequestUri;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent(Json, Encoding.UTF8, "application/json") });
            }
        }

        [Fact]
        public async Task ClaimsVerifiedPrivateStartAndAdvancesOffset()
        {
            var registry = new PairingRegistry("HermesTestBot");
            var ticket = registry.Create();
            var handler = new Handler { Json = "{\"ok\":true,\"result\":[{\"update_id\":5,\"message\":{" +
                "\"text\":\"/start " + ticket.Code + "\",\"chat\":{\"id\":123,\"type\":\"private\"},\"from\":{\"id\":123}}}]}" };
            using var http = new HttpClient(handler);
            var poller = new TelegramPairingPoller(registry, http, "12345:test_token");
            await poller.PollOnceAsync(CancellationToken.None);
            Assert.Equal(123, registry.ChatId);
            await poller.PollOnceAsync(CancellationToken.None);
            Assert.Contains("offset=6", handler.LastUri.Query);
        }

        [Theory]
        [InlineData("group", 123, 123)]
        [InlineData("private", 123, 456)]
        public async Task RejectsGroupAndDifferentSender(string type, long chat, long sender)
        {
            var registry = new PairingRegistry("HermesTestBot");
            var ticket = registry.Create();
            var handler = new Handler { Json = "{\"ok\":true,\"result\":[{\"update_id\":1,\"message\":{" +
                "\"text\":\"/start " + ticket.Code + "\",\"chat\":{\"id\":" + chat + ",\"type\":\"" + type +
                "\"},\"from\":{\"id\":" + sender + "}}}]}" };
            using var http = new HttpClient(handler);
            await new TelegramPairingPoller(registry, http, "12345:test_token").PollOnceAsync(CancellationToken.None);
            Assert.Null(registry.ChatId);
        }

        [Fact]
        public async Task DoesNotAcknowledgeUnhandledConversationMessages()
        {
            var registry = new PairingRegistry("HermesTestBot");
            var handler = new Handler { Json = "{\"ok\":true,\"result\":[{\"update_id\":5,\"message\":{" +
                "\"text\":\"hello\",\"chat\":{\"id\":123,\"type\":\"private\"},\"from\":{\"id\":123}}}]}" };
            using var http = new HttpClient(handler);
            var poller = new TelegramPairingPoller(registry, http, "12345:test_token");
            await Assert.ThrowsAsync<InvalidOperationException>(() => poller.PollOnceAsync(CancellationToken.None));
            await Assert.ThrowsAsync<InvalidOperationException>(() => poller.PollOnceAsync(CancellationToken.None));
            Assert.Contains("offset=0", handler.LastUri.Query);
        }
    }
}
