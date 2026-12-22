using GeminiCodingAgent.Domain.Common;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Domain.Entities;

public sealed class Message : Entity
{
    private Message()
    {
    }

    public Message(Guid conversationId, MessageRole role, string content, DateTime createdAtUtc)
    {
        ConversationId = conversationId;
        Role = role;
        Content = content;
        CreatedAt = createdAtUtc;
    }

    public Guid ConversationId { get; private set; }

    public MessageRole Role { get; private set; }

    /// <summary>Plain text shown to the user.</summary>
    public string Content { get; private set; } = string.Empty;

    /// <summary>
    /// The provider's raw turn (JSON), stored unchanged so provider data such as thought
    /// signatures can be sent back exactly as received. Null for user messages.
    /// </summary>
    public string? ProviderPayload { get; private set; }

    public string? Model { get; private set; }

    public MessageStatus Status { get; private set; } = MessageStatus.Completed;

    public DateTime CreatedAt { get; private set; }

    public void Complete(string content, string? providerPayload, string? model, MessageStatus status)
    {
        Content = content;
        ProviderPayload = providerPayload;
        Model = model;
        Status = status;
    }
}
