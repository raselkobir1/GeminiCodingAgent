using GeminiCodingAgent.Domain.Common;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>A file uploaded for a chat message. It belongs to no message until the message is sent.</summary>
public sealed class MessageAttachment : Entity
{
    private MessageAttachment()
    {
    }

    public MessageAttachment(
        Guid userId,
        string fileName,
        string contentType,
        AttachmentKind kind,
        long sizeBytes,
        string sha256,
        string storagePath,
        DateTime createdAtUtc)
    {
        UserId = userId;
        FileName = fileName;
        ContentType = contentType;
        Kind = kind;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        StoragePath = storagePath;
        CreatedAt = createdAtUtc;
    }

    public Guid UserId { get; private set; }

    public Guid? MessageId { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public AttachmentKind Kind { get; private set; }

    public long SizeBytes { get; private set; }

    public string Sha256 { get; private set; } = string.Empty;

    /// <summary>Path relative to the app's data folder; never inside a workspace.</summary>
    public string StoragePath { get; private set; } = string.Empty;

    public DateTime CreatedAt { get; private set; }

    public void AttachTo(Guid messageId)
    {
        if (MessageId is not null)
        {
            throw new InvalidOperationException("The attachment already belongs to a message.");
        }

        MessageId = messageId;
    }
}
