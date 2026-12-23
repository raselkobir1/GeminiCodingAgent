using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Knowledge;

/// <summary>The search_knowledge tool (spec §8.2): semantic search over the indexed workspace and past conversations.</summary>
public sealed class KnowledgeToolProvider(KnowledgeManager knowledge) : IToolProvider
{
    public const string ToolName = "search_knowledge";
    private const int MaxContentPerHit = 1500;

    private static readonly IReadOnlyList<ToolDefinition> Definitions =
    [
        new(ToolName,
            "Finds code (and past conversations) by meaning, not exact text: describe what you are looking for, for " +
            "example \"where are orders validated before saving\". Returns file paths with line ranges and the code. " +
            "Use read_file to see more, and search_code for exact names.",
            ToolRiskLevel.Read,
            [
                new("query", "string", "What to look for, in plain words."),
                new("scope", "string", "code (default), conversations or all.", Required: false),
                new("limit", "integer", "How many results, 1-10. Default 6.", Required: false),
            ]),
    ];

    public IReadOnlyList<ToolDefinition> GetTools() => Definitions;

    public Task<ToolPreview> PreviewAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken cancellationToken) =>
        Task.FromResult(new ToolPreview($"{ToolName} \"{invocation.Arguments.OptionalString("query")}\"", null));

    public async Task<ToolResult> ExecuteAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var args = invocation.Arguments;
        var scope = args.OptionalString("scope") ?? "code";
        var limit = Math.Clamp(args.OptionalInt("limit") ?? 6, 1, 10);
        KnowledgeSearchResultDto result;
        try
        {
            result = await knowledge.SearchAsync(
                context.UserId, new KnowledgeSearchRequest(args.RequireString("query"), context.WorkspaceId, scope, limit), ct);
        }
        catch (Common.RequestValidationException ex)
        {
            throw new ToolException(string.Join(" ", ex.Errors.SelectMany(e => e.Value)));
        }

        var text = new StringBuilder();
        if (scope is "code" or "all" && !result.WorkspaceIndexed)
        {
            text.AppendLine("The workspace has not been indexed for semantic search yet (the user can index it from the workspace's Knowledge tab). Use search_code instead.");
        }

        foreach (var hit in result.Code)
        {
            text.Append(CultureInfo.InvariantCulture, $"{hit.Path}:{hit.StartLine}-{hit.EndLine}");
            if (hit.Symbol is not null)
            {
                text.Append(" (").Append(hit.Symbol).Append(')');
            }

            text.Append(CultureInfo.InvariantCulture, $" score {hit.Score:0.000}\n```\n");
            text.Append(hit.Content.Length > MaxContentPerHit ? hit.Content[..MaxContentPerHit] + "\n[…cut, use read_file for the rest]" : hit.Content);
            text.Append("\n```\n\n");
        }

        foreach (var hit in result.Conversations)
        {
            text.Append(CultureInfo.InvariantCulture, $"Conversation \"{hit.Title}\" ({hit.UpdatedAt:yyyy-MM-dd}) score {hit.Score:0.000}\n{hit.Summary}\n\n");
        }

        if (text.Length == 0)
        {
            text.Append("No results.");
        }

        var data = new JsonObject
        {
            ["hits"] = new JsonArray([.. result.Code.Select(h => (JsonNode)new JsonObject
            {
                ["path"] = h.Path,
                ["startLine"] = h.StartLine,
                ["endLine"] = h.EndLine,
                ["score"] = h.Score,
            })]),
            ["conversations"] = result.Conversations.Count,
        };
        return new ToolResult(text.ToString().TrimEnd(), data);
    }
}
