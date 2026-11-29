using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class RelayClientTests
    {
        private sealed class Handler : HttpMessageHandler
        {
            public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Respond(request, cancellationToken);
        }

        private sealed class UnknownLengthStream : MemoryStream
        {
            public UnknownLengthStream(byte[] bytes) : base(bytes) { }
            public override bool CanSeek => false;
        }

        [Theory]
        [InlineData("text")]
        [InlineData("photo")]
        [InlineData("voice")]
        public async Task SendsAuthenticatedMultipartTurn(string type)
        {
            var id = Guid.NewGuid();
            var handler = new Handler
            {
                Respond = async (request, token) =>
                {
                    Assert.Equal("https://relay.example/base/v1/turns", request.RequestUri.AbsoluteUri);
                    Assert.Equal("Bearer", request.Headers.Authorization.Scheme);
                    Assert.Equal("device-token", request.Headers.Authorization.Parameter);
                    Assert.StartsWith("multipart/form-data", request.Content.Headers.ContentType.ToString());
                    var body = await request.Content.ReadAsStringAsync();
                    Assert.Contains("\"correlationId\":\"" + id.ToString("D") + "\"", body);
                    Assert.Contains("\"type\":\"" + type + "\"", body);
                    if (type == "text") Assert.Contains("\"text\":\"hello\"", body);
                    else
                    {
                        Assert.Contains("name=media", body);
                        Assert.Contains(type == "photo" ? "image/jpeg" : "audio/mp4", body);
                        Assert.Contains("\"mediaBytes\":3", body);
                    }
                    return Json("{\"correlationId\":\"" + id.ToString("D") + "\",\"status\":\"success\",\"text\":\"reply\"}");
                }
            };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example/base"), "device-token", http);
            var result = type == "text"
                ? await relay.SendTextAsync(id, "hello", CancellationToken.None)
                : type == "photo"
                    ? await relay.SendPhotoAsync(id, new byte[] { 1, 2, 3 }, CancellationToken.None)
                    : await relay.SendVoiceAsync(id, new byte[] { 1, 2, 3 }, CancellationToken.None);
            Assert.Equal("reply", result.Text);
        }

        [Fact]
        public async Task ReturnsExplicitRelayError()
        {
            var id = Guid.NewGuid();
            var handler = new Handler { Respond = (request, token) => Task.FromResult(Json(
                "{\"correlationId\":\"" + id + "\",\"status\":\"error\",\"errorCode\":\"not_paired\"}")) };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            Assert.Equal("not_paired", (await relay.SendTextAsync(id, "hi", CancellationToken.None)).ErrorCode);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("not json")]
        [InlineData("{\"correlationId\":\"00000000-0000-0000-0000-000000000001\",\"status\":\"success\",\"text\":\"reply\"}")]
        public async Task RejectsMalformedOrMismatchedResponses(string body)
        {
            var handler = new Handler { Respond = (request, token) => Task.FromResult(Json(body)) };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            await Assert.ThrowsAsync<RelayException>(() => relay.SendTextAsync(Guid.NewGuid(), "hi", CancellationToken.None));
        }

        [Fact]
        public async Task RejectsHttpErrorsAndOversizedResponses()
        {
            var handler = new Handler { Respond = (request, token) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)) };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            var error = await Assert.ThrowsAsync<RelayException>(() => relay.SendTextAsync(Guid.NewGuid(), "hi", CancellationToken.None));
            Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
            handler.Respond = (request, token) => Task.FromResult(Json(new string('x', 65537)));
            await Assert.ThrowsAsync<RelayException>(() => relay.SendTextAsync(Guid.NewGuid(), "hi", CancellationToken.None));
        }

        [Fact]
        public async Task RejectsInvalidInputBeforeSending()
        {
            var handler = new Handler { Respond = (request, token) => throw new Exception("Unexpected request") };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            Assert.Throws<ArgumentException>(() => new TelegramService(new Uri("http://relay.example"), "token", http));
            Assert.Throws<ArgumentException>(() => new TelegramService(new Uri("https://relay.example"), "bad\ttoken", http));
            await Assert.ThrowsAsync<ArgumentException>(() => relay.SendTextAsync(Guid.NewGuid(), new string('x', 4097), CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => relay.SendPhotoAsync(Guid.NewGuid(), new byte[TelegramService.MaxPhotoBytes + 1], CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => relay.SendVoiceAsync(Guid.NewGuid(), Array.Empty<byte>(), CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => relay.SendTextAsync(Guid.Empty, "hi", CancellationToken.None));
        }

        [Fact]
        public async Task RejectsOversizedResponseWithoutContentLength()
        {
            var handler = new Handler { Respond = (request, token) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StreamContent(new UnknownLengthStream(new byte[65537])) }) };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            await Assert.ThrowsAsync<RelayException>(() => relay.SendTextAsync(Guid.NewGuid(), "hi", CancellationToken.None));
        }

        [Fact]
        public async Task PropagatesCancellation()
        {
            var handler = new Handler { Respond = async (request, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return Json("");
            } };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => relay.SendTextAsync(Guid.NewGuid(), "hi", cts.Token));
        }

        [Fact]
        public async Task DownloadsImageOnlyFromRelayWithMatchingContentType()
        {
            var imageId = Guid.NewGuid().ToString();
            var png = new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };
            var handler = new Handler { Respond = (request, token) =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("https://relay.example/base/v1/media/" + imageId, request.RequestUri.AbsoluteUri);
                Assert.Equal("device-token", request.Headers.Authorization.Parameter);
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png) };
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return Task.FromResult(response);
            } };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example/base"), "device-token", http);
            Assert.Equal(png, await relay.DownloadImageAsync(imageId, "image/png", CancellationToken.None));
            await Assert.ThrowsAsync<RelayException>(() => relay.DownloadImageAsync(imageId, "image/jpeg", CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => relay.DownloadImageAsync("https://elsewhere.example/image", "image/png", CancellationToken.None));
        }

        [Fact]
        public async Task AcceptsImageOnlyReplyWithValidMetadata()
        {
            var id = Guid.NewGuid();
            var imageId = Guid.NewGuid();
            var handler = new Handler { Respond = (request, token) => Task.FromResult(Json(
                "{\"correlationId\":\"" + id + "\",\"status\":\"success\",\"imageId\":\"" +
                imageId + "\",\"imageType\":\"image/png\"}")) };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            var result = await relay.SendTextAsync(id, "image", CancellationToken.None);
            Assert.Equal(imageId.ToString(), result.ImageId);
            Assert.Equal("image/png", result.ImageType);
        }

        [Fact]
        public async Task CreatesAndChecksAuthenticatedPairing()
        {
            var id = Guid.NewGuid().ToString();
            var code = new string('a', 32);
            var expires = DateTimeOffset.UtcNow.AddMinutes(5).ToString("O");
            var handler = new Handler { Respond = (request, token) =>
            {
                Assert.Equal("device-token", request.Headers.Authorization.Parameter);
                if (request.Method == HttpMethod.Post)
                {
                    Assert.Equal("https://relay.example/base/v1/pairings", request.RequestUri.AbsoluteUri);
                    return Task.FromResult(Json("{\"pairingId\":\"" + id + "\",\"botUsername\":\"HermesTestBot\",\"code\":\"" +
                        code + "\",\"expiresAt\":\"" + expires + "\"}"));
                }
                Assert.Equal("https://relay.example/base/v1/pairings/" + id, request.RequestUri.AbsoluteUri);
                return Task.FromResult(Json("{\"pairingId\":\"" + id + "\",\"status\":\"paired\"}"));
            } };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example/base"), "device-token", http);
            var pairing = await relay.CreatePairingAsync(CancellationToken.None);
            Assert.Equal(code, pairing.Code);
            Assert.Equal("paired", (await relay.GetPairingStatusAsync(pairing.PairingId, CancellationToken.None)).Status);
        }

        [Theory]
        [InlineData("../badbot", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
        [InlineData("HermesTestBot", "short")]
        [InlineData("HermesTestBot", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/")]
        public async Task RejectsUnsafePairingLinks(string username, string code)
        {
            var id = Guid.NewGuid();
            var expires = DateTimeOffset.UtcNow.AddMinutes(5).ToString("O");
            var handler = new Handler { Respond = (request, token) => Task.FromResult(Json(
                "{\"pairingId\":\"" + id + "\",\"botUsername\":\"" + username + "\",\"code\":\"" +
                code + "\",\"expiresAt\":\"" + expires + "\"}")) };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            await Assert.ThrowsAsync<RelayException>(() => relay.CreatePairingAsync(CancellationToken.None));
        }

        [Fact]
        public async Task RejectsExpiredPairingAndMismatchedStatus()
        {
            var id = Guid.NewGuid().ToString();
            var handler = new Handler { Respond = (request, token) => Task.FromResult(Json(
                request.Method == HttpMethod.Post
                    ? "{\"pairingId\":\"" + id + "\",\"botUsername\":\"HermesTestBot\",\"code\":\"" +
                        new string('a', 32) + "\",\"expiresAt\":\"" + DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O") + "\"}"
                    : "{\"pairingId\":\"" + Guid.NewGuid() + "\",\"status\":\"paired\"}")) };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            await Assert.ThrowsAsync<RelayException>(() => relay.CreatePairingAsync(CancellationToken.None));
            await Assert.ThrowsAsync<RelayException>(() => relay.GetPairingStatusAsync(id, CancellationToken.None));
        }

        [Fact]
        public async Task RejectsOversizedImageAndInvalidImageMetadata()
        {
            var id = Guid.NewGuid();
            var imageId = Guid.NewGuid();
            var handler = new Handler { Respond = (request, token) =>
            {
                if (request.Method == HttpMethod.Post)
                    return Task.FromResult(Json("{\"correlationId\":\"" + id + "\",\"status\":\"success\",\"imageId\":\"" +
                        imageId + "\",\"imageType\":\"image/svg+xml\"}"));
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new ByteArrayContent(new byte[TelegramService.MaxReplyImageBytes + 1]) };
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return Task.FromResult(response);
            } };
            using var http = new HttpClient(handler);
            using var relay = new TelegramService(new Uri("https://relay.example"), "token", http);
            await Assert.ThrowsAsync<RelayException>(() => relay.SendTextAsync(id, "hi", CancellationToken.None));
            await Assert.ThrowsAsync<RelayException>(() => relay.DownloadImageAsync(imageId.ToString(), "image/png", CancellationToken.None));
        }

        private static HttpResponseMessage Json(string body)
            => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
