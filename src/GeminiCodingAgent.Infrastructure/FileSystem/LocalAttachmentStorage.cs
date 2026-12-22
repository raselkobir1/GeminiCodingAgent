using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Infrastructure.FileSystem;

/// <summary>Keeps attachments in {DataRoot}/attachments/{userId}/{random id}.</summary>
internal sealed class LocalAttachmentStorage(IOptions<StorageOptions> options) : IAttachmentStorage
{
    private readonly string _dataRoot = options.Value.ResolveDataRoot();

    public async Task<string> SaveAsync(Guid userId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var relative = $"attachments/{userId:N}/{Guid.NewGuid():N}";
        var full = ToFullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await stream.WriteAsync(content, cancellationToken);
        return relative;
    }

    public Task<byte[]> ReadAsync(string storagePath, CancellationToken cancellationToken) =>
        File.ReadAllBytesAsync(ToFullPath(storagePath), cancellationToken);

    public void Delete(string storagePath)
    {
        var full = ToFullPath(storagePath);
        if (File.Exists(full))
        {
            File.Delete(full);
        }
    }

    /// <summary>Storage paths come from the database, but are still checked to stay inside the attachments folder.</summary>
    private string ToFullPath(string storagePath)
    {
        var root = Path.GetFullPath(Path.Combine(_dataRoot, "attachments"));
        var full = Path.GetFullPath(Path.Combine(_dataRoot, storagePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Invalid attachment storage path.");
        }

        return full;
    }
}
