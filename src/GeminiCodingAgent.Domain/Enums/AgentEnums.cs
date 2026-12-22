namespace GeminiCodingAgent.Domain.Enums;

public enum AgentRunStatus
{
    Queued,
    Running,
    AwaitingApproval,
    Completed,
    Failed,
    Cancelled,
    TimedOut,
}

/// <summary>What one persisted step of an agent run records. Steps are also the replayable event log.</summary>
public enum AgentStepKind
{
    /// <summary>The user's task (first step).</summary>
    Task,

    /// <summary>A model turn: visible text, function calls and the raw provider turn.</summary>
    ModelTurn,

    /// <summary>The result of one function call.</summary>
    ToolResult,

    ApprovalRequested,
    ApprovalDecided,

    /// <summary>A run status change, with an optional message.</summary>
    Status,
}

public enum ToolOutcome
{
    Succeeded,
    Failed,
    Blocked,
    Rejected,
    Interrupted,
}

public enum ApprovalStatus
{
    Pending,
    Approved,
    Rejected,
    Expired,
}

public enum ToolRiskLevel
{
    Read,
    Write,
    Overwrite,
    Execute,
}

public enum ToolPolicy
{
    Allow,
    RequireApproval,
    Deny,
}

public enum FileChangeOperation
{
    Create,
    Edit,
    Overwrite,
}

public enum ChangeSetStatus
{
    Applied,
    Reverted,
    PartiallyReverted,
}
