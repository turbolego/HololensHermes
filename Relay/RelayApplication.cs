using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HololensHermes.Relay;

/// <summary>Pairing response containing a short-lived, single-use Telegram start code.</summary>
public sealed record PairingResponse(Guid PairingId, string BotUsername, string Code, DateTimeOffset ExpiresAt);

/// <summary>Current state of a pairing request.</summary>
public sealed record PairingStatusResponse(Guid PairingId, string Status);

public static class RelayApplication
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder> configure = null,
        HttpMessageHandler telegramHandler = null, HttpMessageHandler agentHandler = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Services.AddProblemDetails();
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 5 * 1024 * 1024 + 131072);

        var deviceToken = builder.Configuration["Relay:DeviceToken"];
        if (string.IsNullOrWhiteSpace(deviceToken) || deviceToken.Length < 32 || deviceToken.Length > 256)
            throw new InvalidOperationException("Relay:DeviceToken must be a high-entropy token of 32 to 256 characters.");
        foreach (var c in deviceToken)
            if (char.IsWhiteSpace(c) || char.IsControl(c))
                throw new InvalidOperationException("Relay:DeviceToken cannot contain whitespace or control characters.");
        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(deviceToken));
        var registry = new PairingRegistry(builder.Configuration["Relay:BotUsername"]);
        builder.Services.AddSingleton(registry);

        var agentAddress = builder.Configuration["Relay:AgentBaseAddress"];
        var agentToken = builder.Configuration["Relay:AgentToken"];
        var agentConfigured = !string.IsNullOrWhiteSpace(agentAddress) || !string.IsNullOrWhiteSpace(agentToken);
        if (agentConfigured)
        {
            if (!Uri.TryCreate(agentAddress, UriKind.Absolute, out var agentUri))
                throw new InvalidOperationException("Relay:AgentBaseAddress must be an absolute HTTPS URI.");
            builder.Services.AddSingleton(_ => new TurnBridge(agentUri, agentToken, agentHandler));
        }

        var pollingEnabled = builder.Configuration.GetValue<bool>("Relay:EnablePolling");
        if (pollingEnabled)
        {
            var botToken = builder.Configuration["Relay:BotToken"];
            var http = new HttpClient(telegramHandler ?? new HttpClientHandler { AllowAutoRedirect = false })
                { Timeout = TimeSpan.FromSeconds(30) };
            TelegramPairingPoller poller;
            try { poller = new TelegramPairingPoller(registry, http, botToken); }
            catch { http.Dispose(); throw; }
            builder.Services.AddSingleton<HttpClient>(_ => http);
            builder.Services.AddSingleton(poller);
            builder.Services.AddHostedService<PairingPollingService>();
        }

        var app = builder.Build();
        if (agentConfigured) app.Services.GetRequiredService<TurnBridge>();
        app.UseExceptionHandler();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!context.Request.IsHttps)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { error = "https_required" });
                return;
            }
            var auth = context.Request.Headers.Authorization;
            var header = auth.Count == 1 ? auth[0] : null;
            if (header == null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                !CryptographicOperations.FixedTimeEquals(
                    SHA256.HashData(Encoding.UTF8.GetBytes(header.Substring(7))), tokenHash))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Bearer";
                return;
            }
            await next();
        });

        app.MapPost("/v1/pairings", Results<Ok<PairingResponse>, ProblemHttpResult> (
            PairingRegistry state, CancellationToken cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!pollingEnabled)
                return TypedResults.Problem(statusCode: 503, title: "Telegram polling is disabled");
            var ticket = state.Create();
            return TypedResults.Ok(new PairingResponse(ticket.PairingId, ticket.BotUsername, ticket.Code, ticket.ExpiresAt));
        }).WithName("CreatePairing").WithSummary("Create a single-use Telegram pairing code");

        app.MapGet("/v1/pairings/{id:guid}", Results<Ok<PairingStatusResponse>, NotFound> (
            Guid id, PairingRegistry state, CancellationToken cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = state.GetStatus(id);
            return status == null ? TypedResults.NotFound() :
                TypedResults.Ok(new PairingStatusResponse(status.PairingId, status.Status));
        }).WithName("GetPairing").WithSummary("Check the current pairing status");

        app.MapRelayTurns(agentConfigured);

        app.MapGet("/openapi/v1.json", (CancellationToken cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return TypedResults.Json(new
            {
                openapi = "3.0.3",
                info = new { title = "Hermes relay prototype", version = "1" },
                paths = new Dictionary<string, object>
                {
                    ["/v1/pairings"] = new { post = new { summary = "Create a pairing", responses = new Dictionary<string, object> { ["200"] = new { description = "Pairing ticket" }, ["401"] = new { description = "Unauthorized" }, ["503"] = new { description = "Telegram polling is disabled" } } } },
                    ["/v1/pairings/{id}"] = new { get = new { summary = "Get pairing status", parameters = new[] { new { name = "id", @in = "path", required = true, schema = new { type = "string", format = "uuid" } } }, responses = new Dictionary<string, object> { ["200"] = new { description = "Pairing status" }, ["404"] = new { description = "Not found" } } } },
                    ["/v1/turns"] = new { post = new {
                        summary = "Submit a bounded multipart turn",
                        requestBody = new { required = true, content = new Dictionary<string, object> {
                            ["multipart/form-data"] = new {
                                schema = new { type = "object", required = new[] { "metadata" }, properties = new {
                                    metadata = new { type = "object", required = new[] { "correlationId", "type", "mediaBytes" }, properties = new {
                                        correlationId = new { type = "string", format = "uuid" },
                                        type = new { type = "string", @enum = new[] { "text", "photo", "voice" } },
                                        text = new { type = "string", maxLength = 4096 },
                                        mediaType = new { type = "string", @enum = new[] { "image/jpeg", "audio/mp4" } },
                                        mediaBytes = new { type = "integer", minimum = 0, maximum = TurnBridge.MaxPhotoBytes }
                                    } },
                                    media = new { type = "string", format = "binary" }
                                } },
                                encoding = new { metadata = new { contentType = "application/json" } }
                            }
                        } },
                        responses = new Dictionary<string, object> { ["200"] = new { description = "Correlated turn result" }, ["400"] = new { description = "Invalid turn" }, ["409"] = new { description = "Pairing required" }, ["502"] = new { description = "Agent error" }, ["503"] = new { description = "Agent not configured" } }
                    } },
                    ["/v1/media/{id}"] = new { get = new { summary = "Download a reply image", parameters = new[] { new { name = "id", @in = "path", required = true, schema = new { type = "string", format = "uuid" } } }, responses = new Dictionary<string, object> { ["200"] = new { description = "Reply image" }, ["404"] = new { description = "Image not authorized or expired" }, ["503"] = new { description = "Agent not configured" } } } }
                },
                components = new { securitySchemes = new { bearerAuth = new { type = "http", scheme = "bearer" } } },
                security = new[] { new Dictionary<string, string[]> { ["bearerAuth"] = Array.Empty<string>() } }
            });
        }).ExcludeFromDescription();
        return app;
    }
}
