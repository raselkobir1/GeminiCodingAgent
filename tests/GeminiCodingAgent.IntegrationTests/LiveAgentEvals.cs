using System.Net;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Knowledge;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

/// <summary>
/// Automated evaluation against the real Gemini API (Phase 7). Skipped unless the GEMINI_API_KEY environment
/// variable is set. Each scenario checks the outcome (files, build results, cited locations), not the wording.
/// Run them with: dotnet test --filter Category=LiveAI. They make paid API calls.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "LiveAI")]
public sealed class LiveAgentEvals(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private static readonly string? ApiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
    private readonly AgentTestProject _project = new();
    private ApiFactory? _factory;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            return;
        }

        _factory = new ApiFactory(postgres);
        _factory.Settings["AI:Provider"] = "Gemini";
        _factory.Settings["Gemini:ApiKey"] = ApiKey;
        _client = await _factory.CreateAuthenticatedClientAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        _project.Dispose();
    }

    [Fact]
    public async Task Fixes_a_compile_error_and_verifies_with_a_build()
    {
        SkipWithoutKey();
        _project.Write("Calc/Calc.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        _project.Write("Calc/Calc.cs", "namespace Calc;\npublic static class Math2\n{\n    public static int Add(int a, int b) => a + b\n}\n");
        var workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, Ct);
        await AllowAsync(workspaceId, "edit_file", "dotnet_build");

        var run = await RunAsync(workspaceId, "The project Calc/Calc.csproj does not build. Fix the error and verify with a build.", null);

        Assert.Equal("completed", run.Status);
        Assert.Contains("a + b;", _project.Read("Calc/Calc.cs"), StringComparison.Ordinal);
        var builds = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Where(s => s.Kind == "tool-result" && s.ToolName == "dotnet_build").ToList();
        Assert.Equal("succeeded", builds[^1].Outcome);
    }

    [Fact]
    public async Task A_reviewer_finds_an_obvious_bug_and_cites_its_location()
    {
        SkipWithoutKey();
        _project.Write("src/Average.cs", "public static class Stats\n{\n    public static double Average(int[] values)\n    {\n        var sum = 0;\n        for (var i = 0; i <= values.Length; i++) sum += values[i];\n        return sum / values.Length;\n    }\n}\n");
        var workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, Ct);

        var run = await RunAsync(workspaceId, "Review src/Average.cs.", "reviewer");

        Assert.Equal("completed", run.Status);
        var answer = await FinalAnswerAsync(run.Id);
        Assert.Contains("Average.cs", answer, StringComparison.Ordinal);
        Assert.Contains("<=", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Finds_code_by_meaning_with_the_index()
    {
        SkipWithoutKey();
        _project.Write("src/Billing/InvoiceCalculator.cs", "namespace Shop.Billing;\n\npublic sealed class InvoiceCalculator\n{\n    public decimal Total(decimal net, decimal taxRate) => net + (net * taxRate);\n}\n");
        _project.Write("src/Accounts/LoginController.cs", "namespace Shop.Accounts;\n\npublic sealed class LoginController\n{\n    public string SignIn(string user) => user;\n}\n");
        var workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, Ct);
        Assert.Equal(HttpStatusCode.Accepted, (await _client.PostAsync($"/api/workspaces/{workspaceId}/index", null, Ct)).StatusCode);
        var deadline = DateTime.UtcNow.AddMinutes(2);
        IndexStatusDto? status;
        do
        {
            await Task.Delay(500, Ct);
            status = await _client.GetFromJsonAsync<IndexStatusDto>($"/api/workspaces/{workspaceId}/index-status", Ct);
        }
        while (status!.State is "queued" or "running" && DateTime.UtcNow < deadline);
        Assert.Equal("completed", status.State);

        var run = await RunAsync(workspaceId, "Where is the tax added to an invoice? Answer with the file path and line.", null);

        Assert.Equal("completed", run.Status);
        Assert.Contains("InvoiceCalculator.cs", await FinalAnswerAsync(run.Id), StringComparison.Ordinal);
    }

    private static void SkipWithoutKey() =>
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ApiKey), "Set GEMINI_API_KEY to run the live Gemini evaluations.");

    private async Task AllowAsync(Guid workspaceId, params string[] tools)
    {
        foreach (var tool in tools)
        {
            var response = await _client.PutAsJsonAsync("/api/tool-policies", new SetToolPolicyRequest(tool, workspaceId, "allow"), Ct);
            response.EnsureSuccessStatusCode();
        }
    }

    private async Task<AgentRunDto> RunAsync(Guid workspaceId, string task, string? profile)
    {
        var response = await _client.PostAsJsonAsync("/api/agent/tasks", new CreateAgentTaskRequest(workspaceId, task, null, profile), Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var run = (await response.Content.ReadFromJsonAsync<AgentRunDto>(Ct))!;
        return await AgentApi.WaitAsync(_client, run.Id, TimeSpan.FromMinutes(5), Ct, "completed", "failed", "cancelled", "timed-out", "awaiting-approval");
    }

    private async Task<string> FinalAnswerAsync(Guid runId) =>
        (await AgentApi.StepsAsync(_client, runId, Ct)).Last(s => s.Kind == "model-turn").Text ?? string.Empty;
}
