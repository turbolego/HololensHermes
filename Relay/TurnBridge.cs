using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace HololensHermes.Relay;

public sealed record TurnMetadata(Guid CorrelationId, string Type, string Text, string MediaType, int MediaBytes);
public sealed record BridgeTurnResult(Guid CorrelationId, string Status, string Text, string ErrorCode, Guid? ImageId, string ImageType);
public sealed record BridgeImage(byte[] Bytes, string ContentType);

/// <summary>Forwards validated turns to a configured, trusted Hermes agent.</summary>
public sealed class TurnBridge : IDisposable
{
    public const int MaxPhotoBytes = 5 * 1024 * 1024;
    public const int MaxVoiceBytes = 2 * 1024 * 1024;
    public const int MaxReplyBytes = 64 * 1024;
    private static readonly JsonSerializerOptions MetadataJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly HttpClient _http;
    private readonly Uri _turnUri;
    private readonly string _mediaBase;
    private readonly string _token;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, (string Type, Guid PairingId, DateTimeOffset Expires)> _images = new();

    public TurnBridge(Uri baseAddress, string token, HttpMessageHandler handler = null)
    {
        if (baseAddress == null || !baseAddress.IsAbsoluteUri || baseAddress.Scheme != "https" ||
            !string.IsNullOrEmpty(baseAddress.UserInfo) || !string.IsNullOrEmpty(baseAddress.Query) ||
            !string.IsNullOrEmpty(baseAddress.Fragment))
            throw new ArgumentException("An HTTPS agent base address without credentials, query, or fragment is required.", nameof(baseAddress));
        if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("An agent token is required.", nameof(token));
        foreach (var c in token)
            if (char.IsWhiteSpace(c) || char.IsControl(c))
                throw new ArgumentException("The agent token cannot contain whitespace or control characters.", nameof(token));
        _turnUri = new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/v1/turns");
        _mediaBase = baseAddress.AbsoluteUri.TrimEnd('/') + "/v1/media/";
        _token = token;
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(25) };
    }

    public async Task<BridgeTurnResult> SendAsync(TurnMetadata metadata, byte[] media, PairedSession session, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        using var request = new HttpRequestMessage(HttpMethod.Post, _turnUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add("X-Hermes-Telegram-Chat-Id", session.ChatId.ToString(CultureInfo.InvariantCulture));
        using var multipart = new MultipartFormDataContent();
        var json = JsonSerializer.Serialize(new
        {
            correlationId = metadata.CorrelationId.ToString("D"),
            type = metadata.Type,
            text = metadata.Text,
            mediaType = metadata.MediaType,
            mediaBytes = metadata.MediaBytes
        }, MetadataJson);
        multipart.Add(new StringContent(json, Encoding.UTF8, "application/json"), "metadata");
        if (media != null)
        {
            var content = new ByteArrayContent(media);
            content.Headers.ContentType = new MediaTypeHeaderValue(metadata.MediaType);
            multipart.Add(content, "media", metadata.Type == "photo" ? "photo.jpg" : "voice.m4a");
        }
        request.Content = multipart;
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("The agent rejected the turn.");
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The agent returned an incorrect response type.");
        var bytes = await ReadBoundedAsync(response.Content, MaxReplyBytes, deadline.Token);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("The agent returned an invalid turn.");
        var fields = ReadUniqueFields(root);
        if (!TryString(fields, "correlationId", out var idText) ||
            !Guid.TryParseExact(idText, "D", out var id) || id != metadata.CorrelationId ||
            !TryString(fields, "status", out var status) || (status != "success" && status != "error"))
            throw new InvalidOperationException("The agent returned an invalid turn.");
        TryString(fields, "text", out var text);
        TryString(fields, "errorCode", out var error);
        TryString(fields, "imageId", out var imageText);
        TryString(fields, "imageType", out var imageType);
        if ((text != null && text.Length > 8192) || (error != null && error.Length > 128))
            throw new InvalidOperationException("The agent returned an oversized turn.");
        Guid? imageId = null;
        if (!string.IsNullOrEmpty(imageText))
        {
            if (!Guid.TryParseExact(imageText, "D", out var parsed) || parsed == Guid.Empty ||
                (imageType != "image/jpeg" && imageType != "image/png"))
                throw new InvalidOperationException("The agent returned invalid image metadata.");
            imageId = parsed;
        }
        else if (!string.IsNullOrEmpty(imageType))
            throw new InvalidOperationException("The agent returned invalid image metadata.");
        if ((status == "success" && string.IsNullOrWhiteSpace(text) && imageId == null) ||
            (status == "error" && string.IsNullOrWhiteSpace(error)) ||
            (status == "error" && imageId != null))
            throw new InvalidOperationException("The agent returned an incomplete turn.");

        return new BridgeTurnResult(id, status, text, error, imageId, imageType);
    }

    internal void AuthorizeImage(BridgeTurnResult result, PairedSession session)
    {
        if (result.ImageId.HasValue)
        {
            lock (_sync)
            {
                var now = DateTimeOffset.UtcNow;
                var stale = new List<Guid>();
                foreach (var item in _images)
                    if (item.Value.Expires <= now || item.Value.PairingId != session.PairingId) stale.Add(item.Key);
                foreach (var key in stale) _images.Remove(key);
                if (_images.Count >= 64 && !_images.ContainsKey(result.ImageId.Value))
                    throw new InvalidOperationException("Too many pending reply images.");
                _images[result.ImageId.Value] = (result.ImageType, session.PairingId, now.AddMinutes(5));
            }
        }
    }

    public async Task<BridgeImage> DownloadAsync(Guid id, PairedSession session, CancellationToken cancellationToken)
    {
        string mediaType;
        lock (_sync)
        {
            if (!_images.TryGetValue(id, out var entry)) return null;
            if (entry.Expires <= DateTimeOffset.UtcNow)
            {
                _images.Remove(id);
                return null;
            }
            if (entry.PairingId != session.PairingId) return null;
            mediaType = entry.Type;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_mediaBase + id.ToString("D")));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add("X-Hermes-Telegram-Chat-Id", session.ChatId.ToString(CultureInfo.InvariantCulture));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("The agent rejected image retrieval.");
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, mediaType, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The agent returned an incorrect image type.");
        var bytes = await ReadBoundedAsync(response.Content, MaxPhotoBytes, deadline.Token);
        if (!HasSignature(bytes, mediaType)) throw new InvalidOperationException("The agent returned invalid image data.");
        return new BridgeImage(bytes, mediaType);
    }

    internal static Dictionary<string, JsonElement> ReadUniqueFields(JsonElement root)
    {
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
            if (!fields.TryAdd(property.Name, property.Value))
                throw new InvalidOperationException("Duplicate JSON properties are not allowed.");
        return fields;
    }

    internal static bool TryString(Dictionary<string, JsonElement> fields, string name, out string value)
    {
        value = null;
        if (!fields.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null) return false;
        if (element.ValueKind != JsonValueKind.String) throw new InvalidOperationException("A JSON field has the wrong type.");
        value = element.GetString();
        return true;
    }

    internal static bool HasSignature(byte[] bytes, string mediaType)
    {
        if (bytes == null) return false;
        if (mediaType == "image/jpeg")
            return bytes.Length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff;
        if (mediaType == "audio/mp4")
            return bytes.Length >= 8 && bytes[4] == 'f' && bytes[5] == 't' && bytes[6] == 'y' && bytes[7] == 'p';
        var png = new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };
        if (mediaType != "image/png" || bytes.Length < png.Length) return false;
        for (int i = 0; i < png.Length; i++)
            if (bytes[i] != png[i]) return false;
        return true;
    }

    internal static async Task<byte[]> ReadBoundedAsync(HttpContent content, int limit, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > limit) throw new InvalidOperationException("Agent response exceeds the size limit.");
        using var source = await content.ReadAsStreamAsync(cancellationToken);
        return await ReadBoundedAsync(source, limit, cancellationToken);
    }

    internal static async Task<byte[]> ReadBoundedAsync(Stream source, int limit, CancellationToken cancellationToken)
    {
        using var destination = new MemoryStream();
        var buffer = new byte[4096];
        int count;
        while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (destination.Length + count > limit) throw new InvalidDataException("Payload exceeds the size limit.");
            destination.Write(buffer, 0, count);
        }
        return destination.ToArray();
    }

    public void Dispose() => _http.Dispose();
}
