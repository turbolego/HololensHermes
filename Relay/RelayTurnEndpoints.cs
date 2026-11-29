using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace HololensHermes.Relay;

internal static class RelayTurnEndpoints
{
    private const int MaxMetadataBytes = 64 * 1024;

    internal static void MapRelayTurns(this WebApplication app, bool agentConfigured)
    {
        app.MapPost("/v1/turns", async (HttpRequest request, PairingRegistry pairing,
            IServiceProvider services, ILoggerFactory loggerFactory, CancellationToken cancellationToken) =>
        {
            if (!agentConfigured) return Results.Problem(statusCode: 503, title: "Hermes agent integration is not configured");
            var session = pairing.CurrentSession;
            if (session == null) return Results.Problem(statusCode: 409, title: "Telegram pairing is required");

            TurnMetadata metadata;
            byte[] media;
            try
            {
                (metadata, media) = await ReadTurnAsync(request, cancellationToken);
            }
            catch (InvalidDataException)
            {
                return Results.Problem(statusCode: 400, title: "Invalid or oversized multipart turn");
            }
            catch (JsonException)
            {
                return Results.Problem(statusCode: 400, title: "Invalid turn metadata");
            }
            catch (InvalidOperationException)
            {
                return Results.Problem(statusCode: 400, title: "Invalid turn metadata or media");
            }

            try
            {
                var bridge = services.GetRequiredService<TurnBridge>();
                var result = await bridge.SendAsync(metadata, media, session, cancellationToken);
                if (!pairing.TryWithCurrentSession(session, () => bridge.AuthorizeImage(result, session)))
                    return Results.Problem(statusCode: 409, title: "Telegram pairing changed during the turn");
                return Results.Ok(result);
            }
            catch (HttpRequestException)
            {
                loggerFactory.CreateLogger("TurnBridge").LogWarning("The Hermes agent request failed.");
                return Results.Problem(statusCode: 502, title: "Hermes agent request failed");
            }
            catch (IOException)
            {
                loggerFactory.CreateLogger("TurnBridge").LogWarning("The Hermes agent response could not be read.");
                return Results.Problem(statusCode: 502, title: "Hermes agent response could not be read");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                loggerFactory.CreateLogger("TurnBridge").LogWarning("The Hermes agent request timed out.");
                return Results.Problem(statusCode: 504, title: "Hermes agent request timed out");
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or JsonException)
            {
                loggerFactory.CreateLogger("TurnBridge").LogWarning("The Hermes agent returned an invalid response.");
                return Results.Problem(statusCode: 502, title: "Hermes agent returned an invalid response");
            }
        }).WithName("SubmitTurn").WithSummary("Submit a bounded turn to the configured Hermes agent");

        app.MapGet("/v1/media/{id:guid}", async (Guid id, PairingRegistry pairing,
            IServiceProvider services, ILoggerFactory loggerFactory, CancellationToken cancellationToken) =>
        {
            if (!agentConfigured) return Results.Problem(statusCode: 503, title: "Hermes image integration is not configured");
            var session = pairing.CurrentSession;
            if (session == null) return Results.Problem(statusCode: 409, title: "Telegram pairing is required");
            try
            {
                var image = await services.GetRequiredService<TurnBridge>().DownloadAsync(id, session, cancellationToken);
                if (pairing.CurrentSession != session)
                    return Results.Problem(statusCode: 409, title: "Telegram pairing changed during image retrieval");
                return image == null ? Results.NotFound() : Results.File(image.Bytes, image.ContentType);
            }
            catch (HttpRequestException)
            {
                loggerFactory.CreateLogger("TurnBridge").LogWarning("The Hermes image request failed.");
                return Results.Problem(statusCode: 502, title: "Hermes image request failed");
            }
            catch (IOException)
            {
                loggerFactory.CreateLogger("TurnBridge").LogWarning("The Hermes image response could not be read.");
                return Results.Problem(statusCode: 502, title: "Hermes image response could not be read");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                loggerFactory.CreateLogger("TurnBridge").LogWarning("The Hermes image request timed out.");
                return Results.Problem(statusCode: 504, title: "Hermes image request timed out");
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException)
            {
                loggerFactory.CreateLogger("TurnBridge").LogWarning("The Hermes agent returned an invalid image.");
                return Results.Problem(statusCode: 502, title: "Hermes agent returned an invalid image");
            }
        }).WithName("GetMedia").WithSummary("Download a recently authorized Hermes reply image");
    }

