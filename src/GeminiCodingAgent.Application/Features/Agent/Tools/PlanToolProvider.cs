using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>One line of the agent's plan. Status: pending, in-progress or done.</summary>
public sealed record PlanItemDto(string Text, string Status);

/// <summary>
/// The update_plan tool (Phase 7): the agent keeps a short checklist of its steps, shown live on the run page.
/// It changes nothing in the workspace.
/// </summary>
public sealed partial class PlanToolProvider(IAgentRunRepository runs, TimeProvider time) : IToolProvider
{
    public const string ToolName = "update_plan";
    public const int MaxItems = 20;

    private static readonly IReadOnlyList<ToolDefinition> Definitions =
    [
        new(ToolName,
            "Sets your plan for this task as a short checklist shown to the user. Call it before starting a task with " +
            "three or more steps, and again whenever a step starts or finishes. Send the whole list every time.",
            ToolRiskLevel.Read,
            [
                new("plan", "string",
                    "One step per line: \"- [ ] step\" (to do), \"- [>] step\" (in progress), \"- [x] step\" (done). At most 20 steps."),
            ]),
    ];

    public IReadOnlyList<ToolDefinition> GetTools() => Definitions;

    public Task<ToolPreview> PreviewAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken cancellationToken) =>
        Task.FromResult(new ToolPreview("Update the plan", null));

    public async Task<ToolResult> ExecuteAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var items = Parse(invocation.Arguments.RequireString("plan"));
        if (items.Count == 0)
        {
            throw new ToolException("The plan is empty. Send one step per line, for example \"- [ ] Read the controller\".");
        }

        if (items.Count > MaxItems)
        {
            throw new ToolException($"The plan has {items.Count} steps; keep it to at most {MaxItems}.");
        }

        var run = await runs.GetAsync(context.RunId, ct) ?? throw new ToolException("The run was not found.");
        run.SetPlan(Format(items), time.GetUtcNow().UtcDateTime);

        var done = items.Count(i => i.Status == "done");
        return new ToolResult(
            $"Plan updated ({done}/{items.Count} done).",
            new JsonObject
            {
                ["items"] = new JsonArray([.. items.Select(i => (JsonNode)new JsonObject { ["text"] = i.Text, ["status"] = i.Status })]),
            });
    }

    /// <summary>Reads a Markdown checklist. Lines without a box count as to-do steps; blank lines are ignored.</summary>
    public static List<PlanItemDto> Parse(string? plan)
    {
        var items = new List<PlanItemDto>();
        foreach (var raw in (plan ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var match = ItemPattern().Match(line);
            var status = "pending";
            var text = line;
            if (match.Success)
            {
                status = match.Groups["box"].Value.ToLowerInvariant() switch
                {
                    "x" => "done",
                    ">" or "~" or "-" => "in-progress",
                    _ => "pending",
                };
                text = match.Groups["text"].Value.Trim();
            }
            else
            {
                text = BulletPattern().Replace(line, string.Empty).Trim();
            }

            if (text.Length > 0)
            {
                items.Add(new PlanItemDto(text.Length > 200 ? text[..200] : text, status));
            }
        }

        return items;
    }

    public static string Format(IEnumerable<PlanItemDto> items) =>
        string.Join('\n', items.Select(i => $"- [{(i.Status == "done" ? "x" : i.Status == "in-progress" ? ">" : " ")}] {i.Text}"));

    [GeneratedRegex(@"^(?:[-*]|\d+[.)])?\s*\[(?<box>[ xX>~-])\]\s*(?<text>.*)$")]
    private static partial Regex ItemPattern();

    [GeneratedRegex(@"^(?:[-*]|\d+[.)])\s+")]
    private static partial Regex BulletPattern();
}
