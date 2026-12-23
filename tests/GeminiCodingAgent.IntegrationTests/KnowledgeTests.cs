using System.Net;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Conversations;
using GeminiCodingAgent.Application.Features.Knowledge;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

/// <summary>Phase 6: indexing into pgvector, semantic search, the search_knowledge tool and conversation memory.</summary>
[Collection(PostgresCollection.Name)]
public sealed class KnowledgeTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly ApiFactory _factory = new(postgres);
    private readonly AgentTestProject _project = new();
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        _project.Write("src/Billing/InvoiceCalculator.cs", """
            namespace Shop.Billing;

            /// <summary>Calculates invoice totals including tax.</summary>
            public sealed class InvoiceCalculator
            {
                public decimal Total(decimal net, decimal taxRate) => net + (net * taxRate);
            }
            """);
        _project.Write("src/Accounts/LoginController.cs", """
            namespace Shop.Accounts;

            public sealed class LoginController
            {
                public string SignIn(string user, string password) => "token";
            }
            """);
        _project.Write("docs/notes.md", "Release notes: the shipping label printer was replaced.\n");
        _project.Write(".env", "GEMINI_API_KEY=invoice-tax-secret");
        _project.Write("node_modules/lib/invoice.js", "module.exports = 'invoice tax total';");
        _client = await _factory.CreateAuthenticatedClientAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        _project.Dispose();
    }

    [Fact]
    public async Task Indexing_is_incremental_and_search_finds_code_by_meaning()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, ct);

        var before = await _client.GetFromJsonAsync<IndexStatusDto>($"/api/workspaces/{workspaceId}/index-status", ct);
        Assert.Equal("not-indexed", before!.State);

        var first = await IndexAsync(workspaceId, ct);
        Assert.Equal("completed", first.State);
        Assert.Equal(3, first.IndexedFiles);
        Assert.Equal(3, first.CurrentRun!.FilesIndexed);
        Assert.True(first.Chunks >= 3);

        var result = await SearchAsync(new KnowledgeSearchRequest("calculate the invoice total with tax", workspaceId, "code"), ct);
        Assert.True(result.WorkspaceIndexed);
        var best = result.Code[0];
        Assert.Equal("src/Billing/InvoiceCalculator.cs", best.Path);
        Assert.Equal("InvoiceCalculator", best.Symbol);
        Assert.Equal(3, best.StartLine);
        Assert.DoesNotContain(result.Code, h => h.Path.Contains(".env", StringComparison.Ordinal) || h.Path.Contains("node_modules", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Code, h => h.Content.Contains("invoice-tax-secret", StringComparison.Ordinal));

        // Nothing changed: nothing is embedded again.
        var unchanged = await IndexAsync(workspaceId, ct);
        Assert.Equal(0, unchanged.CurrentRun!.FilesIndexed);

        // One file changed, one deleted.
        _project.Write("docs/notes.md", "Release notes: password reset emails now expire after one hour.\n");
        File.Delete(_project.Path("src/Accounts/LoginController.cs"));
        var updated = await IndexAsync(workspaceId, ct);
        Assert.Equal(1, updated.CurrentRun!.FilesIndexed);
        Assert.Equal(1, updated.CurrentRun.FilesRemoved);
        Assert.Equal(2, updated.IndexedFiles);

        var after = await SearchAsync(new KnowledgeSearchRequest("password reset expire", workspaceId, "code"), ct);
        Assert.Equal("docs/notes.md", after.Code[0].Path);
        Assert.DoesNotContain(after.Code, h => h.Path == "src/Accounts/LoginController.cs");
    }

    [Fact]
    public async Task The_agent_can_use_search_knowledge()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, ct);
        await IndexAsync(workspaceId, ct);

        var run = await AgentApi.StartAsync(_client, workspaceId,
            "Find the tax code\ncall: search_knowledge " + AgentApi.Json(new { query = "invoice total including tax" }), ct);
        run = await AgentApi.WaitAsync(_client, run.Id, ct);

        Assert.Equal("completed", run.Status);
        var steps = await AgentApi.StepsAsync(_client, run.Id, ct);
        var result = steps.Single(s => s.Kind == "tool-result" && s.ToolName == "search_knowledge");
        Assert.Equal("succeeded", result.Outcome);
        Assert.Contains("src/Billing/InvoiceCalculator.cs:3-7", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_without_an_index_says_so()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, ct);

        var result = await SearchAsync(new KnowledgeSearchRequest("anything", workspaceId, "code"), ct);

        Assert.False(result.WorkspaceIndexed);
        Assert.Empty(result.Code);
    }

    [Fact]
    public async Task Conversations_are_summarized_and_found_by_meaning()
    {
        var ct = TestContext.Current.CancellationToken;
        var shipping = await CreateConversationAsync("Shipping", ct);
        await SendAsync(shipping, "How do I print shipping labels for parcels?", ct);
        await SendAsync(shipping, "And for international parcels?", ct);
        var cooking = await CreateConversationAsync("Other", ct);
        await SendAsync(cooking, "Explain the database migration rollback", ct);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"/api/conversations/{cooking}/summarize", null, ct)).StatusCode);

        // The first conversation reached 4 messages, so it is summarized in the background.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        KnowledgeSearchResultDto result;
        do
        {
            await Task.Delay(200, ct);
            result = await SearchAsync(new KnowledgeSearchRequest("printing parcel labels"), ct);
        }
        while (result.Conversations.All(c => c.ConversationId != shipping) && DateTime.UtcNow < deadline);

        Assert.Equal(shipping, result.Conversations[0].ConversationId);
        Assert.Equal("How do I print shipping labels for parcels?", result.Conversations[0].Title);

        // A past conversation can be added as context to a new message.
        var next = await CreateConversationAsync("Follow-up", ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/conversations/{next}/messages")
        {
            Content = JsonContent.Create(new SendMessageRequest("Continue where we left off", null, [shipping])),
        };
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = await SseReader.ReadAllAsync(response, ct);
        Assert.Equal("completed", events[^1].Data.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Other_users_cannot_index_or_search_a_workspace()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, ct);
        var stranger = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync($"/api/workspaces/{workspaceId}/index", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"/api/workspaces/{Guid.NewGuid()}/index", null, ct)).StatusCode);
        var bad = await _client.PostAsJsonAsync("/api/knowledge/search", new KnowledgeSearchRequest(" ", workspaceId), ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    private async Task<IndexStatusDto> IndexAsync(Guid workspaceId, CancellationToken ct)
    {
        var response = await _client.PostAsync($"/api/workspaces/{workspaceId}/index", null, ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            var status = (await _client.GetFromJsonAsync<IndexStatusDto>($"/api/workspaces/{workspaceId}/index-status", ct))!;
            if (status.State is "completed" or "failed")
            {
                Assert.Null(status.CurrentRun?.Error);
                return status;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Indexing is still '{status.State}'.");
            await Task.Delay(100, ct);
        }
    }

    private async Task<KnowledgeSearchResultDto> SearchAsync(KnowledgeSearchRequest request, CancellationToken ct)
    {
        var response = await _client.PostAsJsonAsync("/api/knowledge/search", request, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<KnowledgeSearchResultDto>(ct))!;
    }

    private async Task<Guid> CreateConversationAsync(string? title, CancellationToken ct)
    {
        var response = await _client.PostAsJsonAsync("/api/conversations", new CreateConversationRequest(null), ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        _ = title;
        return (await response.Content.ReadFromJsonAsync<ConversationDto>(ct))!.Id;
    }

    private async Task SendAsync(Guid conversationId, string content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/conversations/{conversationId}/messages")
        {
            Content = JsonContent.Create(new SendMessageRequest(content)),
        };
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await SseReader.ReadAllAsync(response, ct);
    }
}
