using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.Application.Features.Workspaces;

/// <summary>Registers and manages workspaces. Removing a workspace never touches its files.</summary>
public sealed class WorkspaceManager(
    IWorkspaceRepository workspaces,
    IUnitOfWork unitOfWork,
    IFileSystem fileSystem,
    SecretFileFilter secrets,
    TimeProvider time)
{
    public const int MaxExclusions = 50;

    public async Task<WorkspaceDto> RegisterAsync(Guid userId, RegisterWorkspaceRequest request, CancellationToken ct)
    {
        var root = ValidateRoot(request.RootPath);
        var existing = await workspaces.ListForUserAsync(userId, ct);
        if (existing.Any(w => PathGuard.PathComparer.Equals(w.RootPath, root)))
        {
            throw new ConflictException("This folder is already registered as a workspace.");
        }

        var name = NormalizeName(request.Name, Path.GetFileName(root));
        var workspace = new Workspace(userId, name, root, NormalizeExclusions(request.ExcludedDirectories), Now());
        workspaces.Add(workspace);
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(workspace);
    }

    public async Task<IReadOnlyList<WorkspaceDto>> ListAsync(Guid userId, CancellationToken ct) =>
        [.. (await workspaces.ListForUserAsync(userId, ct)).Select(ToDto)];

    public async Task<WorkspaceDto> GetAsync(Guid userId, Guid id, CancellationToken ct) =>
        ToDto(await GetOwnedAsync(userId, id, ct));

    public async Task<WorkspaceDto> UpdateAsync(Guid userId, Guid id, UpdateWorkspaceRequest request, CancellationToken ct)
    {
        var workspace = await GetOwnedAsync(userId, id, ct);
        workspace.Update(NormalizeName(request.Name, workspace.Name), NormalizeExclusions(request.ExcludedDirectories), Now());
        await unitOfWork.SaveChangesAsync(ct);
        return ToDto(workspace);
    }

    public async Task DeleteAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var workspace = await GetOwnedAsync(userId, id, ct);
        workspaces.Remove(workspace);
        await unitOfWork.SaveChangesAsync(ct);
    }

    internal async Task<Workspace> GetOwnedAsync(Guid userId, Guid id, CancellationToken ct) =>
        await workspaces.GetForUserAsync(id, userId, ct) ?? throw new NotFoundException("Workspace");

    /// <summary>The folder must exist, be fully qualified, and not be a drive root, the home folder or a parent of it.</summary>
    internal string ValidateRoot(string? rootPath)
    {
        var input = rootPath?.Trim().Trim('"') ?? string.Empty;
        if (input.Length == 0 || !Path.IsPathFullyQualified(input))
        {
            throw RequestValidationException.For("RootPath", "Enter the full path of the project folder.");
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
        if (!fileSystem.DirectoryExists(root))
        {
            throw RequestValidationException.For("RootPath", "The folder does not exist.");
        }

        if (fileSystem.IsLink(root))
        {
            // Register the real folder, so later checks compare against the actual location.
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                fileSystem.GetFinalLinkTarget(root)
                ?? throw RequestValidationException.For("RootPath", "The link target cannot be resolved.")));
        }

        var driveRoot = Path.GetPathRoot(root);
        if (driveRoot is not null && string.Equals(Path.TrimEndingDirectorySeparator(driveRoot), root, PathGuard.PathComparison))
        {
            throw RequestValidationException.For("RootPath", "A drive or file-system root cannot be a workspace.");
        }

        var home = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (home.Length > 0 && PathGuard.IsInside(root, home))
        {
            throw RequestValidationException.For(
                "RootPath", "Your home folder (or a folder containing it) cannot be a workspace. Choose a project folder.");
        }

        var withoutDrive = root[(driveRoot?.Length ?? 0)..].Replace('\\', '/');
        if (secrets.IsSecret(withoutDrive))
        {
            throw RequestValidationException.For("RootPath", "This folder holds secrets (keys or credentials) and cannot be a workspace.");
        }

        return root;
    }

    internal static List<string> NormalizeExclusions(IReadOnlyList<string>? exclusions)
    {
        var result = new List<string>();
        foreach (var raw in exclusions ?? [])
        {
            var name = raw.Trim().Trim('/', '\\');
            if (name.Length == 0)
            {
                continue;
            }

            if (name.IndexOfAny(['/', '\\', ':']) >= 0 || name == ".." || name == ".")
            {
                throw RequestValidationException.For("ExcludedDirectories", $"'{raw}' must be a single folder name, such as 'logs'.");
            }

            if (!result.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(name);
            }
        }

        return result.Count > MaxExclusions
            ? throw RequestValidationException.For("ExcludedDirectories", $"At most {MaxExclusions} folders can be excluded.")
            : result;
    }

    private static string NormalizeName(string? name, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
        return value.Length > Workspace.MaxNameLength ? value[..Workspace.MaxNameLength] : value;
    }

    private static WorkspaceDto ToDto(Workspace w) =>
        new(w.Id, w.Name, w.RootPath, w.ExcludedDirectories, WorkspaceDefaults.ExcludedDirectories, w.CreatedAt, w.UpdatedAt);

    private DateTime Now() => time.GetUtcNow().UtcDateTime;
}
