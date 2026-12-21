using System.Net.Http.Headers;
using System.Net.Mime;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Infrastructure.AI.Gemini;

/// <summary>
/// Gemini adapter using the REST generateContent API (streamGenerateContent with alt=sse).
/// All Gemini-specific types stay in this folder.
/// </summary>
internal sealed class GeminiChatService(HttpClient http, IOptions<GeminiOptions> options) : IAIChatService
{
    public const string ApiKeyHeader = "x-goog-api-key";
    private const int MaxErrorBodyChars = 4000;

    public async Task<AIResponse> GetResponseAsync(AIRequest request, CancellationToken cancellationToken)
    {
        await foreach (var chunk in StreamResponseAsync(request, cancellationToken))
        {
            if (chunk is AIStreamCompleted completed)
            {
                return completed.Response;
            }
        }

        throw new AIProviderException("The Gemini response ended unexpectedly.");
    }

    public async IAsyncEnumerable<AIStreamChunk> StreamResponseAsync(
        AIRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var apiKey = options.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new AIProviderException(
                "The Gemini API key is not configured. Set it with: " +
                "dotnet user-secrets set \"Gemini:ApiKey\" \"<key>\" --id gemini-coding-agent");
        }

        using var response = await SendAsync(request, apiKey, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var accumulator = new GeminiTurnAccumulator();
        var data = new StringBuilder();

        while (true)
        {
            var line = await ReadLineAsync(reader, cancellationToken);
            if (line is null || line.Length == 0)
            {
                // A blank line ends one SSE event; end of stream flushes the last one.
                if (data.Length > 0)
                {
                    var delta = accumulator.Add(ParseChunk(data.ToString()));
                    data.Clear();
                    if (delta.Length > 0)
                    {
                        yield return new AITextDelta(delta);
                    }
                }

                if (line is null)
                {
                    break;
                }

                continue;
            }

            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length > 0)
                {
                    data.Append('\n');
                }

                data.Append(line.AsSpan(5).TrimStart(' '));
            }

            // Other SSE fields (event:, id:, comments) are not used by Gemini.
        }

        if (accumulator.FinishReason is null)
        {
            throw new AIProviderException("The Gemini stream ended before the response was finished.");
        }

        yield return new AIStreamCompleted(accumulator.Build(request.Model));
    }

    private async Task<HttpResponseMessage> SendAsync(AIRequest request, string apiKey, CancellationToken ct)
    {
        var body = GeminiRequestBuilder.Build(request).ToJsonString();
        using var message = new HttpRequestMessage(
            HttpMethod.Post,
            $"models/{Uri.EscapeDataString(request.Model)}:streamGenerateContent?alt=sse")
        {
            Content = new StringContent(body, Encoding.UTF8, MediaTypeNames.Application.Json),
        };
        message.Headers.Add(ApiKeyHeader, apiKey);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException
            or Polly.Timeout.TimeoutRejectedException or Polly.CircuitBreaker.BrokenCircuitException)
        {
            throw new AIProviderException("Could not reach the Gemini API. Check the network connection and try again.", null, ex);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            var detail = await ReadErrorMessageAsync(response, ct);
            throw new AIProviderException(DescribeError(status, detail), status);
        }
    }

    private static string DescribeError(int status, string? detail)
    {
        var hint = status switch
        {
            400 => "The request was rejected",
            401 or 403 => "The Gemini API key is invalid or not allowed to use this model",
            404 => "The configured Gemini model was not found",
            429 => "Gemini rate limit or quota reached; wait and try again",
            _ when status >= 500 => "Gemini had a server error; try again",
            _ => "Gemini returned an error",
        };
        return string.IsNullOrWhiteSpace(detail) ? $"{hint} (HTTP {status})." : $"{hint} (HTTP {status}): {detail}";
    }

    private static async Task<string?> ReadErrorMessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (text.Length > MaxErrorBodyChars)
            {
                text = text[..MaxErrorBodyChars];
            }

            try
            {
                var node = JsonNode.Parse(text);
                if ((string?)node?["error"]?["message"] is { } message)
                {
                    return message;
                }
            }
            catch (JsonException)
            {
                // Not JSON: use the raw text.
            }

            return text.Trim();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return null;
        }
    }

    private static async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            return await reader.ReadLineAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException)
        {
            throw new AIProviderException("The connection to Gemini was lost while streaming.", null, ex);
        }
    }

    private static JsonNode ParseChunk(string json)
    {
        try
        {
            return JsonNode.Parse(json) ?? throw new AIProviderException("Gemini sent an empty stream event.");
        }
        catch (JsonException ex)
        {
            throw new AIProviderException("Gemini sent a stream event that is not valid JSON.", null, ex);
        }
    }
}
