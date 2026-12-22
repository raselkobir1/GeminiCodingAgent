using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Infrastructure.FileSystem;

/// <summary>Original file contents for undo, in {DataRoot}/snapshots/{changeSetId}/{id}.</summary>
internal sealed class LocalSnapshotStore(IOptions<StorageOptions> options) : ISnapshotStore
{
    private readonly string _dataRoot = options.Value.ResolveDataRoot();

    public async Task<string> SaveAsync(Guid changeSetId, Guid changeId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var relative = $"snapshots/{changeSetId:N}/{changeId:N}";
        var full = ToFullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await stream.WriteAsync(content, cancellationToken);
        return relative;
    }

    public Task<byte[]> ReadAsync(string storagePath, CancellationToken cancellationToken) =>
        File.ReadAllBytesAsync(ToFullPath(storagePath), cancellationToken);

    private string ToFullPath(string storagePath)
    {
        var root = Path.GetFullPath(Path.Combine(_dataRoot, "snapshots"));
        var full = Path.GetFullPath(Path.Combine(_dataRoot, storagePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Invalid snapshot path.");
        }

        return full;
    }
}
