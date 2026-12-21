using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.Application.Features.Conversations;

public sealed class ConversationManager(
    IConversationRepository conversations,
    IMessageRepository messages,
    IUnitOfWork unitOfWork,
    TimeProvider time)
{
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 200;

    public async Task<ConversationDto> CreateAsync(Guid userId, CreateConversationRequest request, CancellationToken ct)
    {
        var conversation = new Conversation(userId, request.Title, time.GetUtcNow().UtcDateTime);
        conversations.Add(conversation);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task<PagedResult<ConversationDto>> ListAsync(
        Guid userId, string? search, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (search is { Length: > MaxSearchLength })
        {
            throw RequestValidationException.For("search", $"Search text can be at most {MaxSearchLength} characters.");
        }

        var (items, total) = await conversations.ListForUserAsync(userId, search, (page - 1) * pageSize, pageSize, ct);
        return new PagedResult<ConversationDto>(
            [.. items.Select(c => new ConversationDto(c.Id, c.Title, c.CreatedAt, c.UpdatedAt))],
            page,
            pageSize,
            total);
    }

    public async Task<ConversationDto> GetAsync(Guid userId, Guid id, CancellationToken ct) =>
        ToDto(await GetOwnedAsync(userId, id, ct));

    public async Task<ConversationDto> RenameAsync(
        Guid userId, Guid id, RenameConversationRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw RequestValidationException.For(nameof(request.Title), "The title cannot be empty.");
        }

        var conversation = await GetOwnedAsync(userId, id, ct);
        conversation.Rename(request.Title, time.GetUtcNow().UtcDateTime);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task DeleteAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var conversation = await GetOwnedAsync(userId, id, ct);
        conversations.Remove(conversation);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<MessageDto>> GetMessagesAsync(Guid userId, Guid id, CancellationToken ct)
    {
        await GetOwnedAsync(userId, id, ct);
        var all = await messages.GetAllAsync(id, ct);
        return [.. all.Select(ToDto)];
    }

    internal static MessageDto ToDto(Message m) =>
        new(m.Id, m.Role.ToString().ToLowerInvariant(), m.Content, m.Status.ToString().ToLowerInvariant(), m.Model, m.CreatedAt);

    private static ConversationDto ToDto(Conversation c) => new(c.Id, c.Title, c.CreatedAt, c.UpdatedAt);

    private async Task<Conversation> GetOwnedAsync(Guid userId, Guid id, CancellationToken ct) =>
        await conversations.GetForUserAsync(id, userId, ct) ?? throw new NotFoundException("Conversation");
}
