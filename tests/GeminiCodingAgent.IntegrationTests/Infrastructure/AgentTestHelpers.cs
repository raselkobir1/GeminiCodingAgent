using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Workspaces;

namespace GeminiCodingAgent.IntegrationTests.Infrastructure;

/// <summary>A temporary project folder registered as a workspace, plus helpers to drive agent runs.</summary>
public sealed class AgentTestProject : IDisposable
{
    public AgentTestProject()
    {
        Root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gca-agent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Path(string relative) => System.IO.Path.Combine(Root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public void Write(string relative, string content)
    {
        var full = Path(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    public string Read(string relative) => File.ReadAllText(Path(relative));

    public bool Exists(string relative) => File.Exists(Path(relative));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }
}

public static class AgentApi
{
    public static readonly string[] Paused = ["awaiting-approval", "completed", "failed", "cancelled", "timed-out"];

    public static async Task<Guid> RegisterAsync(HttpClient client, string root, CancellationToken ct)
    {
        var response = await client.PostAsJsonAsync("/api/workspaces", new RegisterWorkspaceRequest(root, null, null), ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WorkspaceDto>(ct))!.Id;
    }

    public static async Task<AgentRunDto> StartAsync(HttpClient client, Guid workspaceId, string task, CancellationToken ct)
    {
        var response = await client.PostAsJsonAsync("/api/agent/tasks", new CreateAgentTaskRequest(workspaceId, task), ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AgentRunDto>(ct))!;
    }

    /// <summary>Polls until the run reaches one of the statuses (default: any paused or final status).</summary>
    public static Task<AgentRunDto> WaitAsync(HttpClient client, Guid runId, CancellationToken ct, params string[] statuses) =>
        WaitAsync(client, runId, TimeSpan.FromSeconds(30), ct, statuses);

    public static async Task<AgentRunDto> WaitAsync(HttpClient client, Guid runId, TimeSpan timeout, CancellationToken ct, params string[] statuses)
    {
        var wanted = statuses.Length == 0 ? Paused : statuses;
        var deadline = DateTime.UtcNow.Add(timeout);
        while (true)
        {
            var run = await client.GetFromJsonAsync<AgentRunDto>($"/api/agent/tasks/{runId}", ct);
            if (wanted.Contains(run!.Status))
            {
                return run;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Run is still '{run.Status}' (waiting for {string.Join('/', wanted)}). Error: {run.Error}");
            }

            await Task.Delay(100, ct);
        }
    }

    public static async Task<List<AgentStepDto>> StepsAsync(HttpClient client, Guid runId, CancellationToken ct) =>
        (await client.GetFromJsonAsync<List<AgentStepDto>>($"/api/agent/tasks/{runId}/steps", ct))!;

    public static async Task<List<PendingApprovalDto>> PendingAsync(HttpClient client, CancellationToken ct) =>
        (await client.GetFromJsonAsync<List<PendingApprovalDto>>("/api/approvals/pending", ct))!;

    public static string Json(object value) => JsonSerializer.Serialize(value);
}
