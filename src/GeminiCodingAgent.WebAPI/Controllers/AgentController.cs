using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Agent.Runtime;
using GeminiCodingAgent.WebAPI.Extensions;
using GeminiCodingAgent.WebAPI.Streaming;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

/// <summary>Agent tasks. A task runs in the background; follow it with the events stream.</summary>
[ApiController]
[Route("api/agent/tasks")]
public sealed class AgentController(AgentManager agent, AgentEventHub hub) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<AgentRunDto>> Create(CreateAgentTaskRequest request, CancellationToken ct)
    {
        var run = await agent.CreateAsync(User.GetUserId(), request, ct);
        return AcceptedAtAction(nameof(Get), new { id = run.Id }, run);
    }

    [HttpGet]
    public Task<IReadOnlyList<AgentRunDto>> List([FromQuery] Guid? workspaceId, CancellationToken ct) =>
        agent.ListAsync(User.GetUserId(), workspaceId, ct);

    [HttpGet("{id:guid}")]
    public Task<AgentRunDto> Get(Guid id, CancellationToken ct) => agent.GetAsync(User.GetUserId(), id, ct);

    [HttpGet("{id:guid}/steps")]
    public Task<IReadOnlyList<AgentStepDto>> Steps(Guid id, [FromQuery] int after = -1, CancellationToken ct = default) =>
        agent.GetStepsAsync(User.GetUserId(), id, after, ct);

    [HttpPost("{id:guid}/cancel")]
    public Task<AgentRunDto> Cancel(Guid id, CancellationToken ct) => agent.CancelAsync(User.GetUserId(), id, ct);

    /// <summary>
    /// Server-Sent Events: "step" (saved steps; the event ID is the step's sequence number), "text-delta"
    /// (model text as it streams, no ID) and "done". Reconnect with Last-Event-ID to get missed steps.
    /// The stream ends when the run finishes or waits for approval.
    /// </summary>
    [HttpGet("{id:guid}/events")]
    public async Task Events(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        await agent.GetOwnedAsync(userId, id, ct);
        var last = int.TryParse(Request.Headers["Last-Event-ID"], out var lastId) ? lastId : -1;

        // Subscribe before reading saved steps, so nothing falls in between.
        using var subscription = hub.Subscribe(id);
        await using var sse = SseWriter.Start(Response);

        var saved = await agent.GetStepsAsync(userId, id, last, ct);
        foreach (var step in saved)
        {
            await sse.WriteEventAsync("step", step, step.Sequence);
            last = step.Sequence;
        }

        // Only the latest step tells whether the run is paused or finished now.
        if (saved.Count > 0 && IsPause(saved[^1]))
        {
            await sse.WriteEventAsync("done", new { status = StatusOf(saved[^1]) }, null);
            return;
        }

        if (saved.Count == 0 && (await agent.GetOwnedAsync(userId, id, ct)) is { } run && run.Status is not
            (Domain.Enums.AgentRunStatus.Queued or Domain.Enums.AgentRunStatus.Running))
        {
            // Reconnected after the last step: nothing new will come until the user acts.
            await sse.WriteEventAsync("done", new { status = AgentNames.Of(run.Status) }, null);
            return;
        }

        await foreach (var liveEvent in subscription.Reader.ReadAllAsync(ct))
        {
            if (sse.ClientDisconnected)
            {
                return;
            }

            switch (liveEvent)
            {
                case AgentTextDeltaEvent delta:
                    await sse.WriteEventAsync("text-delta", new { text = delta.Text }, null);
                    break;
                case AgentStepEvent { Step: var step } when step.Sequence > last:
                    await sse.WriteEventAsync("step", step, step.Sequence);
                    last = step.Sequence;
                    if (IsPause(step))
                    {
                        await sse.WriteEventAsync("done", new { status = StatusOf(step) }, null);
                        return;
                    }

                    break;
            }
        }
    }

    private static readonly HashSet<string> PauseStatuses = ["awaiting-approval", "completed", "failed", "cancelled", "timed-out"];

    /// <summary>A status step after which nothing happens until the user acts (or ever again).</summary>
    private static bool IsPause(AgentStepDto step) => step.Kind == "status" && PauseStatuses.Contains(StatusOf(step) ?? string.Empty);

    private static string? StatusOf(AgentStepDto step) =>
        step.Data is { } data && data.TryGetProperty("status", out var status) ? status.GetString() : null;
}
