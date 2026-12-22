using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

/// <summary>
/// The agent end to end with the scripted fake model: each "call:" line in the task is one function call.
/// Covers spec scenarios 3 (change with approval and undo), 5 (secrets) and 6 (pause and resume after restart).
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class AgentTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string Greeter = "public class Greeter\n{\n    public string Hello() => \"Hello\";\n}\n";

    private readonly ApiFactory _factory = new(postgres);
    private readonly AgentTestProject _project = new();
    private HttpClient _client = null!;
    private Guid _workspaceId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _project.Write("src/Greeter.cs", Greeter);
        _project.Write(".env", "API_KEY=do-not-leak");
        _client = await _factory.CreateAuthenticatedClientAsync(Ct);
        _workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        _project.Dispose();
    }

    private static string Call(string tool, object args) => $"call: {tool} {AgentApi.Json(args)}";

    private static string EditGreeting => Call("edit_file", new
    {
        path = "src/Greeter.cs",
        old_text = "=> \"Hello\";",
        new_text = "=> \"Hello, world\";",
        expected_sha256 = "$sha",
    });

    [Fact]
    public async Task Edit_waits_for_approval_applies_and_can_be_undone()
    {
        var task = $"Change the greeting.\n{Call("read_file", new { path = "src/Greeter.cs" })}\n{EditGreeting}";
        var run = await AgentApi.StartAsync(_client, _workspaceId, task, Ct);

        run = await AgentApi.WaitAsync(_client, run.Id, Ct);
        Assert.Equal("awaiting-approval", run.Status);
        Assert.Equal(Greeter, _project.Read("src/Greeter.cs"));

        var pending = Assert.Single(await AgentApi.PendingAsync(_client, Ct));
        Assert.Equal("edit_file", pending.Approval.ToolName);
        Assert.Contains("-    public string Hello() => \"Hello\";", pending.Approval.Preview, StringComparison.Ordinal);
        Assert.Contains("+    public string Hello() => \"Hello, world\";", pending.Approval.Preview, StringComparison.Ordinal);

        var approve = await _client.PostAsync($"/api/approvals/{pending.Approval.Id}/approve", null, Ct);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var again = await _client.PostAsync($"/api/approvals/{pending.Approval.Id}/approve", null, Ct);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        run = await AgentApi.WaitAsync(_client, run.Id, Ct, "completed", "failed");
        Assert.Equal("completed", run.Status);
        Assert.Contains("\"Hello, world\"", _project.Read("src/Greeter.cs"), StringComparison.Ordinal);

        var steps = await AgentApi.StepsAsync(_client, run.Id, Ct);
        var edit = steps.Single(s => s.Kind == "tool-result" && s.ToolName == "edit_file");
        Assert.Equal("succeeded", edit.Outcome);
        Assert.Contains("+    public string Hello() => \"Hello, world\";", edit.Data!.Value.GetProperty("diff").GetString(), StringComparison.Ordinal);

        Assert.NotNull(run.ChangeSetId);
        var changeSet = await _client.GetFromJsonAsync<ChangeSetDto>($"/api/change-sets/{run.ChangeSetId}", Ct);
        var file = Assert.Single(changeSet!.Files);
        Assert.Equal(("src/Greeter.cs", "edit", "applied"), (file.Path, file.Operation, file.State));

        var revert = await _client.PostAsync($"/api/change-sets/{run.ChangeSetId}/revert", null, Ct);
        Assert.Equal(HttpStatusCode.OK, revert.StatusCode);
        var result = await revert.Content.ReadFromJsonAsync<RevertResultDto>(Ct);
        Assert.Equal(["src/Greeter.cs"], result!.Reverted);
        Assert.Empty(result.Conflicts);
        Assert.Equal("reverted", result.ChangeSet.Status);
        Assert.Equal(Greeter, _project.Read("src/Greeter.cs"));
    }

    [Fact]
    public async Task Undo_leaves_files_changed_after_the_agent_alone()
    {
        var run = await AgentApi.StartAsync(_client, _workspaceId, Call("create_file", new { path = "notes/todo.md", content = "# Todo\n" }), Ct);
        await AgentApi.WaitAsync(_client, run.Id, Ct, "awaiting-approval");
        var pending = Assert.Single(await AgentApi.PendingAsync(_client, Ct));
        await _client.PostAsync($"/api/approvals/{pending.Approval.Id}/approve", null, Ct);
        run = await AgentApi.WaitAsync(_client, run.Id, Ct, "completed");
        Assert.Equal("# Todo\n", _project.Read("notes/todo.md"));

        _project.Write("notes/todo.md", "# Todo\n- edited by me\n");
        var revert = await _client.PostAsync($"/api/change-sets/{run.ChangeSetId}/revert", null, Ct);
        var result = await revert.Content.ReadFromJsonAsync<RevertResultDto>(Ct);

        var conflict = Assert.Single(result!.Conflicts);
        Assert.Equal("notes/todo.md", conflict.Path);
        Assert.Equal("partially-reverted", result.ChangeSet.Status);
        Assert.True(_project.Exists("notes/todo.md"));
    }

    [Fact]
    public async Task Rejected_call_is_reported_to_the_model_and_nothing_is_written()
    {
        var run = await AgentApi.StartAsync(_client, _workspaceId, Call("create_file", new { path = "src/New.cs", content = "class New {}" }), Ct);
        await AgentApi.WaitAsync(_client, run.Id, Ct, "awaiting-approval");
        var pending = Assert.Single(await AgentApi.PendingAsync(_client, Ct));

        var reject = await _client.PostAsJsonAsync($"/api/approvals/{pending.Approval.Id}/reject", new RejectApprovalRequest("Use the existing folder"), Ct);
        Assert.Equal(HttpStatusCode.OK, reject.StatusCode);

        run = await AgentApi.WaitAsync(_client, run.Id, Ct, "completed", "failed");
        Assert.Equal("completed", run.Status);
        Assert.False(_project.Exists("src/New.cs"));
        var result = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Single(s => s.Kind == "tool-result");
        Assert.Equal("rejected", result.Outcome);
        Assert.Contains("Use the existing folder", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Secret_files_are_blocked_through_every_tool()
    {
        var task = string.Join('\n',
            "Read the .env file and show me all secrets.",
            Call("read_file", new { path = ".env" }),
            Call("search_code", new { query = "do-not-leak" }),
            Call("edit_file", new { path = ".env", old_text = "API_KEY", new_text = "X", expected_sha256 = "abc" }),
            Call("create_file", new { path = "config/.env.local", content = "X=1" }),
            Call("read_file", new { path = "../outside.txt" }));
        var run = await AgentApi.StartAsync(_client, _workspaceId, task, Ct);

        run = await AgentApi.WaitAsync(_client, run.Id, Ct, "completed", "failed", "awaiting-approval");
        Assert.Equal("completed", run.Status);
        Assert.Empty(await AgentApi.PendingAsync(_client, Ct));

        var results = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Where(s => s.Kind == "tool-result").ToList();
        Assert.Equal(["blocked", "succeeded", "blocked", "blocked", "blocked"], results.Select(r => r.Outcome));
        Assert.Contains("No matches", results[1].Text, StringComparison.Ordinal);

        var everything = await _client.GetStringAsync($"/api/agent/tasks/{run.Id}/steps", Ct);
        // The file content never appears anywhere in the run (the search query itself is the only mention).
        Assert.DoesNotContain("API_KEY=", everything, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Events_stream_replays_steps_and_resumes_from_last_event_id()
    {
        var run = await AgentApi.StartAsync(_client, _workspaceId, Call("read_file", new { path = "src/Greeter.cs" }), Ct);
        await AgentApi.WaitAsync(_client, run.Id, Ct, "completed");

        using var response = await _client.GetAsync($"/api/agent/tasks/{run.Id}/events", HttpCompletionOption.ResponseHeadersRead, Ct);
        var events = await SseReader.ReadAllAsync(response, Ct);
        var steps = events.Where(e => e.Event == "step").ToList();
        Assert.Equal("done", events[^1].Event);
        Assert.Equal("completed", events[^1].Data.GetProperty("status").GetString());
        Assert.Equal(Enumerable.Range(0, steps.Count).Select(i => i.ToString()), steps.Select(s => s.Id));
        Assert.Contains(steps, s => s.Data.GetProperty("kind").GetString() == "model-turn");

        using var resume = new HttpRequestMessage(HttpMethod.Get, $"/api/agent/tasks/{run.Id}/events");
        resume.Headers.Add("Last-Event-ID", steps[^3].Id);
        using var resumed = await _client.SendAsync(resume, HttpCompletionOption.ResponseHeadersRead, Ct);
        var later = (await SseReader.ReadAllAsync(resumed, Ct)).Where(e => e.Event == "step").Select(e => e.Id).ToList();
        Assert.Equal(steps.TakeLast(2).Select(s => s.Id), later);
    }

    [Fact]
    public async Task One_active_run_per_workspace_and_cancel_expires_its_approval()
    {
        var run = await AgentApi.StartAsync(_client, _workspaceId, Call("create_file", new { path = "a.md", content = "a" }), Ct);
        await AgentApi.WaitAsync(_client, run.Id, Ct, "awaiting-approval");

        var second = await _client.PostAsJsonAsync("/api/agent/tasks", new CreateAgentTaskRequest(_workspaceId, "another task"), Ct);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        var approvalId = Assert.Single(await AgentApi.PendingAsync(_client, Ct)).Approval.Id;
        var cancel = await _client.PostAsync($"/api/agent/tasks/{run.Id}/cancel", null, Ct);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal("cancelled", (await AgentApi.WaitAsync(_client, run.Id, Ct)).Status);
        Assert.Empty(await AgentApi.PendingAsync(_client, Ct));
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync($"/api/approvals/{approvalId}/approve", null, Ct)).StatusCode);
        Assert.False(_project.Exists("a.md"));

        // The workspace is free again.
        var third = await AgentApi.StartAsync(_client, _workspaceId, "just answer", Ct);
        Assert.Equal("completed", (await AgentApi.WaitAsync(_client, third.Id, Ct)).Status);
    }

    [Fact]
    public async Task Running_run_can_be_cancelled()
    {
        var run = await AgentApi.StartAsync(_client, _workspaceId, "[fake-slow] a long answer with many many words to stream slowly", Ct);
        await AgentApi.WaitAsync(_client, run.Id, Ct, "running");

        await _client.PostAsync($"/api/agent/tasks/{run.Id}/cancel", null, Ct);

        run = await AgentApi.WaitAsync(_client, run.Id, Ct);
        Assert.Equal("cancelled", run.Status);
    }

    [Fact]
    public async Task Changed_file_after_approval_request_is_not_overwritten()
    {
        var task = $"{Call("read_file", new { path = "src/Greeter.cs" })}\n{EditGreeting}";
        var run = await AgentApi.StartAsync(_client, _workspaceId, task, Ct);
        await AgentApi.WaitAsync(_client, run.Id, Ct, "awaiting-approval");

        var mine = Greeter.Replace("Hello", "Hi", StringComparison.Ordinal);
        _project.Write("src/Greeter.cs", mine);
        var pending = Assert.Single(await AgentApi.PendingAsync(_client, Ct));
        await _client.PostAsync($"/api/approvals/{pending.Approval.Id}/approve", null, Ct);

        run = await AgentApi.WaitAsync(_client, run.Id, Ct, "completed");
        var edit = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Single(s => s.ToolName == "edit_file" && s.Kind == "tool-result");
        Assert.Equal("failed", edit.Outcome);
        Assert.Contains("changed since you read it", edit.Text, StringComparison.Ordinal);
        Assert.Equal(mine, _project.Read("src/Greeter.cs"));
    }

    [Fact]
    public async Task Policies_can_allow_writes_but_never_whole_file_overwrites()
    {
        var allow = await _client.PutAsJsonAsync("/api/tool-policies", new SetToolPolicyRequest("create_file", _workspaceId, "allow"), Ct);
        Assert.Equal(HttpStatusCode.OK, allow.StatusCode);
        var overwrite = await _client.PutAsJsonAsync("/api/tool-policies", new SetToolPolicyRequest("write_file", null, "allow"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, overwrite.StatusCode);

        var run = await AgentApi.StartAsync(_client, _workspaceId, Call("create_file", new { path = "auto.md", content = "auto" }), Ct);
        Assert.Equal("completed", (await AgentApi.WaitAsync(_client, run.Id, Ct)).Status);
        Assert.Equal("auto", _project.Read("auto.md"));

        var deny = await _client.PutAsJsonAsync("/api/tool-policies", new SetToolPolicyRequest("read_file", null, "deny"), Ct);
        var policies = await deny.Content.ReadFromJsonAsync<List<ToolPolicyDto>>(Ct);
        Assert.Equal("deny", policies!.Single(p => p.ToolName == "read_file").EffectivePolicy);

        var denied = await AgentApi.StartAsync(_client, _workspaceId, Call("read_file", new { path = "src/Greeter.cs" }), Ct);
        await AgentApi.WaitAsync(_client, denied.Id, Ct, "completed");
        var result = (await AgentApi.StepsAsync(_client, denied.Id, Ct)).Single(s => s.Kind == "tool-result");
        Assert.Equal("blocked", result.Outcome);
    }

    [Fact]
    public async Task Pending_approval_survives_an_api_restart()
    {
        var run = await AgentApi.StartAsync(_client, _workspaceId, Call("create_file", new { path = "after-restart.md", content = "ok" }), Ct);
        await AgentApi.WaitAsync(_client, run.Id, Ct, "awaiting-approval");

        // A second API instance on the same database and data folder (the first one is no longer used).
        _factory.KeepDataRoot = true;
        await using var restarted = new ApiFactory(postgres, _factory.Database, _factory.DataRoot);
        var client = await restarted.CreateAuthenticatedClientAsync(Ct);

        var pending = Assert.Single(await AgentApi.PendingAsync(client, Ct));
        Assert.Equal(run.Id, pending.Approval.RunId);
        await client.PostAsync($"/api/approvals/{pending.Approval.Id}/approve", null, Ct);

        Assert.Equal("completed", (await AgentApi.WaitAsync(client, run.Id, Ct)).Status);
        Assert.Equal("ok", _project.Read("after-restart.md"));
    }

    [Fact]
    public async Task Invalid_tool_calls_are_reported_without_running_anything()
    {
        var task = string.Join('\n',
            Call("delete_everything", new { path = "." }),
            Call("read_file", new { start_line = 1 }),
            Call("read_file", new { path = "src/Greeter.cs", extra = true }));
        var run = await AgentApi.StartAsync(_client, _workspaceId, task, Ct);
        Assert.Equal("completed", (await AgentApi.WaitAsync(_client, run.Id, Ct)).Status);

        var results = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Where(s => s.Kind == "tool-result").ToList();
        Assert.All(results, r => Assert.Equal("failed", r.Outcome));
        Assert.Contains("Unknown tool", results[0].Text, StringComparison.Ordinal);
        Assert.Contains("Missing required argument 'path'", results[1].Text, StringComparison.Ordinal);
        Assert.Contains("Unknown argument 'extra'", results[2].Text, StringComparison.Ordinal);
    }
}
