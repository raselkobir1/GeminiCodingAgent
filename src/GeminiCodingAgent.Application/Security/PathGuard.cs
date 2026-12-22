using System.Text.RegularExpressions;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Options;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Security;

public enum PathAccess
{
    /// <summary>List or inspect a folder or file name. No extension check.</summary>
    Browse,

    /// <summary>Read a file's content. Extension allowlist applies.</summary>
    ReadFile,
}

/// <summary>A path that passed every check. <see cref="RelativePath"/> uses '/' and is empty for the root.</summary>
public sealed record ResolvedPath(string FullPath, string RelativePath);

/// <summary>
/// The single gate for every workspace file access (spec §6.3.2). It never trusts a path from the
/// user or the model: it rejects absolute paths, traversal, Windows path tricks, links that leave
/// the workspace, excluded folders, secret files and disallowed file types.
/// </summary>
public sealed partial class PathGuard(IFileSystem fileSystem, SecretFileFilter secrets, IOptions<WorkspaceOptions> options)
{
    private static readonly HashSet<string> WindowsDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly WorkspaceOptions _options = options.Value;
    private readonly HashSet<string> _allowedExtensions = new(
        WorkspaceDefaults.AllowedExtensions.Concat(options.Value.AdditionalAllowedExtensions).Select(NormalizeExtension),
        StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _allowedFileNames = new(WorkspaceDefaults.AllowedFileNames, StringComparer.OrdinalIgnoreCase);

    /// <summary>Path comparison of the host OS: case-insensitive on Windows and macOS (default file systems), case-sensitive on Linux.</summary>
    public static StringComparison PathComparison { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public long MaxFileSizeBytes => _options.MaxFileSizeBytes;

    public ResolvedPath Resolve(string rootPath, IReadOnlyCollection<string> workspaceExclusions, string? relativePath, PathAccess access)
    {
        var segments = ParseRelativePath(relativePath);
        var relative = string.Join('/', segments);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var full = segments.Count == 0 ? root : Path.GetFullPath(Path.Combine([root, .. segments]));

        // Defense in depth: segment parsing already rejects '..', but the resolved path is checked too.
        if (!IsInside(root, full))
        {
            throw Deny(PathDenialReason.OutsideWorkspace, "The path is outside the workspace.");
        }

        var exclusions = BuildExclusions(workspaceExclusions);
        var directorySegments = access == PathAccess.ReadFile ? segments.Take(segments.Count - 1) : segments;
        if (directorySegments.FirstOrDefault(exclusions.Contains) is { } excluded)
        {
            throw Deny(PathDenialReason.ExcludedDirectory, $"The folder '{excluded}' is excluded from this workspace.");
        }

        if (secrets.IsSecret(relative))
        {
            throw Deny(PathDenialReason.SecretFile, "Access to secret files (keys, credentials, .env) is blocked.");
        }

        CheckLinks(root, segments);

        if (access == PathAccess.ReadFile)
        {
            if (segments.Count == 0)
            {
                throw Deny(PathDenialReason.InvalidPath, "A file path is required.");
            }

            if (!IsReadableFileName(segments[^1]))
            {
                throw Deny(PathDenialReason.FileTypeNotAllowed, $"Files of type '{Path.GetExtension(segments[^1])}' cannot be read.");
            }
        }

        return new ResolvedPath(full, relative);
    }

    /// <summary>Whether a listed child should be hidden (excluded folder, secret, or a link when links are not allowed).</summary>
    public bool IsHidden(string childRelativePath, string name, bool isDirectory, bool isLink, IReadOnlySet<string> exclusions) =>
        (isDirectory && exclusions.Contains(name))
        || (isLink && !_options.AllowSymlinks)
        || secrets.IsSecret(childRelativePath);

    public bool IsReadableFileName(string fileName) =>
        _allowedFileNames.Contains(fileName) || _allowedExtensions.Contains(NormalizeExtension(Path.GetExtension(fileName)));

    public IReadOnlySet<string> BuildExclusions(IEnumerable<string> workspaceExclusions) =>
        new HashSet<string>(
            WorkspaceDefaults.ExcludedDirectories
                .Concat(_options.AdditionalExcludedDirectories)
                .Concat(workspaceExclusions)
                .Select(e => e.Trim().Trim('/', '\\'))
                .Where(e => e.Length > 0),
            StringComparer.OrdinalIgnoreCase);

    public static bool IsInside(string root, string fullPath)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(root);
        if (string.Equals(fullPath, normalizedRoot, PathComparison))
        {
            return true;
        }

        // Compare with a trailing separator so "/repo-evil" is not inside "/repo".
        return fullPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, PathComparison);
    }

    /// <summary>Splits and validates a workspace-relative path. Throws for anything that is not a plain relative path.</summary>
    internal static List<string> ParseRelativePath(string? relativePath)
    {
        var path = (relativePath ?? string.Empty).Trim();
        if (path.IndexOfAny(['\0', '\r', '\n']) >= 0 || path.Any(char.IsControl))
        {
            throw Deny(PathDenialReason.InvalidPath, "The path contains invalid characters.");
        }

        path = path.Replace('\\', '/');
        if (path.StartsWith('/') || path.StartsWith('~') || Path.IsPathRooted(path) || DriveLetter().IsMatch(path))
        {
            throw Deny(PathDenialReason.AbsolutePath, "Use a path relative to the workspace folder.");
        }

        var segments = new List<string>();
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                throw Deny(PathDenialReason.Traversal, "'..' is not allowed in workspace paths.");
            }

            ValidateSegment(segment);
            segments.Add(segment);
        }

        return segments;
    }

    private static void ValidateSegment(string segment)
    {
        // ':' would allow drive paths and NTFS alternate data streams (file.txt:hidden).
        if (segment.Contains(':', StringComparison.Ordinal))
        {
            throw Deny(PathDenialReason.InvalidPath, "':' is not allowed in workspace paths.");
        }

        // Windows silently drops trailing dots and spaces (".env." opens ".env"), which could bypass the secret check.
        if (segment.EndsWith('.') || segment.EndsWith(' '))
        {
            throw Deny(PathDenialReason.InvalidPath, "Names cannot end with a dot or a space.");
        }

        // 8.3 short names (e.g. SECRET~1.JSO) could also bypass name-based checks on Windows.
        if (ShortName().IsMatch(segment))
        {
            throw Deny(PathDenialReason.InvalidPath, "Short (8.3) file names are not allowed.");
        }

        var stem = segment.Split('.')[0];
        if (WindowsDeviceNames.Contains(stem))
        {
            throw Deny(PathDenialReason.InvalidPath, $"'{segment}' is a reserved device name.");
        }
    }

    private void CheckLinks(string root, List<string> segments)
    {
        var current = root;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            if (!fileSystem.IsLink(current))
            {
                continue;
            }

            if (!_options.AllowSymlinks)
            {
                throw Deny(PathDenialReason.Link, "Symbolic links and junctions are not followed in this workspace.");
            }

            var target = fileSystem.GetFinalLinkTarget(current);
            if (target is null || !IsInside(root, Path.GetFullPath(target)))
            {
                throw Deny(PathDenialReason.Link, "The link points outside the workspace.");
            }
        }
    }

    private static string NormalizeExtension(string extension) =>
        extension.Length == 0 || extension.StartsWith('.') ? extension : "." + extension;

    private static PathAccessDeniedException Deny(PathDenialReason reason, string message) => new(reason, message);

    [GeneratedRegex("^[A-Za-z]:")]
    private static partial Regex DriveLetter();

    [GeneratedRegex(@"~\d")]
    private static partial Regex ShortName();
}
