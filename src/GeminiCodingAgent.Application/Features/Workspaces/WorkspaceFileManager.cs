using System.Diagnostics;
using System.Text.RegularExpressions;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Workspaces;

/// <summary>Read-only access to workspace files. Every path goes through <see cref="PathGuard"/>.</summary>
public sealed partial class WorkspaceFileManager(
    WorkspaceManager workspaces,
    IFileSystem fileSystem,
    PathGuard guard,
    IOptions<WorkspaceOptions> options,
    ILogger<WorkspaceFileManager> logger)
{
    public const int MaxTreeDepth = 6;
    public const int MaxQueryLength = 500;
    private const int MaxMatchTextLength = 300;

    private readonly WorkspaceOptions _options = options.Value;

    public async Task<WorkspaceTreeDto> GetStructureAsync(Guid userId, Guid workspaceId, string? path, int depth, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(userId, workspaceId, ct);
        var target = Resolve(workspace, path, PathAccess.Browse);
        if (!fileSystem.DirectoryExists(target.FullPath))
        {
            throw new NotFoundException("Folder");
        }

        depth = Math.Clamp(depth, 1, MaxTreeDepth);
        var exclusions = guard.BuildExclusions(workspace.ExcludedDirectories);
        var count = 0;
        var truncated = false;

        TreeNodeDto Build(string fullPath, string relative, int remainingDepth)
        {
            var name = relative.Length == 0 ? workspace.Name : relative[(relative.LastIndexOf('/') + 1)..];
            if (remainingDepth == 0)
            {
                return new TreeNodeDto(name, relative, "directory", null, false, null);
            }

            var children = new List<TreeNodeDto>();
            foreach (var entry in VisibleChildren(fullPath, relative, exclusions))
            {
                if (count >= _options.MaxTreeEntries)
                {
                    truncated = true;
                    break;
                }

                ct.ThrowIfCancellationRequested();
                count++;
                var childRelative = Join(relative, entry.Name);
                children.Add(entry.IsDirectory
                    ? Build(entry.FullPath, childRelative, remainingDepth - 1)
                    : new TreeNodeDto(entry.Name, childRelative, "file", entry.Length, guard.IsReadableFileName(entry.Name), null));
            }

            return new TreeNodeDto(name, relative, "directory", null, false, children);
        }

        var root = Build(target.FullPath, target.RelativePath, depth);
        return new WorkspaceTreeDto(root, count, truncated);
    }

    public async Task<FileContentDto> ReadFileAsync(
        Guid userId, Guid workspaceId, string? path, int? startLine, int? endLine, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(userId, workspaceId, ct);
        var target = Resolve(workspace, path, PathAccess.ReadFile);
        var entry = fileSystem.GetEntry(target.FullPath);
        if (entry is null || entry.IsDirectory)
        {
            throw new NotFoundException("File");
        }

        if (entry.Length > guard.MaxFileSizeBytes)
        {
            throw Denied(workspace, target.RelativePath, PathDenialReason.TooLarge,
                $"The file is larger than {_options.MaxFileSizeMB} MB.");
        }

        var bytes = await ReadAllBytesAsync(target.FullPath, ct);
        if (TextFileDecoder.LooksBinary(bytes))
        {
            throw Denied(workspace, target.RelativePath, PathDenialReason.Binary, "Binary files cannot be shown.");
        }

        var lines = TextFileDecoder.SplitLines(TextFileDecoder.Decode(bytes));
        var total = lines.Length;
        var start = startLine ?? 1;
        var end = endLine ?? total;
        if (start < 1 || end < start)
        {
            throw RequestValidationException.For("startLine", "Use 1 <= startLine <= endLine.");
        }

        end = Math.Min(end, total);
        var content = start > total ? string.Empty : string.Join('\n', lines[(start - 1)..end]);
        return new FileContentDto(target.RelativePath, content, TextFileDecoder.Sha256(bytes), bytes.Length, total, start, Math.Max(end, start - 1));
    }

    public async Task<WorkspaceSearchResultDto> SearchAsync(
        Guid userId, Guid workspaceId, WorkspaceSearchRequest request, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(userId, workspaceId, ct);
        var matcher = CreateMatcher(request);
        var glob = string.IsNullOrWhiteSpace(request.Glob) ? null : GlobToRegex(request.Glob.Trim());
        var globMatchesPath = glob is not null && request.Glob!.Replace('\\', '/').Contains('/', StringComparison.Ordinal);
        var start = Resolve(workspace, request.Path, PathAccess.Browse);
        if (!fileSystem.DirectoryExists(start.FullPath))
        {
            throw new NotFoundException("Folder");
        }

        var maxResults = Math.Clamp(request.MaxResults ?? _options.MaxSearchResults, 1, _options.MaxSearchResults);
        var maxFileBytes = _options.MaxSearchFileSizeKB * 1024L;
        var exclusions = guard.BuildExclusions(workspace.ExcludedDirectories);
        var deadline = Stopwatch.StartNew();
        var budget = TimeSpan.FromSeconds(_options.SearchTimeoutSeconds);

        var matches = new List<SearchMatchDto>();
        var filesSearched = 0;
        var truncated = false;
        var timedOut = false;
        var pending = new Stack<(string Full, string Relative)>();
        pending.Push((start.FullPath, start.RelativePath));

        while (pending.Count > 0 && !truncated && !timedOut)
        {
            var (directory, relativeDirectory) = pending.Pop();
            var children = VisibleChildren(directory, relativeDirectory, exclusions);

            // Push folders in reverse so they are visited in name order.
            foreach (var folder in children.Where(c => c.IsDirectory).Reverse())
            {
                pending.Push((folder.FullPath, Join(relativeDirectory, folder.Name)));
            }

            foreach (var file in children.Where(c => !c.IsDirectory))
            {
                ct.ThrowIfCancellationRequested();
                if (deadline.Elapsed > budget)
                {
                    timedOut = true;
                    break;
                }

                var relative = Join(relativeDirectory, file.Name);
                if (file.Length > maxFileBytes || !guard.IsReadableFileName(file.Name)
                    || (glob is not null && !glob.IsMatch(globMatchesPath ? relative : file.Name)))
                {
                    continue;
                }

                var bytes = await ReadAllBytesAsync(file.FullPath, ct);
                if (TextFileDecoder.LooksBinary(bytes))
                {
                    continue;
                }

                filesSearched++;
                var lines = TextFileDecoder.SplitLines(TextFileDecoder.Decode(bytes));
                for (var i = 0; i < lines.Length; i++)
                {
                    int column;
                    try
                    {
                        column = matcher(lines[i]);
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        timedOut = true;
                        break;
                    }

                    if (column < 0)
                    {
                        continue;
                    }

                    if (matches.Count >= maxResults)
                    {
                        truncated = true;
                        break;
                    }

                    var text = lines[i].Trim();
                    matches.Add(new SearchMatchDto(relative, i + 1, column + 1,
                        text.Length > MaxMatchTextLength ? text[..MaxMatchTextLength] + "…" : text));
                }

                if (truncated || timedOut)
                {
                    break;
                }
            }
        }

        return new WorkspaceSearchResultDto(matches, filesSearched, truncated, timedOut);
    }

    /// <summary>Converts a file glob: "*.cs" matches file names; a pattern with '/' matches the relative path. "**" spans folders.</summary>
    internal static Regex GlobToRegex(string glob)
    {
        if (glob.Length > 200)
        {
            throw RequestValidationException.For("glob", "The file filter is too long.");
        }

        var pattern = Regex.Escape(glob.Replace('\\', '/'))
            .Replace(@"\*\*/", "(.*/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal);
        return new Regex("^" + pattern + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    private static Func<string, int> CreateMatcher(WorkspaceSearchRequest request)
    {
        var query = request.Query ?? string.Empty;
        if (query.Trim().Length == 0)
        {
            throw RequestValidationException.For("query", "Enter text to search for.");
        }

        if (query.Length > MaxQueryLength)
        {
            throw RequestValidationException.For("query", $"The search text can be at most {MaxQueryLength} characters.");
        }

        if (!request.Regex)
        {
            var comparison = request.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            return line => line.IndexOf(query, comparison);
        }

        Regex regex;
        try
        {
            var flags = RegexOptions.CultureInvariant | (request.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            regex = new Regex(query, flags, TimeSpan.FromMilliseconds(200));
        }
        catch (ArgumentException ex)
        {
            throw RequestValidationException.For("query", "The regular expression is not valid: " + ex.Message);
        }

        return line => regex.Match(line) is { Success: true } m ? m.Index : -1;
    }

    private List<FileSystemEntry> VisibleChildren(string fullPath, string relative, IReadOnlySet<string> exclusions) =>
    [
        .. fileSystem.GetEntries(fullPath)
            .Where(e => !guard.IsHidden(Join(relative, e.Name), e.Name, e.IsDirectory, e.IsLink, exclusions))
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase),
    ];

    private ResolvedPath Resolve(Workspace workspace, string? path, PathAccess access)
    {
        try
        {
            return guard.Resolve(workspace.RootPath, workspace.ExcludedDirectories, path, access);
        }
        catch (PathAccessDeniedException ex)
        {
            LogDenied(logger, workspace.Id, ex.Reason, path);
            throw;
        }
    }

    private PathAccessDeniedException Denied(Workspace workspace, string path, PathDenialReason reason, string message)
    {
        LogDenied(logger, workspace.Id, reason, path);
        return new PathAccessDeniedException(reason, message);
    }

    private async Task<byte[]> ReadAllBytesAsync(string fullPath, CancellationToken ct)
    {
        await using var stream = fileSystem.OpenRead(fullPath);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private static string Join(string relative, string name) => relative.Length == 0 ? name : relative + "/" + name;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Blocked workspace access: workspace {WorkspaceId}, reason {Reason}, path '{Path}'")]
    private static partial void LogDenied(ILogger logger, Guid workspaceId, PathDenialReason reason, string? path);
}
