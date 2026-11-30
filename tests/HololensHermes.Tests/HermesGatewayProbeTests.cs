using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.GatewayProbe;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HololensHermes.Tests;

public class HermesGatewayProbeTests
{
    [Theory]
    [InlineData("ws://192.0.2.1:42/api/ws", GatewayBootstrap.SupportedRevision, "ticket")]
    [InlineData("ws://localhost:42/api/ws", GatewayBootstrap.SupportedRevision, "ticket")]
    [InlineData("ws://127.0.0.1:42/api/ws?ticket=secret", GatewayBootstrap.SupportedRevision, "ticket")]
    [InlineData("ws://user@127.0.0.1:42/api/ws", GatewayBootstrap.SupportedRevision, "ticket")]
    [InlineData("ws://127.0.0.1:42/api/ws", "different", "ticket")]
    [InlineData("ws://127.0.0.1:42/api/ws", GatewayBootstrap.SupportedRevision, "other")]
    public void BootstrapRejectsRemoteOrInconsistentMetadata(string url, string revision, string ticket)
    {
        var json = JsonSerializer.Serialize(new
        {
            url, protocol = GatewayBootstrap.Protocol, ticket,
            protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.ticket" },
            endpoint = new { profile_id = "profile", instance_id = "instance", code_sha = revision }
        });
        Assert.Throws<InvalidDataException>(() => GatewayBootstrap.Parse(json));
    }

    [Fact]
    public async Task ListsAllPagesAndCorrelatesEventsBeforeReceipt()
    {
        await using var server = await FakeGateway.StartAsync(async (socket, request) =>
        {
            var method = request.GetProperty("method").GetString();
            var parameters = request.GetProperty("params");
            switch (method)
            {
                case "runtime.describe":
                    await Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
                    break;
                case "session.list":
                    var scope = parameters.GetProperty("scope").GetString();
                    var cursor = parameters.TryGetProperty("cursor", out var value) ? value.GetString() : null;
                    if (scope == "live")
                        await Reply(socket, request, new { scope, sessions = new[] { Row("live", "telegram"), Row("local", "cli") } });
                    else if (cursor == null)
                        await Reply(socket, request, new { scope, sessions = new[] { Row("live", "telegram") }, next_cursor = "page-2" });
                    else
                        await Reply(socket, request, new { scope, sessions = new[] { Row("stored", "telegram") }, next_cursor = (string)null });
                    break;
                case "session.resume":
                    Assert.True(parameters.GetProperty("omit_messages").GetBoolean());
                    await Reply(socket, request, new { session_id = "stored", subscription_id = "sub", message_count = 0, messages = Array.Empty<object>(), info = new { source = "telegram", profile_id = "profile" } });
                    break;
                case "prompt.submit":
                    Assert.False(parameters.TryGetProperty("submission_id", out _));
                    Assert.True(Guid.TryParse(parameters.GetProperty("input_id").GetString(), out _));
                    await Event(socket, "stored", "other", "message.delta", new { text = "wrong" });
                    await Event(socket, "another-session", "ours", "message.delta", new { text = "wrong" });
                    await Event(socket, "stored", "ours", "message.delta", new { text = "first " });
                    await Event(socket, "stored", "ours", "message.complete", new { text = "first reply", status = "complete" });
                    await Reply(socket, request, new { admission_id = "ours", status = "started", @ref = new { session_id = "stored", profile_id = "profile" } });
                    break;
                case "session.detach":
                    await Reply(socket, request, new { detached = true });
                    break;
                default: throw new InvalidOperationException("Unexpected gateway method: " + method);
            }
        });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var client = new GatewayClient();
        await client.ConnectAsync(server.Bootstrap(), cancellation.Token);
        var sessions = await client.ListTelegramSessionsAsync(cancellation.Token);
        Assert.Equal(new[] { "live", "stored" }, sessions.Select(row => row.Id));
        var snapshot = await client.ResumeAsync("stored", false, cancellation.Token);
        var output = new StringBuilder();
        await client.SubmitAsync("stored", "hello", text => output.Append(text), cancellation.Token);
        Assert.Equal("first reply", output.ToString());
        await client.DetachAsync("stored", snapshot.GetProperty("subscription_id").GetString(), cancellation.Token);
        Assert.Equal(1, server.Methods.Count(method => method == "prompt.submit"));
        Assert.DoesNotContain("session.create", server.Methods);
    }

