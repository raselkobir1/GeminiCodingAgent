using GeminiCodingAgent.Domain.Common;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>A registered local project folder. Only registered workspaces can be read by the app.</summary>
public sealed class Workspace : Entity
{
    public const int MaxNameLength = 100;

    private Workspace()
    {
    }

    public Workspace(Guid userId, string name, string rootPath, IEnumerable<string> excludedDirectories, DateTime createdAtUtc)
    {
        UserId = userId;
        Name = name;
        RootPath = rootPath;
        ExcludedDirectories = [.. excludedDirectories];
        CreatedAt = createdAtUtc;
        UpdatedAt = createdAtUtc;
    }

    public Guid UserId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Absolute, normalized path of the project folder on this computer.</summary>
    public string RootPath { get; private set; } = string.Empty;

    /// <summary>Extra folder names to hide, in addition to the default exclusions.</summary>
    public List<string> ExcludedDirectories { get; private set; } = [];

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public void Update(string name, IEnumerable<string> excludedDirectories, DateTime nowUtc)
    {
        Name = name;
        ExcludedDirectories = [.. excludedDirectories];
        UpdatedAt = nowUtc;
    }
}