    private static async Task<(TurnMetadata, byte[])> ReadTurnAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType) ||
            !string.Equals(contentType.MediaType.Value, "multipart/form-data", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Multipart content is required.");
        var boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value;
        if (string.IsNullOrEmpty(boundary) || boundary.Length > 70)
            throw new InvalidOperationException("Invalid multipart boundary.");
        var reader = new MultipartReader(boundary, request.Body)
        {
            HeadersCountLimit = 8,
            HeadersLengthLimit = 8192,
            BodyLengthLimit = TurnBridge.MaxPhotoBytes
        };
        byte[] metadataBytes = null;
        byte[] media = null;
        string mediaContentType = null;
        MultipartSection section;
        while ((section = await reader.ReadNextSectionAsync(cancellationToken)) != null)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) ||
                !string.Equals(disposition.DispositionType.Value, "form-data", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid multipart disposition.");
            var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
            if (name == "metadata" && metadataBytes == null)
            {
                if (!MediaTypeHeaderValue.TryParse(section.ContentType, out var partType) ||
                    !string.Equals(partType.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Invalid metadata content type.");
                metadataBytes = await TurnBridge.ReadBoundedAsync(section.Body, MaxMetadataBytes, cancellationToken);
            }
            else if (name == "media" && media == null)
            {
                if (!MediaTypeHeaderValue.TryParse(section.ContentType, out var partType))
                    throw new InvalidOperationException("Invalid media content type.");
                mediaContentType = partType.MediaType.Value;
                media = await TurnBridge.ReadBoundedAsync(section.Body, TurnBridge.MaxPhotoBytes, cancellationToken);
            }
            else throw new InvalidOperationException("Unexpected multipart section.");
        }
        if (metadataBytes == null) throw new InvalidOperationException("Missing turn metadata.");
        using var document = JsonDocument.Parse(metadataBytes, new JsonDocumentOptions { MaxDepth = 8 });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Invalid turn metadata.");
        var fields = TurnBridge.ReadUniqueFields(document.RootElement);
        if (!TurnBridge.TryString(fields, "correlationId", out var correlationId) ||
            !Guid.TryParseExact(correlationId, "D", out var id) || id == Guid.Empty ||
            !TurnBridge.TryString(fields, "type", out var type) ||
            !fields.TryGetValue("mediaBytes", out var sizeField) || sizeField.ValueKind != JsonValueKind.Number ||
            !sizeField.TryGetInt32(out var size))
            throw new InvalidOperationException("Invalid turn metadata.");
        TurnBridge.TryString(fields, "text", out var text);
        TurnBridge.TryString(fields, "mediaType", out var mediaType);
        if (type == "text")
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 4096 || size != 0 || media != null || mediaType != null)
                throw new InvalidOperationException("Invalid text turn.");
        }
        else
        {
            var expected = type == "photo" ? "image/jpeg" : type == "voice" ? "audio/mp4" : null;
            var limit = type == "photo" ? TurnBridge.MaxPhotoBytes : TurnBridge.MaxVoiceBytes;
            if (expected == null || text != null || mediaType != expected ||
                !string.Equals(mediaContentType, expected, StringComparison.OrdinalIgnoreCase) ||
                media == null || media.Length == 0 || media.Length > limit || size != media.Length ||
                !TurnBridge.HasSignature(media, expected))
                throw new InvalidOperationException("Invalid media turn.");
        }
        return (new TurnMetadata(id, type, text, mediaType, size), media);
    }
}
