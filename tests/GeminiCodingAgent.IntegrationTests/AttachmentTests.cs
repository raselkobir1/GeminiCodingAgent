using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Features.Attachments;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Conversations;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class AttachmentTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly ApiFactory _factory = new(postgres);
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() =>
        _client = await _factory.CreateAuthenticatedClientAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Attached_file_is_sent_with_the_message_and_shown_in_history()
    {
        var ct = TestContext.Current.CancellationToken;
        var attachment = await UploadAsync("Program.cs", "class Program { }", ct);
        var conversation = await (await _client.PostAsJsonAsync("/api/conversations", new CreateConversationRequest("Files"), ct))
            .Content.ReadFromJsonAsync<ConversationDto>(ct);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/conversations/{conversation!.Id}/messages")
        {
            Content = JsonContent.Create(new SendMessageRequest("Review this", [attachment.Id])),
        };
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var events = await SseReader.ReadAllAsync(response, ct);
        var text = string.Concat(events.Where(e => e.Event == "text-delta").Select(e => e.Data.GetProperty("text").GetString()));
        Assert.Contains("files: Program.cs", text, StringComparison.Ordinal);

        var messages = await _client.GetFromJsonAsync<List<MessageDto>>($"/api/conversations/{conversation.Id}/messages", ct);
        Assert.Equal("Program.cs", Assert.Single(messages![0].Attachments).FileName);

        // A sent attachment cannot be reused or deleted.
        var reuse = await _client.PostAsJsonAsync(
            $"/api/conversations/{conversation.Id}/messages", new SendMessageRequest("again", [attachment.Id]), ct);
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.DeleteAsync($"/api/attachments/{attachment.Id}", ct)).StatusCode);
    }

    [Fact]
    public async Task Secret_and_unsupported_files_are_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(HttpStatusCode.BadRequest, (await PostFileAsync(".env", "KEY=1", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostFileAsync("tool.exe", "MZ", ct)).StatusCode);
    }

    [Fact]
    public async Task Unsent_attachment_can_be_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        var attachment = await UploadAsync("notes.md", "# notes", ct);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/attachments/{attachment.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/attachments/{attachment.Id}", ct)).StatusCode);
    }

    private async Task<AttachmentDto> UploadAsync(string name, string content, CancellationToken ct)
    {
        var response = await PostFileAsync(name, content, ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AttachmentDto>(ct))!;
    }

    private Task<HttpResponseMessage> PostFileAsync(string name, string content, CancellationToken ct)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", name);
        return _client.PostAsync("/api/attachments", form, ct);
    }
}
