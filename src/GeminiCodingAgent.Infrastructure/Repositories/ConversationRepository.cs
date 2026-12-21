using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Persistence;
using GeminiCodingAgent.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace GeminiCodingAgent.Infrastructure.Repositories;

internal sealed class ConversationRepository(AppDbContext db) : IConversationRepository
{
    public Task<Conversation?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken) =>
        db.Conversations.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, cancellationToken);

    public async Task<(IReadOnlyList<ConversationListItem> Items, int TotalCount)> ListForUserAsync(
        Guid userId, string? search, int skip, int take, CancellationToken cancellationToken)
    {
        var query = db.Conversations.AsNoTracking().Where(c => c.UserId == userId);

        if (search is not null)
        {
            var titlePattern = "%" + EscapeLike(search) + "%";
            query = query.Where(c =>
                EF.Functions.ILike(c.Title, titlePattern, "\\")
                || db.Messages.Any(m =>
                    m.ConversationId == c.Id
                    && EF.Property<NpgsqlTsVector>(m, MessageConfiguration.SearchVector)
                        .Matches(EF.Functions.PlainToTsQuery("simple", search))));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(c => c.UpdatedAt)
            .ThenByDescending(c => c.Id)
            .Skip(skip)
            .Take(take)
            .Select(c => new ConversationListItem(c.Id, c.Title, c.CreatedAt, c.UpdatedAt))
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public void Add(Conversation conversation) => db.Conversations.Add(conversation);

    public void Remove(Conversation conversation) => db.Conversations.Remove(conversation);

    internal static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
