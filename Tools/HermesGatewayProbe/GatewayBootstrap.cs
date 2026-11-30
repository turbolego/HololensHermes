using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace HololensHermes.GatewayProbe;

public sealed record GatewayBootstrap(Uri Url, string[] Protocols, string ProfileId, string InstanceId)
{
    public const string SupportedRevision = "4b8866474cc77db7ae114af514ef0f7bf4fac236";
    public const string Protocol = "hermes-gateway-v1";

    public static GatewayBootstrap Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("url", out var urlValue) || urlValue.ValueKind != JsonValueKind.String ||
            !Uri.TryCreate(urlValue.GetString(), UriKind.Absolute, out var url) ||
            (url.Scheme != "ws" && url.Scheme != "wss") || !IsLoopback(url.Host) ||
            url.AbsolutePath != "/api/ws" || !string.IsNullOrEmpty(url.Query) ||
            !string.IsNullOrEmpty(url.Fragment) || !string.IsNullOrEmpty(url.UserInfo) ||
            !root.TryGetProperty("protocol", out var protocol) || protocol.ValueKind != JsonValueKind.String ||
            protocol.GetString() != Protocol ||
            !root.TryGetProperty("ticket", out var ticket) || ticket.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("protocols", out var protocols) || protocols.ValueKind != JsonValueKind.Array ||
            protocols.GetArrayLength() != 2 ||
            !root.TryGetProperty("endpoint", out var endpoint) || endpoint.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid local Hermes attach response.");

        var values = protocols.EnumerateArray().Select(value =>
            value.ValueKind == JsonValueKind.String ? value.GetString() : null).ToArray();
        if (values[0] != Protocol || values[1] == null ||
            !values[1]!.StartsWith("hermes-gateway-ticket.", StringComparison.Ordinal) ||
            values[1]!.Length <= "hermes-gateway-ticket.".Length || values[1]!.Length > 512 ||
            values[1] != "hermes-gateway-ticket." + ticket.GetString() ||
            values[1]!.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '.' && c != '-' && c != '_'))
            throw new InvalidDataException("Invalid Hermes attach protocols.");
        var revision = RequiredString(endpoint, "code_sha");
        if (!string.Equals(revision, SupportedRevision, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The Hermes gateway revision does not match the pinned probe revision.");
        if (root.TryGetProperty("client_code_sha", out var clientRevision) &&
            clientRevision.ValueKind == JsonValueKind.String &&
            !string.Equals(clientRevision.GetString(), revision, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The Hermes CLI and running gateway revisions differ.");
        return new GatewayBootstrap(url, new[] { values[0]!, values[1]! },
            RequiredString(endpoint, "profile_id"), RequiredString(endpoint, "instance_id"));
    }

    public static async Task<GatewayBootstrap> ObtainAsync(string executable, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(executable)) throw new ArgumentException("A Hermes executable is required.", nameof(executable));
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("gateway");
        start.ArgumentList.Add("attach");
        start.ArgumentList.Add("--json");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the Hermes CLI.");
        process.StandardInput.Close();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var outputTask = ReadBoundedAsync(process.StandardOutput, deadline.Token);
            var errorTask = ReadBoundedAsync(process.StandardError, deadline.Token);
            await Task.WhenAll(outputTask, errorTask, process.WaitForExitAsync(deadline.Token));
            if (process.ExitCode != 0)
                throw new InvalidOperationException("Hermes attach failed; verify that the gateway is running for this OS user.");
            return Parse(await outputTask);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var buffer = new char[1024];
        var output = new System.Text.StringBuilder();
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) != 0)
        {
            if (output.Length + count > 65536) throw new InvalidDataException("Hermes attach output exceeds the limit.");
            output.Append(buffer, 0, count);
        }
        return output.ToString();
    }

    private static bool IsLoopback(string host) =>
        IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);

    private static string RequiredString(JsonElement value, string name)
    {
        if (!value.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(property.GetString()) || property.GetString()!.Length > 1024)
            throw new InvalidDataException("Invalid Hermes attach metadata.");
        return property.GetString()!;
    }
}
