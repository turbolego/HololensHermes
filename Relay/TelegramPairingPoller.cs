using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HololensHermes.Relay;

/// <summary>Consumes private /start updates from Telegram's HTTPS Bot API.</summary>
public sealed class TelegramPairingPoller
{
    private const int MaxUpdateBytes = 1024 * 1024;
    private readonly PairingRegistry _registry;
    private readonly HttpClient _http;
    private readonly string _token;
    private long _offset;

    public TelegramPairingPoller(PairingRegistry registry, HttpClient http, string botToken)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        if (string.IsNullOrWhiteSpace(botToken)) throw new ArgumentException("A bot token is required.", nameof(botToken));
        foreach (var c in botToken)
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                (c >= '0' && c <= '9') || c == ':' || c == '_' || c == '-'))
                throw new ArgumentException("Invalid bot token format.", nameof(botToken));
        _token = botToken;
    }

    public async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var uri = "https://api.telegram.org/bot" + _token + "/getUpdates?timeout=20&offset=" + _offset;
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Telegram rejected update polling.");
            if (response.Content.Headers.ContentLength > MaxUpdateBytes)
                throw new InvalidOperationException("Telegram update response exceeds the limit.");
            using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int count;
            while ((count = await input.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + count > MaxUpdateBytes)
                    throw new InvalidOperationException("Telegram update response exceeds the limit.");
                buffer.Write(chunk, 0, count);
            }
            buffer.Position = 0;
            using var json = await JsonDocument.ParseAsync(buffer, cancellationToken: cancellationToken);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True ||
                !root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("Telegram returned invalid updates.");
            foreach (var update in result.EnumerateArray())
                HandleUpdate(update);
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("Telegram update polling failed.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Telegram returned invalid updates.");
        }
    }

    private void HandleUpdate(JsonElement update)
    {
        if (update.ValueKind != JsonValueKind.Object ||
            !update.TryGetProperty("update_id", out var idElement) ||
            idElement.ValueKind != JsonValueKind.Number || !idElement.TryGetInt64(out var id) ||
            id < 0 || id == long.MaxValue)
            throw new InvalidOperationException("Telegram returned an invalid update ID.");
        if (id < _offset) return;
        if (!update.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object ||
            !message.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String ||
            !message.TryGetProperty("chat", out var chat) || chat.ValueKind != JsonValueKind.Object ||
            !message.TryGetProperty("from", out var from) || from.ValueKind != JsonValueKind.Object ||
            !chat.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
            !chat.TryGetProperty("id", out var chatId) || chatId.ValueKind != JsonValueKind.Number || !chatId.TryGetInt64(out var chatValue) ||
            !from.TryGetProperty("id", out var senderId) || senderId.ValueKind != JsonValueKind.Number || !senderId.TryGetInt64(out var senderValue))
            throw new InvalidOperationException("A Telegram update needs an agent message handler.");
        var value = text.GetString();
        if (value == null || !value.StartsWith("/start ", StringComparison.Ordinal))
            throw new InvalidOperationException("A Telegram update needs an agent message handler.");
        _registry.TryClaim(value.Substring(7), chatValue, senderValue, type.GetString() == "private");
        _offset = id + 1;
    }
}
