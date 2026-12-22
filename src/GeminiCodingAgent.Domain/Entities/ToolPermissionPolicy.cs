using GeminiCodingAgent.Domain.Common;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>A user's override of a tool's default policy, for all workspaces or for one.</summary>
public sealed class ToolPermissionPolicy : Entity
{
    private ToolPermissionPolicy()
    {
    }

    public ToolPermissionPolicy(Guid userId, Guid? workspaceId, string toolName, ToolPolicy policy, DateTime nowUtc)
    {
        UserId = userId;
        WorkspaceId = workspaceId;
        ToolName = toolName;
        Policy = policy;
        UpdatedAt = nowUtc;
    }

    public Guid UserId { get; private set; }

    /// <summary>Null: applies to all workspaces. A workspace policy wins over a user-wide one.</summary>
    public Guid? WorkspaceId { get; private set; }

    public string ToolName { get; private set; } = string.Empty;

    public ToolPolicy Policy { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public void Set(ToolPolicy policy, DateTime nowUtc)
    {
        Policy = policy;
        UpdatedAt = nowUtc;
    }
}
