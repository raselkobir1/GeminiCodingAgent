using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent.Runtime;

/// <summary>Adds numbered steps to a run and publishes them to live subscribers once they are saved.</summary>
public sealed class AgentStepRecorder(IAgentStepRepository steps, IUnitOfWork unitOfWork, AgentEventHub hub, TimeProvider time)
{
    private readonly List<AgentStep> _unpublished = [];

    public AgentStep Add(
        AgentRun run,
        AgentStepKind kind,
        string? text = null,
        string? data = null,
        string? toolCallId = null,
        string? toolName = null,
        ToolOutcome? outcome = null,
        string? providerPayload = null)
    {
        var step = new AgentStep(run.Id, run.TakeSequence(), kind, time.GetUtcNow().UtcDateTime)
        {
            Text = text,
            Data = data,
            ToolCallId = toolCallId,
            ToolName = toolName,
            Outcome = outcome,
            ProviderPayload = providerPayload,
        };
        steps.Add(step);
        _unpublished.Add(step);
        return step;
    }

    /// <summary>Records a status change as a step (the UI reads run status from these).</summary>
    public AgentStep AddStatus(AgentRun run, string? message = null) =>
        Add(run, AgentStepKind.Status, message, System.Text.Json.JsonSerializer.Serialize(new { status = AgentNames.Of(run.Status) }));

    public async Task SaveAsync(CancellationToken ct)
    {
        await unitOfWork.SaveChangesAsync(ct);
        foreach (var step in _unpublished)
        {
            hub.Publish(new AgentStepEvent(step.RunId, AgentMapping.ToDto(step)));
        }

        _unpublished.Clear();
    }

    /// <summary>Forgets steps that were not saved (after a failed save).</summary>
    public void DiscardUnsaved() => _unpublished.Clear();
}
