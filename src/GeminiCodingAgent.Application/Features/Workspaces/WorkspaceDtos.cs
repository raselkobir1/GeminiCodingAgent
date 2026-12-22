namespace GeminiCodingAgent.Application.Features.Workspaces;

public sealed record RegisterWorkspaceRequest(string RootPath, string? Name, IReadOnlyList<string>? ExcludedDirectories);

public sealed record UpdateWorkspaceRequest(string Name, IReadOnlyList<string>? ExcludedDirectories);

public sealed record WorkspaceDto(
    Guid Id,
    string Name,
    string RootPath,
    IReadOnlyList<string> ExcludedDirectories,
    IReadOnlyList<string> DefaultExcludedDirectories,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>A file or folder. <see cref="Children"/> is null for folders that were not loaded (depth limit).</summary>
public sealed record TreeNodeDto(
    string Name,
    string Path,
    string Type,
    long? Size,
    bool Readable,
    IReadOnlyList<TreeNodeDto>? Children);

public sealed record WorkspaceTreeDto(TreeNodeDto Root, int EntryCount, bool Truncated);

public sealed record FileContentDto(
    string Path,
    string Content,
    string Sha256,
    long SizeBytes,
    int TotalLines,
    int StartLine,
    int EndLine);

public sealed record WorkspaceSearchRequest(
    string Query,
    bool Regex = false,
    bool CaseSensitive = false,
    string? Path = null,
    string? Glob = null,
    int? MaxResults = null);

public sealed record SearchMatchDto(string Path, int Line, int Column, string Text);

public sealed record WorkspaceSearchResultDto(
    IReadOnlyList<SearchMatchDto> Matches,
    int FilesSearched,
    bool Truncated,
    bool TimedOut);