    [Fact]
    public async Task TimedOutSubmissionIsUncertainAndNeverRetried()
    {
        await using var server = await FakeGateway.StartAsync(async (socket, request) =>
        {
            if (request.GetProperty("method").GetString() == "runtime.describe")
                await Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
        });
        using var client = new GatewayClient();
        using var setup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), setup.Token);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.SubmitAsync("session", "hello", _ => { }, deadline.Token));
        Assert.Contains("uncertain outcome", error.Message);
        Assert.Contains("Do not resend", error.Message);
        Assert.Equal(1, server.Methods.Count(method => method == "prompt.submit"));
    }

    [Fact]
    public async Task RejectsOwnerIdentityMismatch()
    {
        await using var server = await FakeGateway.StartAsync((socket, request) =>
            Reply(socket, request, new { profile_id = "another-profile", instance_id = "instance" }));
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.ConnectAsync(server.Bootstrap(), deadline.Token));
    }

    [Fact]
    public async Task RejectsARepeatedListingCursor()
    {
        await using var server = await FakeGateway.StartAsync((socket, request) =>
        {
            if (request.GetProperty("method").GetString() == "runtime.describe")
                return Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
            var scope = request.GetProperty("params").GetProperty("scope").GetString();
            return Reply(socket, request, new { scope, sessions = Array.Empty<object>(), next_cursor = "repeated" });
        });
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), deadline.Token);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.ListTelegramSessionsAsync(deadline.Token));
    }

    [Fact]
    public async Task ReportsRpcFailureWithoutRetryingThePrompt()
    {
        await using var server = await FakeGateway.StartAsync((socket, request) =>
        {
            if (request.GetProperty("method").GetString() == "runtime.describe")
                return Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
            return Send(socket, new { jsonrpc = "2.0", id = request.GetProperty("id").GetInt32(), error = new { code = -32000 } });
        });
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), deadline.Token);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.SubmitAsync("session", "hello", _ => { }, deadline.Token));
        Assert.Contains("not confirmed", error.Message);
        Assert.Contains("Do not resend", error.Message);
        Assert.Equal(1, server.Methods.Count(method => method == "prompt.submit"));
    }

    [Fact]
    public async Task ReplayGapAfterAdmissionIsReportedAsUnknown()
    {
        await using var server = await FakeGateway.StartAsync(async (socket, request) =>
        {
            if (request.GetProperty("method").GetString() == "runtime.describe")
                await Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
            else
            {
                await Reply(socket, request, new { admission_id = "ours", status = "started", @ref = new { session_id = "session", profile_id = "profile" } });
                await Event(socket, "session", "", "session.replay_gap", new { });
            }
        });
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), deadline.Token);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.SubmitAsync("session", "hello", _ => { }, deadline.Token));
        Assert.Contains("outcome is unknown", error.Message);
        Assert.Equal(1, server.Methods.Count(method => method == "prompt.submit"));
    }

    [Theory]
    [InlineData("cli", "profile")]
    [InlineData("telegram", "another-profile")]
    public async Task RefusesResumeOfOtherSourcesOrProfiles(string source, string profile)
    {
        await using var server = await FakeGateway.StartAsync((socket, request) =>
        {
            if (request.GetProperty("method").GetString() == "runtime.describe")
                return Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
            return Reply(socket, request, new { session_id = "session", subscription_id = "sub", info = new { source, profile_id = profile } });
        });
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), deadline.Token);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.ResumeAsync("session", false, deadline.Token));
    }

    [Fact]
    public async Task ReportsUnsuccessfulTerminalEvent()
    {
        await using var server = await FakeGateway.StartAsync(async (socket, request) =>
        {
            if (request.GetProperty("method").GetString() == "runtime.describe")
                await Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
            else
            {
                await Reply(socket, request, new { admission_id = "ours", status = "started", @ref = new { session_id = "session", profile_id = "profile" } });
                await Event(socket, "session", "ours", "message.complete", new { status = "error" });
            }
        });
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), deadline.Token);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.SubmitAsync("session", "hello", _ => { }, deadline.Token));
        Assert.Contains("unsuccessful", error.Message);
        Assert.Equal(1, server.Methods.Count(method => method == "prompt.submit"));
    }

    [Fact]
    public async Task WatchesSelectedSessionThroughTheFirstCompletedTurn()
    {
        await using var server = await FakeGateway.StartAsync(async (socket, request) =>
        {
            switch (request.GetProperty("method").GetString())
            {
                case "runtime.describe":
                    await Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
                    break;
                case "session.resume":
                    await Event(socket, "other", "other-turn", "message.complete", new { status = "complete" });
                    await Event(socket, "session", "turn", "message.delta", new { text = "hello" });
                    await Reply(socket, request, new { session_id = "session", subscription_id = "sub", message_count = 0, messages = Array.Empty<object>(), info = new { source = "telegram", profile_id = "profile" } });
                    await Event(socket, "session", "turn", "message.complete", new { status = "complete", text = "hello" });
                    break;
                case "session.detach":
                    await Reply(socket, request, new { detached = true });
                    break;
                default: throw new InvalidOperationException("Unexpected gateway method.");
            }
        });
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), deadline.Token);
        await client.ResumeAsync("session", false, deadline.Token);
        var observed = new List<string>();
        await client.WatchTurnAsync("session", item => observed.Add(item.GetProperty("type").GetString()), deadline.Token);
        Assert.Equal(new[] { "message.delta", "message.complete" }, observed);
        await client.DetachAsync("session", "sub", deadline.Token);
        Assert.DoesNotContain("prompt.submit", server.Methods);
        Assert.DoesNotContain("session.create", server.Methods);
    }

    [Fact]
    public async Task WatchingFailsOnReplayGap()
    {
        await using var server = await FakeGateway.StartAsync(async (socket, request) =>
        {
            if (request.GetProperty("method").GetString() == "runtime.describe")
                await Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
            else
            {
                await Reply(socket, request, new { session_id = "session", subscription_id = "sub", message_count = 0, messages = Array.Empty<object>(), info = new { source = "telegram", profile_id = "profile" } });
                await Event(socket, "session", "", "session.replay_gap", new { });
            }
        });
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), deadline.Token);
        await client.ResumeAsync("session", false, deadline.Token);
        var error = await Assert.ThrowsAsync<InvalidDataException>(
            () => client.WatchTurnAsync("session", _ => { }, deadline.Token));
        Assert.Contains("lost session events", error.Message);
        Assert.DoesNotContain("prompt.submit", server.Methods);
    }

    [Theory]
    [InlineData("error")]
    [InlineData("interrupted")]
    public async Task WatchingReportsUnsuccessfulTurns(string status)
    {
        await using var server = await FakeGateway.StartAsync(async (socket, request) =>
        {
            if (request.GetProperty("method").GetString() == "runtime.describe")
                await Reply(socket, request, new { profile_id = "profile", instance_id = "instance" });
            else
            {
                await Reply(socket, request, new { session_id = "session", subscription_id = "sub", message_count = 0, messages = Array.Empty<object>(), info = new { source = "telegram", profile_id = "profile" } });
                await Event(socket, "session", "turn", "message.complete", new { status });
            }
        });
        using var client = new GatewayClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(server.Bootstrap(), deadline.Token);
        await client.ResumeAsync("session", false, deadline.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.WatchTurnAsync("session", _ => { }, deadline.Token));
    }

    private static object Row(string id, string source) =>
        new { session_id = id, title = id, source, running = false };

    private static Task Reply(WebSocket socket, JsonElement request, object result) =>
        Send(socket, new { jsonrpc = "2.0", id = request.GetProperty("id").GetInt32(), result });

    private static Task Event(WebSocket socket, string session, string admission, string type, object payload) =>
        Send(socket, new { jsonrpc = "2.0", method = "event", @params = new { session_id = session, admission_id = admission, type, payload } });

    private static Task Send(WebSocket socket, object value) =>
        socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(value)),
            WebSocketMessageType.Text, true, CancellationToken.None);

    private sealed class FakeGateway : IAsyncDisposable
    {
        private readonly WebApplication app;
        public readonly ConcurrentQueue<string> Methods = new();
        private string address;

        private FakeGateway(WebApplication app) => this.app = app;

        public static async Task<FakeGateway> StartAsync(Func<WebSocket, JsonElement, Task> handler)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            var gateway = new FakeGateway(app);
            app.UseWebSockets();
            app.Run(async context =>
            {
                using var socket = await context.WebSockets.AcceptWebSocketAsync(GatewayBootstrap.Protocol);
                await Send(socket, new { jsonrpc = "2.0", method = "event", @params = new { type = "gateway.ready", payload = new { session_authority = true } } });
                var buffer = new byte[65536];
                try
                {
                    while (socket.State == WebSocketState.Open)
                    {
                        var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), context.RequestAborted);
                        if (result.MessageType == WebSocketMessageType.Close) break;
                        if (!result.EndOfMessage) throw new InvalidDataException("Test request too large.");
                        using var request = JsonDocument.Parse(buffer.AsMemory(0, result.Count));
                        gateway.Methods.Enqueue(request.RootElement.GetProperty("method").GetString());
                        await handler(socket, request.RootElement);
                    }
                }
                catch (WebSocketException) { }
                catch (OperationCanceledException) { }
            });
            await app.StartAsync();
            gateway.address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
            return gateway;
        }

        public GatewayBootstrap Bootstrap()
        {
            var url = "ws" + address.Substring("http".Length) + "/api/ws";
            return GatewayBootstrap.Parse(JsonSerializer.Serialize(new
            {
                url, protocol = GatewayBootstrap.Protocol, ticket = "ticket",
                protocols = new[] { GatewayBootstrap.Protocol, "hermes-gateway-ticket.ticket" },
                endpoint = new { profile_id = "profile", instance_id = "instance", code_sha = GatewayBootstrap.SupportedRevision },
                client_code_sha = GatewayBootstrap.SupportedRevision
            }));
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
