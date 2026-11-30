using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace HololensHermes.GatewayProbe;

public sealed record TelegramSession(string Id, string Title, bool Running);

public sealed class GatewayRpcException : InvalidOperationException
{
    public GatewayRpcException(string method, string code)
        : base($"Hermes rejected {method} (code {code}).") { }
}

public sealed class GatewayClient : IDisposable
{
    private const int MaxFrameBytes = 2 * 1024 * 1024;
    private const int MaxBufferedBytes = 4 * 1024 * 1024;
    private const int MaxBufferedEvents = 1024;
    private readonly ClientWebSocket socket = new();
    private readonly List<JsonElement> events = new();
    private int bufferedBytes;
    private int nextId;
    private string? profileId;

    public async Task ConnectAsync(GatewayBootstrap bootstrap, CancellationToken cancellationToken)
    {
        socket.Options.Proxy = null;
        foreach (var protocol in bootstrap.Protocols) socket.Options.AddSubProtocol(protocol);
        await socket.ConnectAsync(bootstrap.Url, cancellationToken);
        if (socket.SubProtocol != GatewayBootstrap.Protocol)
            throw new InvalidDataException("Hermes selected an unexpected WebSocket protocol.");
        var ready = await ReceiveAsync(cancellationToken);
        if (String(ready, "method") != "event" ||
            !ready.TryGetProperty("params", out var readyEvent) || String(readyEvent, "type") != "gateway.ready" ||
            !readyEvent.TryGetProperty("payload", out var payload) ||
            !payload.TryGetProperty("session_authority", out var authority) || authority.ValueKind != JsonValueKind.True)
            throw new InvalidDataException("Hermes did not announce the canonical session authority.");
        var runtime = await CallAsync("runtime.describe", new { }, cancellationToken);
        if (String(runtime, "profile_id") != bootstrap.ProfileId ||
            String(runtime, "instance_id") != bootstrap.InstanceId)
            throw new InvalidDataException("Hermes owner identity changed during attach.");
        profileId = bootstrap.ProfileId;
    }

