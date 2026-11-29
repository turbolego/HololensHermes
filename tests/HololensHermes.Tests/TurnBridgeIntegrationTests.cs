using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Relay;
using HololensHermes.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace HololensHermes.Tests
{
    public class TurnBridgeIntegrationTests
    {
        private const string DeviceToken = "test-device-token-0123456789-abcdefgh";
        private const string AgentToken = "test-agent-token";
        private static readonly byte[] Png = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };

        private sealed class AgentFixture : HttpMessageHandler
        {
            public readonly Guid ImageId = Guid.NewGuid();
            public string Authorization;
            public string ChatId;
            public string LastType;
            public byte[] LastMedia;
            public int Calls;
            public bool InvalidCorrelation;
            public TaskCompletionSource<bool> Started;
            public TaskCompletionSource<bool> Release;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Calls++;
                Authorization = request.Headers.Authorization?.ToString();
                ChatId = request.Headers.GetValues("X-Hermes-Telegram-Chat-Id").Single();
                if (request.Method == HttpMethod.Get)
                {
                    var image = new ByteArrayContent(Png);
                    image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = image };
                }
                var parts = (MultipartFormDataContent)request.Content;
                var metadata = parts.Single(p => p.Headers.ContentDisposition.Name.Trim('"') == "metadata");
                using var document = JsonDocument.Parse(await metadata.ReadAsStringAsync(cancellationToken));
                var root = document.RootElement;
                LastType = root.GetProperty("type").GetString();
                var media = parts.SingleOrDefault(p => p.Headers.ContentDisposition.Name.Trim('"') == "media");
                LastMedia = media == null ? null : await media.ReadAsByteArrayAsync(cancellationToken);
                if (Started != null)
                {
                    Started.TrySetResult(true);
                    await Release.Task.WaitAsync(cancellationToken);
                }
                var response = JsonSerializer.Serialize(new
                {
                    correlationId = InvalidCorrelation ? Guid.NewGuid().ToString("D") : root.GetProperty("correlationId").GetString(),
                    status = "success",
                    text = "agent response",
                    imageId = ImageId.ToString("D"),
                    imageType = "image/png"
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent(response, Encoding.UTF8, "application/json") };
            }
        }

        [Fact]
        public async Task PairedDeviceCanSendBoundedTurnsAndRetrieveAuthorizedImages()
        {
            using var rsa = RSA.Create(2048);
            var certificateRequest = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var generated = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5));
            using var certificate = new X509Certificate2(generated.Export(X509ContentType.Pfx), (string)null, X509KeyStorageFlags.DefaultKeySet);
            using var agent = new AgentFixture();
            var app = RelayApplication.Build(Array.Empty<string>(), builder =>
            {
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Relay:DeviceToken"] = DeviceToken,
                    ["Relay:BotUsername"] = "HermesTestBot",
                    ["Relay:AgentBaseAddress"] = "https://agent.example.test",
                    ["Relay:AgentToken"] = AgentToken
                });
                builder.Logging.ClearProviders();
                builder.WebHost.ConfigureKestrel(options =>
                    options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
            }, agentHandler: agent);
            try
            {
                await app.StartAsync();
                var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
                var address = Assert.Single(addresses.Addresses);
                using var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    UseProxy = false,
                    ServerCertificateCustomValidationCallback = (request, cert, chain, errors) =>
                        cert != null && cert.GetCertHashString() == certificate.GetCertHashString()
                };
                using var http = new HttpClient(handler) { BaseAddress = new Uri(address) };
                using var relay = new TelegramService(new Uri(address), DeviceToken, http);
                var unpaired = await Assert.ThrowsAsync<RelayException>(
                    () => relay.SendTextAsync(Guid.NewGuid(), "hello", CancellationToken.None));
                Assert.Equal(HttpStatusCode.Conflict, unpaired.StatusCode);
                Assert.Equal(0, agent.Calls);

                var registry = app.Services.GetRequiredService<PairingRegistry>();
                var ticket = registry.Create();
                Assert.True(registry.TryClaim(ticket.Code, 123, 123, true));

                var correlationId = Guid.NewGuid();
                var result = await relay.SendTextAsync(correlationId, "hello", CancellationToken.None);
                Assert.Equal(correlationId.ToString("D"), result.CorrelationId);
                Assert.Equal("agent response", result.Text);
                Assert.Equal("text", agent.LastType);
                Assert.Equal("Bearer " + AgentToken, agent.Authorization);
                Assert.Equal("123", agent.ChatId);
                Assert.Equal(Png, await relay.DownloadImageAsync(result.ImageId, result.ImageType, CancellationToken.None));

                byte[] jpeg = { 0xff, 0xd8, 0xff, 0x00 };
                await relay.SendPhotoAsync(Guid.NewGuid(), jpeg, CancellationToken.None);
                Assert.Equal("photo", agent.LastType);
                Assert.Equal(jpeg, agent.LastMedia);
                byte[] audio = { 0, 0, 0, 12, (byte)'f', (byte)'t', (byte)'y', (byte)'p' };
                await relay.SendVoiceAsync(Guid.NewGuid(), audio, CancellationToken.None);
                Assert.Equal("voice", agent.LastType);
                Assert.Equal(audio, agent.LastMedia);
                var maxVoice = new byte[TelegramService.MaxVoiceBytes];
                Array.Copy(audio, maxVoice, audio.Length);
                await relay.SendVoiceAsync(Guid.NewGuid(), maxVoice, CancellationToken.None);
                Assert.Equal(TelegramService.MaxVoiceBytes, agent.LastMedia.Length);

                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DeviceToken);
                using var unknownImage = await http.GetAsync("/v1/media/" + Guid.NewGuid().ToString("D"));
                Assert.Equal(HttpStatusCode.NotFound, unknownImage.StatusCode);
                var beforeInvalid = agent.Calls;
                using var invalid = new MultipartFormDataContent();
                invalid.Add(new StringContent("{\"correlationId\":\"" + Guid.NewGuid().ToString("D") +
                    "\",\"type\":\"photo\",\"mediaType\":\"image/jpeg\",\"mediaBytes\":999}",
                    Encoding.UTF8, "application/json"), "metadata");
                var attachment = new ByteArrayContent(jpeg);
                attachment.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                invalid.Add(attachment, "media", "photo.jpg");
                using var rejected = await http.PostAsync("/v1/turns", invalid);
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
                Assert.Equal(beforeInvalid, agent.Calls);

                var maxPhoto = new byte[TelegramService.MaxPhotoBytes];
                Array.Copy(jpeg, maxPhoto, jpeg.Length);
                await relay.SendPhotoAsync(Guid.NewGuid(), maxPhoto, CancellationToken.None);
                Assert.Equal(TelegramService.MaxPhotoBytes, agent.LastMedia.Length);
                var oversizedVoice = new byte[TelegramService.MaxVoiceBytes + 1];
                Array.Copy(audio, oversizedVoice, audio.Length);
                using var oversized = new MultipartFormDataContent();
                oversized.Add(new StringContent("{\"correlationId\":\"" + Guid.NewGuid().ToString("D") +
                    "\",\"type\":\"voice\",\"mediaType\":\"audio/mp4\",\"mediaBytes\":" + oversizedVoice.Length + "}",
                    Encoding.UTF8, "application/json"), "metadata");
                var oversizedAttachment = new ByteArrayContent(oversizedVoice);
                oversizedAttachment.Headers.ContentType = new MediaTypeHeaderValue("audio/mp4");
                oversized.Add(oversizedAttachment, "media", "voice.m4a");
                beforeInvalid = agent.Calls;
                using var oversizedResult = await http.PostAsync("/v1/turns", oversized);
                Assert.Equal(HttpStatusCode.BadRequest, oversizedResult.StatusCode);
                Assert.Equal(beforeInvalid, agent.Calls);

                agent.InvalidCorrelation = true;
                var badAgent = await Assert.ThrowsAsync<RelayException>(
                    () => relay.SendTextAsync(Guid.NewGuid(), "hello", CancellationToken.None));
                Assert.Equal(HttpStatusCode.BadGateway, badAgent.StatusCode);

                agent.InvalidCorrelation = false;
                agent.Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                agent.Release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var pendingTurn = relay.SendTextAsync(Guid.NewGuid(), "pending", CancellationToken.None);
                await agent.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                ticket = registry.Create();
                Assert.True(registry.TryClaim(ticket.Code, 123, 123, true));
                agent.Release.SetResult(true);
                var staleTurn = await Assert.ThrowsAsync<RelayException>(() => pendingTurn);
                Assert.Equal(HttpStatusCode.Conflict, staleTurn.StatusCode);
                using var otherPairingImage = await http.GetAsync("/v1/media/" + agent.ImageId.ToString("D"));
                Assert.Equal(HttpStatusCode.NotFound, otherPairingImage.StatusCode);
            }
            finally
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
        }
    }
}
