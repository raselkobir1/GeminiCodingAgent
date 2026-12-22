using System.Net;
using System.Text;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Infrastructure.AI.Gemini;
using GeminiCodingAgent.Infrastructure.Options;

namespace GeminiCodingAgent.UnitTests.AI;

public sealed class GeminiChatServiceTests
{
    private static readonly AIRequest Request = new("gemini-helium", null, [new AIMessage(AIRole.User, "Hi")]);

    [Fact]
    public async Task Streams_deltas_then_completed_response()
    {
        var sse = string.Join("\n\n",
            """data: {"candidates":[{"content":{"role":"model","parts":[{"text":"Hel"}]}}]}""",
            """data: {"candidates":[{"content":{"role":"model","parts":[{"text":"lo"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":3,"candidatesTokenCount":1,"totalTokenCount":4}}""") + "\n\n";
        var handler = new StubHandler(HttpStatusCode.OK, sse, "text/event-stream");
        var service = Create(handler);

        var chunks = await Collect(service.StreamResponseAsync(Request, TestContext.Current.CancellationToken));

        Assert.Equal(["Hel", "lo"], chunks.OfType<AITextDelta>().Select(d => d.Text));
        var completed = Assert.IsType<AIStreamCompleted>(chunks[^1]);
        Assert.Equal("Hello", completed.Response.Text);
        Assert.Equal(4, completed.Response.Usage!.TotalTokens);

        var sent = handler.LastRequest!;
        Assert.Equal("test-key", sent.Headers.GetValues(GeminiChatService.ApiKeyHeader).Single());
        Assert.Contains("models/gemini-helium:streamGenerateContent", sent.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("test-key", sent.RequestUri!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Http_error_becomes_provider_exception_with_message()
    {
        var handler = new StubHandler(HttpStatusCode.TooManyRequests, """{"error":{"code":429,"message":"Quota exceeded"}}""", "application/json");
        var service = Create(handler);

        var ex = await Assert.ThrowsAsync<AIProviderException>(() =>
            Collect(service.StreamResponseAsync(Request, TestContext.Current.CancellationToken)));

        Assert.Equal(429, ex.StatusCode);
        Assert.Contains("Quota exceeded", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_api_key_fails_without_calling_gemini()
    {
        var handler = new StubHandler(HttpStatusCode.OK, string.Empty, "text/event-stream");
        var service = Create(handler, apiKey: string.Empty);

        var ex = await Assert.ThrowsAsync<AIProviderException>(() =>
            Collect(service.StreamResponseAsync(Request, TestContext.Current.CancellationToken)));

        Assert.Contains("user-secrets", ex.Message, StringComparison.Ordinal);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task Stream_without_finish_reason_is_an_error()
    {
        var handler = new StubHandler(
            HttpStatusCode.OK, "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Hi\"}]}}]}\n\n", "text/event-stream");
        var service = Create(handler);

        await Assert.ThrowsAsync<AIProviderException>(() =>
            Collect(service.StreamResponseAsync(Request, TestContext.Current.CancellationToken)));
    }

    private static GeminiChatService Create(StubHandler handler, string apiKey = "test-key") =>
        new(
            new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") },
            Microsoft.Extensions.Options.Options.Create(new GeminiOptions { ApiKey = apiKey }));

    private static async Task<List<AIStreamChunk>> Collect(IAsyncEnumerable<AIStreamChunk> stream)
    {
        var list = new List<AIStreamChunk>();
        await foreach (var chunk in stream)
        {
            list.Add(chunk);
        }

        return list;
    }

    private sealed class StubHandler(HttpStatusCode status, string body, string mediaType) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, mediaType),
            });
        }
    }
}