    public async Task<IReadOnlyList<TelegramSession>> ListTelegramSessionsAsync(CancellationToken cancellationToken)
    {
        var sessions = new Dictionary<string, TelegramSession>(StringComparer.Ordinal);
        foreach (var scope in new[] { "live", "stored" })
        {
            string? cursor = null;
            var seenCursors = new HashSet<string>(StringComparer.Ordinal);
            for (var page = 0; page < 100; page++)
            {
                var parameters = new Dictionary<string, object> { ["scope"] = scope, ["limit"] = 200 };
                if (cursor != null) parameters["cursor"] = cursor;
                var result = await CallAsync("session.list", parameters, cancellationToken);
                if (String(result, "scope") != scope ||
                    !result.TryGetProperty("sessions", out var rows) || rows.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Invalid Hermes session listing.");
                foreach (var row in rows.EnumerateArray())
                {
                    if (String(row, "source") != "telegram") continue;
                    var id = RequiredString(row, "session_id");
                    var title = String(row, "title") ?? "";
                    var running = row.TryGetProperty("running", out var active) && active.ValueKind == JsonValueKind.True;
                    sessions.TryAdd(id, new TelegramSession(id, title, running));
                    if (sessions.Count > 10000) throw new InvalidDataException("Too many Telegram sessions.");
                }
                if (scope == "live") break;
                if (!result.TryGetProperty("next_cursor", out var next) || next.ValueKind == JsonValueKind.Null) break;
                if (next.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(next.GetString()) ||
                    next.GetString()!.Length > 1024 || !seenCursors.Add(next.GetString()!))
                    throw new InvalidDataException("Invalid Hermes session cursor.");
                cursor = next.GetString();
                if (page == 99) throw new InvalidDataException("Hermes session listing exceeded its page limit.");
            }
        }
        return sessions.Values.ToArray();
    }

    public async Task<JsonElement> ResumeAsync(string sessionId, bool includeHistory, CancellationToken cancellationToken)
    {
        var result = await CallAsync("session.resume", new { session_id = sessionId, omit_messages = !includeHistory }, cancellationToken);
        if (String(result, "session_id") != sessionId ||
            !result.TryGetProperty("info", out var info) || String(info, "source") != "telegram" ||
            String(info, "profile_id") != profileId)
            throw new InvalidDataException("The selected session did not resume as the requested Telegram session.");
        RequiredString(result, "subscription_id");
        if (!result.TryGetProperty("message_count", out var count) || count.ValueKind != JsonValueKind.Number ||
            !count.TryGetInt32(out var countValue) || countValue < 0 ||
            !result.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Invalid Hermes session snapshot.");
        return result;
    }

    public async Task SubmitAsync(string sessionId, string text, Action<string> onText, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text) || Encoding.UTF8.GetByteCount(text) > 32768)
            throw new ArgumentException("Prompt must contain 1 to 32768 UTF-8 bytes.", nameof(text));
        var submissionId = Guid.NewGuid().ToString();
        JsonElement receipt;
        try
        {
            receipt = await CallAsync("prompt.submit", new { session_id = sessionId, input_id = submissionId, text }, cancellationToken);
        }
        catch (GatewayRpcException exception)
        {
            throw new InvalidOperationException($"Submission {submissionId} was not confirmed. {exception.Message} Do not resend without checking Hermes.", exception);
        }
        catch (Exception exception) when (exception is IOException or WebSocketException or OperationCanceledException or JsonException or InvalidDataException)
        {
            throw new InvalidOperationException($"Submission {submissionId} has an uncertain outcome. Do not resend without checking Hermes.", exception);
        }
        var admissionId = String(receipt, "admission_id");
        var status = String(receipt, "status");
        if (string.IsNullOrEmpty(admissionId) || admissionId.Length > 1024 ||
            !receipt.TryGetProperty("ref", out var reference) || String(reference, "session_id") != sessionId ||
            String(reference, "profile_id") != profileId ||
            status is null)
            throw new InvalidDataException($"Submission {submissionId} has an invalid receipt; do not resend without checking Hermes.");
        if (status is not ("queued" or "started" or "terminal"))
            throw new InvalidOperationException($"Submission {submissionId} has an indeterminate admission status; inspect Hermes before continuing.");

        try
        {
            var streamed = new StringBuilder();
            while (true)
            {
                JsonElement? selected = null;
                for (var index = 0; index < events.Count; index++)
                {
                    var candidate = events[index];
                    if (String(candidate, "session_id") == sessionId && String(candidate, "admission_id") == admissionId)
                    {
                        selected = candidate;
                        events.RemoveAt(index);
                        bufferedBytes -= Encoding.UTF8.GetByteCount(candidate.GetRawText());
                        break;
                    }
                }
                if (selected == null)
                {
                    BufferEvent(await ReceiveAsync(cancellationToken));
                    continue;
                }
                var item = selected.Value;
                var type = String(item, "type");
                if (!item.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid Hermes event payload.");
                if (type == "message.delta")
                {
                    var delta = String(payload, "text");
                    if (!string.IsNullOrEmpty(delta))
                    {
                        if (streamed.Length + delta.Length > MaxFrameBytes)
                            throw new InvalidDataException("Hermes reply exceeded its limit.");
                        onText(delta);
                        streamed.Append(delta);
                    }
                }
                else if (type == "message.complete")
                {
                    if (String(payload, "status") != "complete")
                        throw new InvalidOperationException("Hermes reported an unsuccessful or indeterminate turn.");
                    if (payload.TryGetProperty("text", out var response) &&
                        response.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                        throw new InvalidOperationException("Hermes returned a non-text response that this probe cannot display.");
                    if (String(payload, "text") is { Length: > 0 } final)
                    {
                        var prior = streamed.ToString();
                        if (final.StartsWith(prior, StringComparison.Ordinal))
                            onText(final.Substring(prior.Length));
                        else if (prior.Length == 0)
                            onText(final);
                        else
                            onText("\n[Final response] " + final);
                    }
                    return;
                }
                else if (type is "approval.request" or "clarify.request")
                    throw new InvalidOperationException("The Hermes turn requires interactive input not supported by this probe; inspect Hermes.");
            }
        }
        catch (Exception exception) when (exception is IOException or WebSocketException or OperationCanceledException or JsonException or InvalidDataException)
        {
            throw new InvalidOperationException($"Submission {submissionId} was admitted but its outcome is unknown. Do not resend without checking Hermes.", exception);
        }
    }

    public async Task WatchTurnAsync(string sessionId, Action<JsonElement> onEvent, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (events.Count == 0)
                BufferEvent(await ReceiveAsync(cancellationToken));

            var item = events[0];
            events.RemoveAt(0);
            bufferedBytes -= Encoding.UTF8.GetByteCount(item.GetRawText());
            if (String(item, "session_id") != sessionId) continue;
            var type = RequiredString(item, "type");
            if (type is "message.start" or "message.delta" or "message.complete" or
                "session.info" or "tool.start" or "tool.complete")
                onEvent(item);
            if (type == "message.complete")
            {
                if (!item.TryGetProperty("payload", out var payload) || String(payload, "status") != "complete")
                    throw new InvalidOperationException("The observed Hermes turn was unsuccessful or has an unknown status.");
                return;
            }
            if (type is "error" or "approval.request" or "clarify.request")
                throw new InvalidOperationException("The observed Hermes session reported an error or requires interactive input; inspect Hermes.");
        }
    }

    public async Task DetachAsync(string sessionId, string subscriptionId, CancellationToken cancellationToken)
    {
        var result = await CallAsync("session.detach", new { session_id = sessionId, subscription_id = subscriptionId }, cancellationToken);
        if (!result.TryGetProperty("detached", out var detached) || detached.ValueKind != JsonValueKind.True)
            throw new InvalidDataException("Hermes did not detach the session subscription.");
    }

    private async Task<JsonElement> CallAsync(string method, object parameters, CancellationToken cancellationToken)
    {
        var id = ++nextId;
        var request = JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", id, method, @params = parameters });
        await socket.SendAsync(request, WebSocketMessageType.Text, true, cancellationToken);
        while (true)
        {
            var frame = await ReceiveAsync(cancellationToken);
            if (frame.TryGetProperty("id", out var responseId))
            {
                if (responseId.ValueKind != JsonValueKind.Number || !responseId.TryGetInt32(out var returnedId) || returnedId != id)
                    throw new InvalidDataException("Unexpected Hermes RPC response.");
                if (frame.TryGetProperty("error", out var error))
                {
                    var code = error.ValueKind == JsonValueKind.Object &&
                        error.TryGetProperty("code", out var errorCode) && errorCode.ValueKind == JsonValueKind.Number &&
                        errorCode.TryGetInt32(out var numericCode)
                        ? numericCode.ToString() : "unknown";
                    throw new GatewayRpcException(method, code);
                }
                if (!frame.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid Hermes RPC result.");
                return result;
            }
            BufferEvent(frame);
        }
    }

    private void BufferEvent(JsonElement frame)
    {
        if (String(frame, "method") != "event" || !frame.TryGetProperty("params", out var item) ||
            item.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Unexpected Hermes notification.");
        if (String(item, "type") == "session.replay_gap")
            throw new InvalidDataException("Hermes reported lost session events.");
        var size = Encoding.UTF8.GetByteCount(item.GetRawText());
        if (events.Count >= MaxBufferedEvents || size > MaxBufferedBytes - bufferedBytes)
            throw new InvalidDataException("Hermes event buffer exceeded its limit.");
        events.Add(item.Clone());
        bufferedBytes += size;
    }

    private async Task<JsonElement> ReceiveAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var output = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            if (result.MessageType != WebSocketMessageType.Text)
                throw new IOException("Hermes WebSocket closed or sent a non-text frame.");
            if (output.Length + result.Count > MaxFrameBytes) throw new InvalidDataException("Hermes frame exceeded its limit.");
            output.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        using var document = JsonDocument.Parse(output.ToArray());
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid Hermes frame.");
        return document.RootElement.Clone();
    }

    private static string? String(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static string RequiredString(JsonElement value, string name) =>
        String(value, name) is { Length: > 0 and <= 1024 } result
            ? result : throw new InvalidDataException($"Invalid Hermes {name}.");

    public void Dispose() => socket.Dispose();
}
