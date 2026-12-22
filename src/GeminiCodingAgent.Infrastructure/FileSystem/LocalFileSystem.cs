using GeminiCodingAgent.Application.Interfaces.FileSystem;

namespace GeminiCodingAgent.Infrastructure.FileSystem;

/// <summary>The real file system (System.IO), identical on Windows and macOS.</summary>
internal sealed class LocalFileSystem : IFileSystem
{
    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool FileExists(string path) => File.Exists(path);

    public bool IsLink(string path)
    {
        var info = Info(path);

        // LinkTarget is set for symbolic links and Windows junctions only; cloud-file reparse points
        // (OneDrive placeholders and similar) are ordinary files and are not treated as links.
        return info is { Exists: true } && info.LinkTarget is not null;
    }

    public string? GetFinalLinkTarget(string path)
    {
        try
        {
            return Info(path)?.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public FileSystemEntry? GetEntry(string path)
    {
        var info = Info(path);
        return info is { Exists: true } ? ToEntry(info) : null;
    }

    public IReadOnlyList<FileSystemEntry> GetEntries(string directory)
    {
        try
        {
            return [.. new DirectoryInfo(directory)
                .EnumerateFileSystemInfos("*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.System,
                    RecurseSubdirectories = false,
                })
                .Select(ToEntry)];
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    public Stream OpenRead(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);

    private static FileSystemInfo? Info(string path)
    {
        if (Directory.Exists(path))
        {
            return new DirectoryInfo(path);
        }

        var file = new FileInfo(path);

        // A broken link still exists as a link even though its target does not.
        return file.Exists || file.LinkTarget is not null ? file : null;
    }

    private static FileSystemEntry ToEntry(FileSystemInfo info) => new(
        info.Name,
        info.FullName,
        info is DirectoryInfo,
        info.LinkTarget is not null,
        info is FileInfo file && file.Exists ? file.Length : 0,
        info.LastWriteTimeUtc);
}
