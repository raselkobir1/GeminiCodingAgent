namespace GeminiCodingAgent.Application.Interfaces.FileSystem;

public sealed record FileSystemEntry(
    string Name,
    string FullPath,
    bool IsDirectory,
    bool IsLink,
    long Length,
    DateTime LastWriteTimeUtc);

/// <summary>Thin wrapper over the real file system so security logic can be tested in isolation.</summary>
public interface IFileSystem
{
    bool DirectoryExists(string path);

    bool FileExists(string path);

    /// <summary>True for symbolic links and Windows junctions (not for other reparse points such as cloud files).</summary>
    bool IsLink(string path);

    /// <summary>The final target of a link, or null if the path is not a link or the target cannot be resolved.</summary>
    string? GetFinalLinkTarget(string path);

    FileSystemEntry? GetEntry(string path);

    /// <summary>Direct children of a folder.</summary>
    IReadOnlyList<FileSystemEntry> GetEntries(string directory);

    Stream OpenRead(string path);

    Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a file atomically: the content goes to a temporary file in the same folder, which then
    /// replaces the target. Missing parent folders are created.
    /// </summary>
    Task WriteAtomicAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    void DeleteFile(string path);
}
