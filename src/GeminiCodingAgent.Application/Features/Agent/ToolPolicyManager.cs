using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent;

public sealed record ToolPolicyDto(
    string ToolName,
    string Description,
    string Risk,
    string DefaultPolicy,
    string? UserPolicy,
    string? WorkspacePolicy,
    string EffectivePolicy);

/// <summary><paramref name="Policy"/> null removes the override.</summary>
public sealed record SetToolPolicyRequest(string ToolName, Guid? WorkspaceId, string? Policy);

/// <summary>
/// Tool permission policies (spec §8.3). Read tools are allowed by default, everything else needs approval.
/// A workspace override wins over a user-wide one. Overwrite tools can never be allowed without approval.
/// Path, secret and command checks apply whatever the policy says.
/// </summary>
public sealed class ToolPolicyManager(
    IToolPolicyRepository policies,
    ToolRegistry registry,
    WorkspaceManager workspaces,
    IUnitOfWork unitOfWork,
    TimeProvider time)
{
    public static ToolPolicy DefaultFor(ToolRiskLevel risk) => risk == ToolRiskLevel.Read ? ToolPolicy.Allow : ToolPolicy.RequireApproval;

    public async Task<ToolPolicy> GetEffectiveAsync(Guid userId, Guid workspaceId, ToolDefinition tool, CancellationToken ct)
    {
        var list = await policies.ListAsync(userId, workspaceId, ct);
        return Effective(tool, list, workspaceId);
    }

    /// <summary>Effective policy of every tool for one workspace.</summary>
    public async Task<IReadOnlyDictionary<string, ToolPolicy>> GetEffectiveMapAsync(Guid userId, Guid workspaceId, CancellationToken ct)
    {
        var list = await policies.ListAsync(userId, workspaceId, ct);
        return registry.Definitions.ToDictionary(d => d.Name, d => Effective(d, list, workspaceId), StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<ToolPolicyDto>> ListAsync(Guid userId, Guid? workspaceId, CancellationToken ct)
    {
        if (workspaceId is { } id)
        {
            await workspaces.GetOwnedAsync(userId, id, ct);
        }

        var list = await policies.ListAsync(userId, workspaceId, ct);
        return [.. registry.Definitions.Select(tool =>
        {
            var user = list.FirstOrDefault(p => p.WorkspaceId is null && p.ToolName == tool.Name)?.Policy;
            var workspace = workspaceId is null
                ? null
                : list.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.ToolName == tool.Name)?.Policy;
            return new ToolPolicyDto(
                tool.Name,
                tool.Description,
                AgentNames.Of(tool.Risk),
                AgentNames.Of(DefaultFor(tool.Risk)),
                user is null ? null : AgentNames.Of(user.Value),
                workspace is null ? null : AgentNames.Of(workspace.Value),
                AgentNames.Of(Effective(tool, list, workspaceId)));
        })];
    }

    public async Task<IReadOnlyList<ToolPolicyDto>> SetAsync(Guid userId, SetToolPolicyRequest request, CancellationToken ct)
    {
        if (!registry.TryGet(request.ToolName, out _, out var tool))
        {
            throw RequestValidationException.For(nameof(request.ToolName), "Unknown tool.");
        }

        if (request.WorkspaceId is { } workspaceId)
        {
            await workspaces.GetOwnedAsync(userId, workspaceId, ct);
        }

        ToolPolicy? policy = null;
        if (request.Policy is not null)
        {
            if (!AgentNames.TryParse<ToolPolicy>(request.Policy, out var parsed))
            {
                throw RequestValidationException.For(nameof(request.Policy), "Use allow, require-approval or deny.");
            }

            if (tool.Risk == ToolRiskLevel.Overwrite && parsed == ToolPolicy.Allow)
            {
                throw RequestValidationException.For(nameof(request.Policy), "Tools that overwrite whole files always need approval.");
            }

            policy = parsed;
        }

        var list = await policies.ListAsync(userId, request.WorkspaceId, ct);
        var existing = list.FirstOrDefault(p => p.WorkspaceId == request.WorkspaceId && p.ToolName == tool.Name);
        var now = time.GetUtcNow().UtcDateTime;
        if (policy is null)
        {
            if (existing is not null)
            {
                policies.Remove(existing);
            }
        }
        else if (existing is null)
        {
            policies.Add(new ToolPermissionPolicy(userId, request.WorkspaceId, tool.Name, policy.Value, now));
        }
        else
        {
            existing.Set(policy.Value, now);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return await ListAsync(userId, request.WorkspaceId, ct);
    }

    private static ToolPolicy Effective(ToolDefinition tool, IReadOnlyList<ToolPermissionPolicy> list, Guid? workspaceId)
    {
        var policy = (workspaceId is null ? null : list.FirstOrDefault(p => p.WorkspaceId == workspaceId && p.ToolName == tool.Name))
            ?? list.FirstOrDefault(p => p.WorkspaceId is null && p.ToolName == tool.Name);
        var value = policy?.Policy ?? DefaultFor(tool.Risk);
        return tool.Risk == ToolRiskLevel.Overwrite && value == ToolPolicy.Allow ? ToolPolicy.RequireApproval : value;
    }
}
