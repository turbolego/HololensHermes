using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class RelayHttpIntegrationTests
    {
        [Fact]
        public async Task TextTurnRoundTripsOverLocalTls()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5));
            using var certificate = new X509Certificate2(generated.Export(X509ContentType.Pfx), (string)null, X509KeyStorageFlags.DefaultKeySet);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var id = Guid.NewGuid();
                var server = ServeOnceAsync(listener, certificate, id, timeout.Token);
                using var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    UseProxy = false,
                    ServerCertificateCustomValidationCallback = (message, cert, chain, errors) =>
                        cert != null && cert.GetCertHashString() == certificate.GetCertHashString()
                };
                using var http = new HttpClient(handler);
                using var relay = new TelegramService(new Uri("https://localhost:" + port), "fixture-token", http);
                var responseTask = relay.SendTextAsync(id, "hello over TLS", timeout.Token);
                var received = await server;
                var response = await responseTask;
                Assert.Equal("fixture reply", response.Text);
                Assert.Contains("POST /v1/turns HTTP/1.1", received);
                Assert.Contains("Authorization: Bearer fixture-token", received, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"correlationId\":\"" + id + "\"", received);
                Assert.Contains("\"text\":\"hello over TLS\"", received);
            }
            finally
            {
                listener.Stop();
            }
        }

        private static async Task<string> ServeOnceAsync(TcpListener listener, X509Certificate2 certificate, Guid id, CancellationToken ct)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            using var stream = new SslStream(client.GetStream(), false);
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, ct);
            using var header = new MemoryStream();
            var one = new byte[1];
            while (true)
            {
                if (await stream.ReadAsync(one, ct) == 0) throw new IOException("Incomplete HTTP headers.");
                header.WriteByte(one[0]);
                if (header.Length > 16384) throw new IOException("HTTP headers exceeded fixture limit.");
                var data = header.GetBuffer();
                var n = (int)header.Length;
                if (n >= 4 && data[n - 4] == 13 && data[n - 3] == 10 && data[n - 2] == 13 && data[n - 1] == 10) break;
            }
            var headers = Encoding.ASCII.GetString(header.ToArray());
            int length = -1;
            foreach (var line in headers.Split(new[] { "\r\n" }, StringSplitOptions.None))
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = int.Parse(line.Substring("Content-Length:".Length).Trim());
            if (length < 0 || length > 16384) throw new IOException("Unexpected fixture request length.");
            var body = new byte[length];
            int offset = 0;
            while (offset < body.Length)
            {
                int count = await stream.ReadAsync(body.AsMemory(offset), ct);
                if (count == 0) throw new IOException("Incomplete HTTP body.");
                offset += count;
            }
            var json = "{\"correlationId\":\"" + id + "\",\"status\":\"success\",\"text\":\"fixture reply\"}";
            var bytes = Encoding.UTF8.GetBytes(json);
            var replyHeader = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " +
                bytes.Length + "\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(replyHeader, ct);
            await stream.WriteAsync(bytes, ct);
            await stream.FlushAsync(ct);
            return headers + Encoding.UTF8.GetString(body);
        }
    }
}
