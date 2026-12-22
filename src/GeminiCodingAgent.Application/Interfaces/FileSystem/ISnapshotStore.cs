namespace GeminiCodingAgent.Application.Interfaces.FileSystem;

/// <summary>Keeps original file contents so agent changes can be undone ({DataRoot}/snapshots/...).</summary>
public interface ISnapshotStore
{
    /// <summary>Saves a snapshot and returns its storage path (relative to the data folder).</summary>
    Task<string> SaveAsync(Guid changeSetId, Guid changeId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    Task<byte[]> ReadAsync(string storagePath, CancellationToken cancellationToken);
}
