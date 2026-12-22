namespace GeminiCodingAgent.Application.Interfaces.FileSystem;

/// <summary>Stores uploaded attachments in the app's data folder (never inside a workspace).</summary>
public interface IAttachmentStorage
{
    /// <summary>Saves the bytes and returns a storage path relative to the data folder.</summary>
    Task<string> SaveAsync(Guid userId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    Task<byte[]> ReadAsync(string storagePath, CancellationToken cancellationToken);

    void Delete(string storagePath);
}
