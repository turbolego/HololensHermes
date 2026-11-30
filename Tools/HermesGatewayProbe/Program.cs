using System.Net.WebSockets;
using System.Text.Json;
using HololensHermes.GatewayProbe;

return await RunAsync(args);

static async Task<int> RunAsync(string[] args)
{
    if (args.Length == 0 || args.Contains("--help"))
    {
        Console.WriteLine("HermesGatewayProbe --list [--hermes <executable>]");
        Console.WriteLine("HermesGatewayProbe --session <listed-id> [--history] [--send | --watch] [--hermes <executable>]");
        Console.WriteLine("--send reads one prompt from standard input and submits it to the selected session.");
        Console.WriteLine("--watch prints selected session events until the first completed turn.");
        return args.Length == 0 ? 2 : 0;
    }

    try
    {
        var executable = "hermes";
        string? selectedId = null;
        var list = false;
        var history = false;
        var send = false;
        var watch = false;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--list": list = true; break;
                case "--history": history = true; break;
                case "--send": send = true; break;
                case "--watch": watch = true; break;
                case "--session" when index + 1 < args.Length: selectedId = args[++index]; break;
                case "--hermes" when index + 1 < args.Length: executable = args[++index]; break;
                default: throw new ArgumentException("Invalid argument; use --help for usage.");
            }
        }
        if (list == (selectedId != null) || (list && (history || send || watch)) || (send && watch) || selectedId == "")
            throw new ArgumentException("Specify --list or --session; --send and --watch cannot be combined.");

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; cancellation.Cancel(); };
        var bootstrap = await GatewayBootstrap.ObtainAsync(executable, cancellation.Token);
        using var client = new GatewayClient();
        await client.ConnectAsync(bootstrap, cancellation.Token);
        var sessions = await client.ListTelegramSessionsAsync(cancellation.Token);
        Console.Error.WriteLine("WARNING: Telegram session ownership and current-DM routing cannot be verified from this listing.");
        Console.Error.WriteLine("A listed session can be historical, detached, or belong to another chat.");
        if (list)
        {
            foreach (var session in sessions)
                Console.WriteLine(JsonSerializer.Serialize(new { session.Id, session.Title, session.Running }));
            return 0;
        }

        if (!sessions.Any(session => session.Id == selectedId))
            throw new InvalidOperationException("The selected ID is not in the current Telegram session listing.");
        Console.Error.WriteLine("Attaching the operator-selected session; this is not Telegram account authentication.");
        var snapshot = await client.ResumeAsync(selectedId!, history, cancellation.Token);
        var subscriptionId = snapshot.GetProperty("subscription_id").GetString()!;
        Console.Error.WriteLine($"Attached; Hermes reports {snapshot.GetProperty("message_count")} stored messages.");
        if (history)
            Console.WriteLine(snapshot.GetProperty("messages").GetRawText());
        if (watch)
        {
            Console.Error.WriteLine("Watching for the first completed turn; event text may contain private conversation content.");
            await client.WatchTurnAsync(selectedId!, item =>
            {
                var type = item.GetProperty("type").GetString();
                var sequence = item.TryGetProperty("seq", out var seq) && seq.ValueKind == JsonValueKind.Number &&
                    seq.TryGetInt64(out var number) ? number : (long?)null;
                string? text = null;
                string? status = null;
                if (type is "message.delta" or "message.complete" &&
                    item.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object)
                {
                    if (payload.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String)
                        text = value.GetString();
                    if (payload.TryGetProperty("status", out var state) && state.ValueKind == JsonValueKind.String)
                        status = state.GetString();
                }
                Console.WriteLine(JsonSerializer.Serialize(new { type, sequence, text, status }));
            }, cancellation.Token);
        }
        if (send)
        {
            Console.Error.WriteLine("Enter one prompt, then press Enter. It may change this Hermes conversation.");
            var prompt = await Console.In.ReadLineAsync(cancellation.Token)
                ?? throw new InvalidOperationException("No prompt was provided.");
            await client.SubmitAsync(selectedId!, prompt, Console.Write, cancellation.Token);
            Console.WriteLine();
        }
        await client.DetachAsync(selectedId!, subscriptionId, cancellation.Token);
        return 0;
    }
    catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or
        InvalidDataException or IOException or WebSocketException or JsonException or OperationCanceledException or
        System.ComponentModel.Win32Exception)
    {
        Console.Error.WriteLine(exception is OperationCanceledException
            ? "Hermes probe timed out or was cancelled."
            : exception is WebSocketException
            ? "Hermes WebSocket failed; verify that the local gateway is available."
            : exception.Message);
        return 1;
    }
}
