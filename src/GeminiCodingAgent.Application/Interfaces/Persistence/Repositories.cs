using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.Application.Interfaces.Persistence;

public interface IUserRepository
{
    Task<bool> AnyAsync(CancellationToken cancellationToken);

    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<User?> GetByUsernameAsync(string normalizedUsername, CancellationToken cancellationToken);

    void Add(User user);
}

public sealed record ConversationListItem(Guid Id, string Title, DateTime CreatedAt, DateTime UpdatedAt);

public interface IConversationRepository
{
    Task<Conversation?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken);

    /// <summary>Newest first. <paramref name="search"/> matches the title or any message text.</summary>
    Task<(IReadOnlyList<ConversationListItem> Items, int TotalCount)> ListForUserAsync(
        Guid userId, string? search, int skip, int take, CancellationToken cancellationToken);

    void Add(Conversation conversation);

    void Remove(Conversation conversation);
}

public interface IMessageRepository
{
    /// <summary>The newest <paramref name="limit"/> messages, returned oldest first.</summary>
    Task<IReadOnlyList<Message>> GetRecentAsync(Guid conversationId, int limit, CancellationToken cancellationToken);

    /// <summary>All messages, oldest first, read-only.</summary>
    Task<IReadOnlyList<Message>> GetAllAsync(Guid conversationId, CancellationToken cancellationToken);

    void Add(Message message);
}

/// <summary>AI usage of one day, model and operation.</summary>
public sealed record UsageRow(
    DateOnly Day, string Model, string Operation, int Calls, long InputTokens, long OutputTokens, long ThinkingTokens, decimal? CostUsd);

public interface IAIUsageRepository
{
    void Add(AIUsageRecord record);

    /// <summary>Usage of the user from <paramref name="fromUtc"/> (inclusive) to <paramref name="toUtc"/> (exclusive), grouped by day (UTC), model and operation.</summary>
    Task<IReadOnlyList<UsageRow>> GetDailyAsync(Guid userId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken);
}

public interface IWorkspaceRepository
{
    Task<Workspace?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Workspace>> ListForUserAsync(Guid userId, CancellationToken cancellationToken);

    void Add(Workspace workspace);

    void Remove(Workspace workspace);
}

public interface IAttachmentRepository
{
    Task<MessageAttachment?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken);

    /// <summary>Attachments of this user that are not yet part of a sent message (tracked, so they can be linked).</summary>
    Task<IReadOnlyList<MessageAttachment>> GetUnsentForUserAsync(Guid userId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Read-only attachments of the given messages, oldest first.</summary>
    Task<IReadOnlyList<MessageAttachment>> GetForMessagesAsync(IReadOnlyCollection<Guid> messageIds, CancellationToken cancellationToken);

    void Add(MessageAttachment attachment);

    void Remove(MessageAttachment attachment);
}

public interface IAgentRunRepository
{
    Task<AgentRun?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<AgentRun?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AgentRun>> ListForUserAsync(Guid userId, Guid? workspaceId, int take, CancellationToken cancellationToken);

    /// <summary>True if the workspace has a run that is queued, running or waiting for approval.</summary>
    Task<bool> HasActiveRunAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>IDs of runs that were queued or running (used after a restart).</summary>
    Task<IReadOnlyList<Guid>> ListUnfinishedWorkAsync(CancellationToken cancellationToken);

    void Add(AgentRun run);
}

public interface IAgentStepRepository
{
    /// <summary>Steps with a sequence above <paramref name="afterSequence"/>, in order, read-only.</summary>
    Task<IReadOnlyList<AgentStep>> ListAsync(Guid runId, int afterSequence, CancellationToken cancellationToken);

    void Add(AgentStep step);
}

public interface IToolApprovalRepository
{
    Task<ToolApproval?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken);

    Task<ToolApproval?> FindForCallAsync(Guid runId, string toolCallId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ToolApproval>> ListPendingForUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ToolApproval>> ListPendingForRunAsync(Guid runId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ToolApproval>> ListExpiredPendingAsync(DateTime nowUtc, CancellationToken cancellationToken);

    void Add(ToolApproval approval);
}

public interface IToolExecutionLogRepository
{
    void Add(ToolExecutionLog log);
}

public interface IToolPolicyRepository
{
    /// <summary>The user's policies: user-wide ones and those for <paramref name="workspaceId"/> (if given).</summary>
    Task<IReadOnlyList<ToolPermissionPolicy>> ListAsync(Guid userId, Guid? workspaceId, CancellationToken cancellationToken);

    void Add(ToolPermissionPolicy policy);

    void Remove(ToolPermissionPolicy policy);
}

public interface IFileChangeSetRepository
{
    /// <summary>The change set of a run, with its changes, tracked.</summary>
    Task<FileChangeSet?> GetForRunAsync(Guid runId, CancellationToken cancellationToken);

    Task<FileChangeSet?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken);

    void Add(FileChangeSet changeSet);

    void AddChange(FileChange change);
}
