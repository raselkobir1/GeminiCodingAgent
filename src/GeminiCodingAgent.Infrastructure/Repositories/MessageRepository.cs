using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GeminiCodingAgent.Infrastructure.Repositories;

internal sealed class MessageRepository(AppDbContext db) : IMessageRepository
{
    public async Task<IReadOnlyList<Message>> GetRecentAsync(Guid conversationId, int limit, CancellationToken cancellationToken)
    {
        var newestFirst = await db.Messages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
        newestFirst.Reverse();
        return newestFirst;
    }

    public async Task<IReadOnlyList<Message>> GetAllAsync(Guid conversationId, CancellationToken cancellationToken) =>
        await db.Messages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Id)
            .ToListAsync(cancellationToken);

    public void Add(Message message) => db.Messages.Add(message);
}
