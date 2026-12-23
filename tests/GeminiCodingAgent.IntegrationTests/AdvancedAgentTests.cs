using System.Net;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Conversations;
using GeminiCodingAgent.Application.Features.Usage;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

/// <summary>Phase 7: plans, specialised agents, deep mode and the usage dashboard.</summary>
[Collection(PostgresCollection.Name)]
public sealed class AdvancedAgentTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly ApiFactory _factory = new(postgres);
    private readonly AgentTestProject _project = new();
    private HttpClient _client = null!;
    private Guid _workspaceId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _project.Write("src/Calc.cs", "public static class Calc\n{\n    public static int Div(int a, int b) => a / b;\n}\n");
        _client = await _factory.CreateAuthenticatedClientAsync(Ct);
        _workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        _project.Dispose();
    }

    [Fact]
    public async Task The_agent_plan_is_kept_on_the_run()
    {
        var plan = "- [x] Read Calc.cs\n- [>] Add a zero check\n- [ ] Build";
        var run = await StartAsync("Guard against division by zero\ncall: update_plan " + AgentApi.Json(new { plan }), null);
        run = await AgentApi.WaitAsync(_client, run.Id, Ct);

        Assert.Equal("completed", run.Status);
        Assert.Equal(
            [("Read Calc.cs", "done"), ("Add a zero check", "in-progress"), ("Build", "pending")],
            run.Plan.Select(p => (p.Text, p.Status)));
        var result = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Single(s => s.ToolName == "update_plan" && s.Kind == "tool-result");
        Assert.Equal("succeeded", result.Outcome);
    }

    [Fact]
    public async Task A_reviewer_cannot_change_files_or_run_commands()
    {
        var run = await StartAsync(
            "Review Calc.cs\n" +
            "call: read_file " + AgentApi.Json(new { path = "src/Calc.cs" }) + "\n" +
            "call: create_file " + AgentApi.Json(new { path = "src/New.cs", content = "x" }) + "\n" +
            "call: dotnet_build {}",
            "reviewer");
        run = await AgentApi.WaitAsync(_client, run.Id, Ct);

        Assert.Equal("completed", run.Status);
        Assert.Equal("reviewer", run.Profile);
        var results = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Where(s => s.Kind == "tool-result").ToList();
        Assert.Equal("succeeded", results.Single(r => r.ToolName == "read_file").Outcome);
        Assert.Equal("blocked", results.Single(r => r.ToolName == "create_file").Outcome);
        Assert.Equal("blocked", results.Single(r => r.ToolName == "dotnet_build").Outcome);
        Assert.Empty(await AgentApi.PendingAsync(_client, Ct));
        Assert.False(_project.Exists("src/New.cs"));
    }

    [Fact]
    public async Task Unknown_profiles_and_modes_are_rejected()
    {
        var badProfile = await _client.PostAsJsonAsync("/api/agent/tasks", new CreateAgentTaskRequest(_workspaceId, "x", null, "boss"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badProfile.StatusCode);

        var profiles = (await _client.GetFromJsonAsync<List<GeminiCodingAgent.WebAPI.Controllers.AgentProfileDto>>("/api/agent/profiles", Ct))!;
        Assert.Equal(["general", "reviewer", "tester"], profiles.Select(p => p.Name));
        Assert.True(profiles.Single(p => p.Name == "reviewer").ReadOnly);
    }

    [Fact]
    public async Task Deep_mode_chat_uses_the_deep_model_and_usage_is_summarized()
    {
        var created = await _client.PostAsJsonAsync("/api/conversations", new CreateConversationRequest(null), Ct);
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>(Ct))!;
        using (var request = new HttpRequestMessage(HttpMethod.Post, $"/api/conversations/{conversation.Id}/messages")
        {
            Content = JsonContent.Create(new SendMessageRequest("Think hard", null, null, "deep")),
        })
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await SseReader.ReadAllAsync(response, Ct);
        }

        var messages = await _client.GetFromJsonAsync<List<MessageDto>>($"/api/conversations/{conversation.Id}/messages", Ct);
        Assert.Equal("gemini-4-carbon", messages![1].Model);

        var usage = await _client.GetFromJsonAsync<UsageSummaryDto>("/api/usage", Ct);
        Assert.Equal(30, usage!.Days.Count);
        Assert.True(usage.Totals.Calls >= 1);
        Assert.Contains(usage.Models, m => m.Name == "gemini-4-carbon");
        Assert.Contains(usage.Operations, o => o.Name == "chat");

        var bad = await _client.GetAsync("/api/usage?from=2026-02-01&to=2026-01-01", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    private async Task<AgentRunDto> StartAsync(string task, string? profile)
    {
        var response = await _client.PostAsJsonAsync("/api/agent/tasks", new CreateAgentTaskRequest(_workspaceId, task, null, profile), Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AgentRunDto>(Ct))!;
    }
}
