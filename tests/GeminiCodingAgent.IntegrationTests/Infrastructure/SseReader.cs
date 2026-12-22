using System.Text.Json;

namespace GeminiCodingAgent.IntegrationTests.Infrastructure;

public sealed record SseEvent(string Event, JsonElement Data, string? Id = null);

public static class SseReader
{
    /// <summary>Reads a whole SSE response into events (heartbeat comments are skipped).</summary>
    public static async Task<List<SseEvent>> ReadAllAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var events = new List<SseEvent>();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        string? eventName = null;
        string? data = null;
        string? id = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.Length == 0)
            {
                if (eventName is not null && data is not null)
                {
                    events.Add(new SseEvent(eventName, JsonDocument.Parse(data).RootElement.Clone(), id));
                }

                eventName = null;
                data = null;
                id = null;
            }
            else if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                eventName = line["event: ".Length..];
            }
            else if (line.StartsWith("id: ", StringComparison.Ordinal))
            {
                id = line["id: ".Length..];
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                data = line["data: ".Length..];
            }
        }

        return events;
    }
}
