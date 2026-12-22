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

public interface IAIUsageRepository
{
    void Add(AIUsageRecord record);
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
