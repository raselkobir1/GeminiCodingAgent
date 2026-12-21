using System.Net;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Conversations;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class ChatTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly ApiFactory _factory = new(postgres);
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() =>
        _client = await _factory.CreateAuthenticatedClientAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Sending_a_message_streams_the_answer_and_saves_both_messages()
    {
        var ct = TestContext.Current.CancellationToken;
        var conversation = await CreateConversationAsync(null, ct);

        var events = await SendAsync(conversation.Id, "Explain Clean Architecture", ct);

        Assert.Equal("message-start", events[0].Event);
        Assert.Equal("Explain Clean Architecture", events[0].Data.GetProperty("conversationTitle").GetString());
        var text = string.Concat(events.Where(e => e.Event == "text-delta").Select(e => e.Data.GetProperty("text").GetString()));
        Assert.Equal("Fake answer (1 message(s) in context): Explain Clean Architecture", text);
        Assert.Contains(events, e => e.Event == "usage");
        Assert.Equal("message-end", events[^1].Event);
        Assert.Equal("completed", events[^1].Data.GetProperty("status").GetString());

        var messages = await _client.GetFromJsonAsync<List<MessageDto>>($"/api/conversations/{conversation.Id}/messages", ct);
        Assert.NotNull(messages);
        Assert.Equal(["user", "assistant"], messages.Select(m => m.Role));
        Assert.Equal(text, messages[1].Content);
        Assert.Equal("completed", messages[1].Status);
    }

    [Fact]
    public async Task Follow_up_messages_include_the_conversation_history()
    {
        var ct = TestContext.Current.CancellationToken;
        var conversation = await CreateConversationAsync("History", ct);

        await SendAsync(conversation.Id, "First", ct);
        var events = await SendAsync(conversation.Id, "Second", ct);

        var text = string.Concat(events.Where(e => e.Event == "text-delta").Select(e => e.Data.GetProperty("text").GetString()));
        Assert.StartsWith("Fake answer (3 message(s) in context)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provider_failure_is_streamed_as_error_and_saved_as_failed()
    {
        var ct = TestContext.Current.CancellationToken;
        var conversation = await CreateConversationAsync("Errors", ct);

        var events = await SendAsync(conversation.Id, "please fail [fake-error]", ct);

        Assert.Contains(events, e => e.Event == "error");
        Assert.Equal("failed", events[^1].Data.GetProperty("status").GetString());
        var messages = await _client.GetFromJsonAsync<List<MessageDto>>($"/api/conversations/{conversation.Id}/messages", ct);
        Assert.Equal("failed", messages![1].Status);
    }

    [Fact]
    public async Task Invalid_requests_return_problem_details_before_streaming()
    {
        var ct = TestContext.Current.CancellationToken;
        var conversation = await CreateConversationAsync("Validation", ct);

        var empty = await _client.PostAsJsonAsync($"/api/conversations/{conversation.Id}/messages", new SendMessageRequest("  "), ct);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("application/problem+json", empty.Content.Headers.ContentType!.MediaType);

        var missing = await _client.PostAsJsonAsync($"/api/conversations/{Guid.NewGuid()}/messages", new SendMessageRequest("hi"), ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Conversations_can_be_searched_renamed_and_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        var conversation = await CreateConversationAsync("Kubernetes notes", ct);
        await SendAsync(conversation.Id, "How do pgvector indexes work?", ct);
        await CreateConversationAsync("Unrelated", ct);

        var byTitle = await _client.GetFromJsonAsync<PagedResult<ConversationDto>>("/api/conversations?search=kubernetes", ct);
        Assert.Equal([conversation.Id], byTitle!.Items.Select(c => c.Id));

        var byMessage = await _client.GetFromJsonAsync<PagedResult<ConversationDto>>("/api/conversations?search=pgvector", ct);
        Assert.Equal([conversation.Id], byMessage!.Items.Select(c => c.Id));

        var renamed = await _client.PatchAsJsonAsync($"/api/conversations/{conversation.Id}", new RenameConversationRequest("Renamed"), ct);
        Assert.Equal("Renamed", (await renamed.Content.ReadFromJsonAsync<ConversationDto>(ct))!.Title);

        var deleted = await _client.DeleteAsync($"/api/conversations/{conversation.Id}", ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/conversations/{conversation.Id}", ct)).StatusCode);
    }

    private async Task<ConversationDto> CreateConversationAsync(string? title, CancellationToken ct)
    {
        var response = await _client.PostAsJsonAsync("/api/conversations", new CreateConversationRequest(title), ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ConversationDto>(ct))!;
    }

    private async Task<List<SseEvent>> SendAsync(Guid conversationId, string content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/conversations/{conversationId}/messages")
        {
            Content = JsonContent.Create(new SendMessageRequest(content)),
        };
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
        return await SseReader.ReadAllAsync(response, ct);
    }
}
