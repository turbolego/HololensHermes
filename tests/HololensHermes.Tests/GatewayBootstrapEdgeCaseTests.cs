using System;
using System.IO;
using System.Text.Json;
using HololensHermes.GatewayProbe;
using Xunit;

namespace HololensHermes.Tests
{
    public class GatewayBootstrapEdgeCaseTests
    {
        private static string ValidJson(string host = "127.0.0.1")
        {
            return JsonSerializer.Serialize(new
            {
                url = $"ws://{host}/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "valid-ticket-123",
                protocols = new[]
                {
                    GatewayBootstrap.Protocol,
                    "hermes-gateway-ticket.valid-ticket-123"
                },
                endpoint = new
                {
                    profile_id = "default",
                    instance_id = "instance-1",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
        }

        [Fact]
        public void Parse_ValidResponse_ReturnsBootstrap()
        {
            var bootstrap = GatewayBootstrap.Parse(ValidJson());
            Assert.NotNull(bootstrap);
            Assert.Equal("default", bootstrap.ProfileId);
            Assert.Equal("instance-1", bootstrap.InstanceId);
        }

        [Fact]
        public void Parse_WssScheme_IsAccepted()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "wss://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            var bootstrap = GatewayBootstrap.Parse(json);
            Assert.Equal("wss", bootstrap.Url.Scheme);
        }

        [Fact]
        public void Parse_HttpUrl_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "http://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_NonLoopbackHost_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://192.168.1.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_LocaleHost_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://localhost/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            // localhost is not an IP address, so IsLoopback returns false
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Theory]
        [InlineData("/api/other")]
        [InlineData("/other/ws")]
        [InlineData("/")]
        [InlineData("/")]
        public void Parse_WrongPath_IsRejected(string path)
        {
            var json = JsonSerializer.Serialize(new
            {
                url = $"ws://127.0.0.1{path}",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_UrlWithQuery_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws?x=1",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_UrlWithFragment_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws#section",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_WrongProtocol_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = "wrong-protocol",
                ticket = "t",
                protocols = new[] { "wrong-protocol", "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_ProtocolsNotMatchingTicket_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "actual-ticket",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.different-ticket" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_TooManyProtocols_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[]
                {
                    GatewayBootstrap.Protocol,
                    "hermes-gateway-ticket.t",
                    "extra-protocol"
                },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_WrongRevision_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = "deadbeef"
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_CaseInsensitiveRevision_IsAccepted()
        {
            var revision = GatewayBootstrap.SupportedRevision.ToUpperInvariant();
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = revision
                }
            });
            var bootstrap = GatewayBootstrap.Parse(json);
            Assert.NotNull(bootstrap);
            Assert.Equal(GatewayBootstrap.SupportedRevision, bootstrap.Endpoint.CodeSha, StringComparer.OrdinalIgnoreCase);
        }

        [Fact]
        public void Parse_MissingUrl_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_MissingProtocol_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_MissingTicket_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_MissingEndpoint_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_EmptyProfileId_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "",
                    instance_id = "i",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_EmptyInstanceId_IsRejected()
        {
            var json = JsonSerializer.Serialize(new
            {
                url = "ws://127.0.0.1/api/ws",
                protocol = GatewayBootstrap.Protocol,
                ticket = "t",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.t" },
                endpoint = new
                {
                    profile_id = "p",
                    instance_id = "",
                    code_sha = GatewayBootstrap.SupportedRevision
                }
            });
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
        }

        [Fact]
        public void Parse_NonObjectRoot_IsRejected()
        {
            Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse("[1,2,3]"));
        }

        [Fact]
        public void Parse_NullJson_IsRejected()
        {
            Assert.ThrowsAny<Exception>(() => GatewayBootstrap.Parse(null));
        }
    }
}