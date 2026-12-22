namespace GeminiCodingAgent.Application.Options;

/// <summary>
/// Workspace limits. The built-in exclusions, allowlist and secret patterns live in
/// <see cref="Security.WorkspaceDefaults"/>; the lists here only add to them.
/// </summary>
public sealed class WorkspaceOptions
{
    public const string SectionName = "Workspace";

    public int MaxFileSizeMB { get; set; } = 5;

    public bool AllowSymlinks { get; set; }

    public List<string> AdditionalExcludedDirectories { get; set; } = [];

    public List<string> AdditionalAllowedExtensions { get; set; } = [];

    public List<string> AdditionalSecretPatterns { get; set; } = [];

    /// <summary>Most entries returned by one structure (tree) request.</summary>
    public int MaxTreeEntries { get; set; } = 5000;

    public int MaxSearchResults { get; set; } = 200;

    public int SearchTimeoutSeconds { get; set; } = 10;

    /// <summary>Files larger than this are skipped by search.</summary>
    public int MaxSearchFileSizeKB { get; set; } = 1024;

    public long MaxFileSizeBytes => MaxFileSizeMB * 1024L * 1024L;
}
