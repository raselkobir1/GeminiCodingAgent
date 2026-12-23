using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Agent.Runtime;

/// <summary>
/// The agent loop (spec §9.2). Everything is rebuilt from saved steps each time, so a run can stop
/// for approval or a restart and continue later. A tool never runs only because the model asked for it:
/// the tool must exist, its arguments must be valid, its policy must allow it, and writes need approval.
/// </summary>
public sealed partial class AgentRunProcessor(
    IAgentRunRepository runs,
    IAgentStepRepository stepRepository,
    IToolApprovalRepository approvals,
    IToolExecutionLogRepository executionLogs,
    IAIUsageRepository usageRecords,
    IWorkspaceRepository workspaces,
    IUnitOfWork unitOfWork,
    AgentStepRecorder recorder,
    AgentRunRegistry registry,
    ToolRegistry tools,
    ToolPolicyManager policies,
    IAIChatService ai,
    AgentEventHub hub,
    SystemPromptProvider prompts,
    IOptions<AIOptions> aiOptions,
    IOptions<AgentOptions> agentOptions,
    TimeProvider time,
    ILogger<AgentRunProcessor> logger)
{
    private const int MaxLoggedChars = 2000;

    private readonly AIOptions _ai = aiOptions.Value;
    private readonly AgentOptions _limits = agentOptions.Value;

    private enum CallResult
    {
        Done,
        Suspended,
    }

    /// <summary>Works on a queued run until it finishes, needs approval, or <paramref name="ct"/> is cancelled.</summary>
    public async Task ProcessAsync(Guid runId, CancellationToken ct)
    {
        var run = await runs.GetAsync(runId, ct);
        if (run is null || run.Status != AgentRunStatus.Queued)
        {
            return;
        }

        var workspace = await workspaces.GetForUserAsync(run.WorkspaceId, run.UserId, ct);
        if (workspace is null)
        {
            await FinishAsync(run, AgentRunStatus.Failed, "The workspace no longer exists.");
            return;
        }

        run.MarkRunning(Now());
        recorder.AddStatus(run);
        try
        {
            await recorder.SaveAsync(ct);
        }
        catch (ConflictException)
        {
            // Cancelled (or picked up elsewhere) at the same moment.
            recorder.DiscardUnsaved();
            return;
        }

        var slice = Stopwatch.StartNew();
        var remaining = TimeSpan.FromMinutes(_limits.MaxActiveMinutes) - TimeSpan.FromMilliseconds(run.ActiveMilliseconds);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1));

        try
        {
            var context = new ToolExecutionContext(run.UserId, run.WorkspaceId, run.Id);
            var profile = AgentProfiles.Get(run.Profile);
            var system = prompts.Build(workspace.Name, OperatingSystemName(), profile.Instructions);
            while (true)
            {
                budget.Token.ThrowIfCancellationRequested();
                var steps = await stepRepository.ListAsync(run.Id, -1, budget.Token);

                var pending = PendingCalls(steps);
                if (pending.Count > 0)
                {
                    foreach (var call in pending)
                    {
                        if (await HandleCallAsync(run, context, call, budget.Token) == CallResult.Suspended)
                        {
                            run.AddActiveTime(slice.Elapsed);
                            run.MarkAwaitingApproval(Now());
                            recorder.AddStatus(run);
                            await recorder.SaveAsync(CancellationToken.None);
                            return;
                        }
                    }

                    continue;
                }

                if (LimitReached(run, slice.Elapsed) is { } limit)
                {
                    run.AddActiveTime(slice.Elapsed);
                    await FinishAsync(run, AgentRunStatus.Failed, limit);
                    return;
                }

                var response = await CallModelAsync(run, system, steps, budget.Token);
                var calls = response.FunctionCalls
                    .Select((c, i) => new StoredCall($"{run.NextSequence}-{i}", c.Id, c.Name, c.ArgumentsJson))
                    .ToList();
                recorder.Add(
                    run,
                    AgentStepKind.ModelTurn,
                    text: response.Text,
                    data: JsonSerializer.Serialize(new { calls = calls.Select(c => new { id = c.Id, name = c.Name, arguments = ParseOrRaw(c.ArgumentsJson) }) }),
                    providerPayload: response.ProviderPayload);

                if (calls.Count == 0)
                {
                    run.AddActiveTime(slice.Elapsed);
                    if (string.IsNullOrWhiteSpace(response.Text))
                    {
                        await FinishAsync(run, AgentRunStatus.Failed, $"The model returned an empty answer (finish reason: {response.FinishReason ?? "unknown"}).");
                    }
                    else
                    {
                        await FinishAsync(run, AgentRunStatus.Completed, null);
                    }

                    return;
                }

                await recorder.SaveAsync(budget.Token);
            }
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            recorder.DiscardUnsaved();
            if (registry.WasCancelRequested(run.Id))
            {
                run.AddActiveTime(slice.Elapsed);
                await ExpirePendingAsync(run);
                await FinishAsync(run, AgentRunStatus.Cancelled, "Cancelled by the user.");
            }
            else if (!ct.IsCancellationRequested)
            {
                run.AddActiveTime(slice.Elapsed);
                await FinishAsync(run, AgentRunStatus.TimedOut, $"The run reached its {_limits.MaxActiveMinutes}-minute working time limit.");
            }

            // Otherwise the app is shutting down: the run stays Running and is queued again on the next start.
        }
        catch (AIProviderException ex)
        {
            recorder.DiscardUnsaved();
            run.AddActiveTime(slice.Elapsed);
            await FinishAsync(run, AgentRunStatus.Failed, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            recorder.DiscardUnsaved();
            LogRunFailed(logger, run.Id, ex);
            run.AddActiveTime(slice.Elapsed);
            await FinishAsync(run, AgentRunStatus.Failed, "The run stopped because of an internal error. See the API log for details.");
        }
    }

    private async Task<AIResponse> CallModelAsync(AgentRun run, string system, IReadOnlyList<AgentStep> steps, CancellationToken ct)
    {
        var effective = await policies.GetEffectiveMapAsync(run.UserId, run.WorkspaceId, ct);

        // Denied tools, and tools the run's profile may not use, are not offered at all.
        var profile = AgentProfiles.Get(run.Profile);
        var declarations = tools.Definitions
            .Where(d => effective.GetValueOrDefault(d.Name) != ToolPolicy.Deny && profile.Allows(d))
            .Select(d => new AIToolDeclaration(d.Name, d.Description, d.ParametersSchema()))
            .ToList();
        var request = new AIRequest(run.Model, system, BuildMessages(steps), _ai.MaxResponseTokens) { Tools = declarations };

        var stopwatch = Stopwatch.StartNew();
        AIResponse? response = null;
        await foreach (var chunk in ai.StreamResponseAsync(request, ct))
        {
            switch (chunk)
            {
                case AITextDelta delta:
                    hub.Publish(new AgentTextDeltaEvent(run.Id, delta.Text));
                    break;
                case AIStreamCompleted completed:
                    response = completed.Response;
                    break;
            }
        }

        if (response is null)
        {
            throw new AIProviderException("The model response ended unexpectedly.");
        }

        decimal? cost = null;
        if (response.Usage is { } usage)
        {
            cost = _ai.EstimateCost(response.Model, usage.InputTokens, usage.OutputTokens, usage.ThinkingTokens);
            usageRecords.Add(new AIUsageRecord(
                run.UserId, null, null, response.Model, "agent", usage.InputTokens, usage.OutputTokens,
                usage.ThinkingTokens, usage.CachedTokens, usage.TotalTokens, cost, stopwatch.ElapsedMilliseconds, Now())
            {
                AgentRunId = run.Id,
            });
        }

        run.AddModelCall(response.Usage?.InputTokens ?? 0, (response.Usage?.OutputTokens ?? 0) + (response.Usage?.ThinkingTokens ?? 0), cost);
        return response;
    }

    private async Task<CallResult> HandleCallAsync(AgentRun run, ToolExecutionContext context, StoredCall call, CancellationToken ct)
    {
        var approval = await approvals.FindForCallAsync(run.Id, call.Id, ct);
        if (approval is not null)
        {
            switch (approval.Status)
            {
                case ApprovalStatus.Pending:
                    return CallResult.Suspended;
                case ApprovalStatus.Rejected:
                    await RecordResultAsync(run, call, ToolOutcome.Rejected,
                        $"The user rejected this call. Reason: {(string.IsNullOrWhiteSpace(approval.Reason) ? "none given" : approval.Reason)}. Do not repeat the same call; adjust your plan or ask the user.",
                        null, 0, ct);
                    return CallResult.Done;
                case ApprovalStatus.Expired:
                    await RecordResultAsync(run, call, ToolOutcome.Rejected, "The approval request expired.", null, 0, ct);
                    return CallResult.Done;
                case ApprovalStatus.Approved when approval.ExecutionStartedAt is not null:
                    // Started before a restart: its effect is unknown, so it is never repeated silently.
                    await RecordResultAsync(run, call, ToolOutcome.Interrupted,
                        "This call was interrupted by an application restart; it may or may not have been applied. Read the affected files again before continuing.",
                        null, 0, ct);
                    return CallResult.Done;
                default:
                    approval.MarkExecutionStarted(Now());
                    await unitOfWork.SaveChangesAsync(ct);
                    return await ExecuteAsync(run, context, call, ct);
            }
        }

        if (!tools.TryGet(call.Name, out var provider, out var definition))
        {
            await RecordResultAsync(run, call, ToolOutcome.Failed, $"Unknown tool '{call.Name}'.", null, 0, ct);
            return CallResult.Done;
        }

        var arguments = ParseArguments(call.ArgumentsJson);
        var invalid = arguments is null ? "The arguments are not a JSON object." : ToolArguments.Validate(definition, arguments);
        if (invalid is not null)
        {
            await RecordResultAsync(run, call, ToolOutcome.Failed, invalid, null, 0, ct);
            return CallResult.Done;
        }

        if (!AgentProfiles.Get(run.Profile).Allows(definition))
        {
            await RecordResultAsync(run, call, ToolOutcome.Blocked, $"The tool '{call.Name}' is not available to the {run.Profile} agent (read-only).", null, 0, ct);
            return CallResult.Done;
        }

        var policy = await policies.GetEffectiveAsync(run.UserId, run.WorkspaceId, definition, ct);
        if (policy == ToolPolicy.Deny)
        {
            await RecordResultAsync(run, call, ToolOutcome.Blocked, $"The tool '{call.Name}' is turned off by the user's policy.", null, 0, ct);
            return CallResult.Done;
        }

        if (policy == ToolPolicy.RequireApproval)
        {
            ToolPreview preview;
            try
            {
                preview = await provider.PreviewAsync(new ToolInvocation(call.Id, call.Name, arguments!), context, ct);
            }
            catch (Exception ex) when (ToFailure(ex) is { } failure)
            {
                // The call cannot work (blocked path, text not found, ...): tell the model, don't bother the user.
                await RecordResultAsync(run, call, failure.Outcome, failure.Message, null, 0, ct);
                return CallResult.Done;
            }

            var now = Now();
            var request = new ToolApproval(
                run.Id, run.UserId, call.Id, call.Name, arguments!.ToJsonString(), preview.Summary, preview.Diff,
                now, now.AddMinutes(_limits.ApprovalExpiryMinutes));
            approvals.Add(request);
            recorder.Add(
                run,
                AgentStepKind.ApprovalRequested,
                text: preview.Summary,
                data: new JsonObject
                {
                    ["approvalId"] = request.Id.ToString(),
                    ["risk"] = AgentNames.Of(definition.Risk),
                    ["arguments"] = arguments!.DeepClone(),
                    ["preview"] = preview.Diff,
                    ["warning"] = preview.Warning,
                    ["expiresAt"] = request.ExpiresAt,
                }.ToJsonString(),
                toolCallId: call.Id,
                toolName: call.Name);
            return CallResult.Suspended;
        }

        return await ExecuteAsync(run, context, call, ct);
    }

    private async Task<CallResult> ExecuteAsync(AgentRun run, ToolExecutionContext context, StoredCall call, CancellationToken ct)
    {
        if (!tools.TryGet(call.Name, out var provider, out _) || ParseArguments(call.ArgumentsJson) is not { } arguments)
        {
            await RecordResultAsync(run, call, ToolOutcome.Failed, $"Unknown tool '{call.Name}'.", null, 0, ct);
            return CallResult.Done;
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await provider.ExecuteAsync(new ToolInvocation(call.Id, call.Name, arguments), context, ct);
            await RecordResultAsync(run, call, result.IsFailure ? ToolOutcome.Failed : ToolOutcome.Succeeded, result.Output, result.Data,
                stopwatch.ElapsedMilliseconds, ct, result.LogMessage);
        }
        catch (Exception ex) when (ToFailure(ex) is { } failure)
        {
            await RecordResultAsync(run, call, failure.Outcome, failure.Message, null, stopwatch.ElapsedMilliseconds, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogToolFailed(logger, call.Name, run.Id, ex);
            await RecordResultAsync(run, call, ToolOutcome.Failed, "The tool failed unexpectedly.", null, stopwatch.ElapsedMilliseconds, ct);
        }

        return CallResult.Done;
    }

    /// <summary>Expected failures the model should see. Null for unexpected exceptions.</summary>
    private static (ToolOutcome Outcome, string Message)? ToFailure(Exception ex) => ex switch
    {
        PathAccessDeniedException denied => (ToolOutcome.Blocked, $"Access blocked: {denied.Message}"),
        ToolException tool => (ToolOutcome.Failed, tool.Message),
        RequestValidationException validation => (ToolOutcome.Failed,
            string.Join(' ', validation.Errors.SelectMany(e => e.Value))),
        AppException app => (ToolOutcome.Failed, app.Message),
        _ => null,
    };

    private async Task RecordResultAsync(
        AgentRun run, StoredCall call, ToolOutcome outcome, string output, JsonObject? data, long durationMs, CancellationToken ct,
        string? logMessage = null)
    {
        var forModel = Truncate(output, _limits.ToolResultMaxChars);
        var stepData = data?.DeepClone().AsObject() ?? [];
        stepData["arguments"] = ParseOrRaw(call.ArgumentsJson) is { } args ? JsonSerializer.SerializeToNode(args) : null;
        recorder.Add(run, AgentStepKind.ToolResult, text: forModel, data: stepData.ToJsonString(),
            toolCallId: call.Id, toolName: call.Name, outcome: outcome);
        executionLogs.Add(new ToolExecutionLog(
            run.UserId, run.WorkspaceId, run.Id, call.Name, Truncate(call.ArgumentsJson, MaxLoggedChars), outcome,
            logMessage ?? (outcome == ToolOutcome.Succeeded ? null : Truncate(output, MaxLoggedChars)), durationMs, Now()));
        if (outcome == ToolOutcome.Blocked)
        {
            LogBlocked(logger, call.Name, run.Id, Truncate(output, 300));
        }

        await recorder.SaveAsync(ct);
    }

    private async Task FinishAsync(AgentRun run, AgentRunStatus status, string? error)
    {
        run.Finish(status, error, Now());
        recorder.AddStatus(run, error);
        try
        {
            await recorder.SaveAsync(CancellationToken.None);
        }
        catch (ConflictException)
        {
            // Finished by another request at the same time (for example cancelled).
            recorder.DiscardUnsaved();
        }
    }

    private async Task ExpirePendingAsync(AgentRun run)
    {
        foreach (var pending in await approvals.ListPendingForRunAsync(run.Id, CancellationToken.None))
        {
            pending.Expire(Now());
        }
    }

    private string? LimitReached(AgentRun run, TimeSpan slice)
    {
        if (run.Iterations >= _limits.MaxToolIterations)
        {
            return $"Limit reached: {_limits.MaxToolIterations} model calls per run. Start a new run to continue.";
        }

        if (run.InputTokens >= _limits.MaxInputTokensPerRun)
        {
            return $"Limit reached: {_limits.MaxInputTokensPerRun:N0} input tokens per run.";
        }

        if (_limits.MaxCostPerRunUsd is { } maxCost && run.CostUsd >= maxCost)
        {
            return $"Limit reached: estimated cost of ${maxCost} per run.";
        }

        return run.ActiveMilliseconds + slice.TotalMilliseconds >= TimeSpan.FromMinutes(_limits.MaxActiveMinutes).TotalMilliseconds
            ? $"Limit reached: {_limits.MaxActiveMinutes} minutes of working time."
            : null;
    }

    /// <summary>Calls of the latest model turn that have no result yet, in order.</summary>
    internal static List<StoredCall> PendingCalls(IReadOnlyList<AgentStep> steps)
    {
        var lastModel = steps.LastOrDefault(s => s.Kind == AgentStepKind.ModelTurn);
        if (lastModel is null)
        {
            return [];
        }

        var done = steps
            .Where(s => s.Kind == AgentStepKind.ToolResult && s.Sequence > lastModel.Sequence)
            .Select(s => s.ToolCallId)
            .ToHashSet(StringComparer.Ordinal);
        return [.. ReadCalls(lastModel).Where(c => !done.Contains(c.Id))];
    }

    /// <summary>Rebuilds the model conversation from saved steps (task, model turns, tool results).</summary>
    internal static List<AIMessage> BuildMessages(IReadOnlyList<AgentStep> steps)
    {
        var messages = new List<AIMessage>();
        var providerIds = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var step in steps)
        {
            switch (step.Kind)
            {
                case AgentStepKind.Task:
                    messages.Add(new AIMessage(AIRole.User, step.Text ?? string.Empty));
                    break;
                case AgentStepKind.ModelTurn:
                    foreach (var call in ReadCalls(step))
                    {
                        providerIds[call.Id] = call.ProviderId;
                    }

                    messages.Add(new AIMessage(AIRole.Model, step.Text ?? string.Empty, step.ProviderPayload));
                    break;
                case AgentStepKind.ToolResult:
                    var isError = step.Outcome != ToolOutcome.Succeeded;
                    messages.Add(new AIMessage(AIRole.User, string.Empty)
                    {
                        FunctionResponses =
                        [
                            new AIFunctionResponse(
                                providerIds.GetValueOrDefault(step.ToolCallId ?? string.Empty),
                                step.ToolName ?? string.Empty,
                                step.Text ?? string.Empty,
                                isError),
                        ],
                    });
                    break;
            }
        }

        return messages;
    }

    internal static string Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        var head = (int)(maxChars * 0.6);
        var tail = maxChars - head;
        return $"{text[..head]}\n[truncated {text.Length - maxChars:N0} characters]\n{text[^tail..]}";
    }

    private static List<StoredCall> ReadCalls(AgentStep modelStep)
    {
        if (string.IsNullOrEmpty(modelStep.Data))
        {
            return [];
        }

        var calls = JsonNode.Parse(modelStep.Data)?["calls"] as JsonArray ?? [];
        var providerCalls = ProviderCallIds(modelStep.ProviderPayload);
        return [.. calls.OfType<JsonObject>().Select((c, i) => new StoredCall(
            (string?)c["id"] ?? string.Empty,
            i < providerCalls.Count ? providerCalls[i] : null,
            (string?)c["name"] ?? string.Empty,
            c["arguments"] is JsonValue raw && raw.TryGetValue<string>(out var text) ? text : c["arguments"]?.ToJsonString() ?? "{}"))];
    }

    /// <summary>The provider's own call IDs, in order, from the raw model turn.</summary>
    private static List<string?> ProviderCallIds(string? payload)
    {
        if (string.IsNullOrEmpty(payload))
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(payload)?["parts"] is JsonArray parts
                ? [.. parts.Select(p => p?["functionCall"]).OfType<JsonObject>().Select(f => (string?)f["id"])]
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static JsonObject? ParseArguments(string json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The arguments as JSON when they parse, otherwise the raw text (so nothing is lost).</summary>
    private static object? ParseOrRaw(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static string OperatingSystemName() =>
        OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    internal sealed record StoredCall(string Id, string? ProviderId, string Name, string ArgumentsJson);

    [LoggerMessage(Level = LogLevel.Error, Message = "Agent run {RunId} failed")]
    private static partial void LogRunFailed(ILogger logger, Guid runId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Tool {ToolName} failed in run {RunId}")]
    private static partial void LogToolFailed(ILogger logger, string toolName, Guid runId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Blocked tool call {ToolName} in run {RunId}: {Reason}")]
    private static partial void LogBlocked(ILogger logger, string toolName, Guid runId, string reason);
}
