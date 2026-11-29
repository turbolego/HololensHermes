using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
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
    public class PairingRelayIntegrationTests
    {
        private const string DeviceToken = "test-device-token-0123456789-abcdefgh";

        private sealed class TelegramFixture : HttpMessageHandler
        {
            public Channel<string> Updates { get; } = Channel.CreateUnbounded<string>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                var body = await Updates.Reader.ReadAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            }
        }

        [Fact]
        public async Task PairsThroughAuthenticatedHttpsAndFakeTelegram()
        {
            using var rsa = RSA.Create(2048);
            var certificateRequest = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var generated = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5));
            using var certificate = new X509Certificate2(generated.Export(X509ContentType.Pfx), (string)null, X509KeyStorageFlags.DefaultKeySet);
            using var telegram = new TelegramFixture();
            var app = RelayApplication.Build(Array.Empty<string>(), builder =>
            {
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Relay:DeviceToken"] = DeviceToken,
                    ["Relay:BotUsername"] = "HermesTestBot",
                    ["Relay:BotToken"] = "12345:fixture",
                    ["Relay:EnablePolling"] = "true"
                });
                builder.Logging.ClearProviders();
                builder.WebHost.ConfigureKestrel(options =>
                {
                    options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate));
                    options.Listen(IPAddress.Loopback, 0);
                });
            }, telegram);
            try
            {
                await app.StartAsync();
                var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
                var address = Assert.Single(addresses.Addresses, value => value.StartsWith("https://", StringComparison.Ordinal));
                var insecureAddress = Assert.Single(addresses.Addresses, value => value.StartsWith("http://", StringComparison.Ordinal));
                using var insecureHttp = new HttpClient(new HttpClientHandler { UseProxy = false });
                using var insecureResponse = await insecureHttp.GetAsync(insecureAddress + "/openapi/v1.json");
                Assert.Equal(HttpStatusCode.BadRequest, insecureResponse.StatusCode);
                using var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    UseProxy = false,
                    ServerCertificateCustomValidationCallback = (request, cert, chain, errors) =>
                        cert != null && cert.GetCertHashString() == certificate.GetCertHashString()
                };
                using var http = new HttpClient(handler) { BaseAddress = new Uri(address) };
                using var rejected = await http.PostAsync("/v1/pairings", new StringContent("{}"));
                Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
                using var relay = new TelegramService(new Uri(address), DeviceToken, http);
                var pairing = await relay.CreatePairingAsync(CancellationToken.None);
                Assert.Equal("pending", (await relay.GetPairingStatusAsync(pairing.PairingId, CancellationToken.None)).Status);
                var update = "{\"ok\":true,\"result\":[{\"update_id\":1,\"message\":{" +
                    "\"text\":\"/start " + pairing.Code + "\",\"chat\":{\"id\":123,\"type\":\"private\"},\"from\":{\"id\":123}}}]}";
                await telegram.Updates.Writer.WriteAsync(update);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                RelayPairingStatus status;
                do
                {
                    status = await relay.GetPairingStatusAsync(pairing.PairingId, timeout.Token);
                    if (status.Status != "paired") await Task.Delay(20, timeout.Token);
                } while (status.Status != "paired");
                Assert.Equal(123, app.Services.GetRequiredService<PairingRegistry>().ChatId);
                var unavailable = await Assert.ThrowsAsync<RelayException>(() => relay.SendTextAsync(Guid.NewGuid(), "hello", timeout.Token));
                Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
                using var specRequest = new HttpRequestMessage(HttpMethod.Get, "/openapi/v1.json");
                specRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", DeviceToken);
                using var spec = await http.SendAsync(specRequest, timeout.Token);
                using var openApi = JsonDocument.Parse(await spec.Content.ReadAsStringAsync(timeout.Token));
                Assert.Equal("3.0.3", openApi.RootElement.GetProperty("openapi").GetString());
                var multipart = openApi.RootElement.GetProperty("paths").GetProperty("/v1/turns")
                    .GetProperty("post").GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data");
                Assert.Equal("application/json", multipart.GetProperty("encoding").GetProperty("metadata").GetProperty("contentType").GetString());
            }
            finally
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
        }
    }
}
