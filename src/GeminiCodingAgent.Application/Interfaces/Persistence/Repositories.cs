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
