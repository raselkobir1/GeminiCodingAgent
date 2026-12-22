using GeminiCodingAgent.Application.Features.Attachments;

namespace GeminiCodingAgent.Application.Features.Conversations;

public sealed record CreateConversationRequest(string? Title);

public sealed record RenameConversationRequest(string Title);

public sealed record ConversationDto(Guid Id, string Title, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record MessageDto(
    Guid Id,
    string Role,
    string Content,
    string Status,
    string? Model,
    DateTime CreatedAt,
    IReadOnlyList<AttachmentDto> Attachments);
