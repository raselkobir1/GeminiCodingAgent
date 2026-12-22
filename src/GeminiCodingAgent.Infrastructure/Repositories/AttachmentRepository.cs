using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GeminiCodingAgent.Infrastructure.Repositories;

internal sealed class AttachmentRepository(AppDbContext db) : IAttachmentRepository
{
    public Task<MessageAttachment?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken) =>
        db.MessageAttachments.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<MessageAttachment>> GetUnsentForUserAsync(
        Guid userId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.MessageAttachments
            .Where(a => a.UserId == userId && a.MessageId == null && ids.Contains(a.Id))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MessageAttachment>> GetForMessagesAsync(
        IReadOnlyCollection<Guid> messageIds, CancellationToken cancellationToken) =>
        messageIds.Count == 0
            ? []
            : await db.MessageAttachments
                .AsNoTracking()
                .Where(a => a.MessageId != null && messageIds.Contains(a.MessageId.Value))
                .OrderBy(a => a.CreatedAt)
                .ToListAsync(cancellationToken);

    public void Add(MessageAttachment attachment) => db.MessageAttachments.Add(attachment);

    public void Remove(MessageAttachment attachment) => db.MessageAttachments.Remove(attachment);
}
