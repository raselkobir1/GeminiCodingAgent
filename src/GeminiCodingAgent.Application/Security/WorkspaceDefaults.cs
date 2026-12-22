namespace GeminiCodingAgent.Application.Security;

/// <summary>Built-in rules from spec §6.3.1 and §6.3.2. Configuration can add to these, never remove.</summary>
public static class WorkspaceDefaults
{
    public static readonly IReadOnlyList<string> ExcludedDirectories =
    [
        "bin", "obj", "node_modules", ".git", ".vs", ".vscode", ".idea", "dist", "build", "out",
        "coverage", ".angular", ".next", "packages", "TestResults", "__pycache__", ".venv", "venv",
    ];

    /// <summary>Always enforced; cannot be turned off from configuration or the UI.</summary>
    public static readonly IReadOnlyList<string> SecretPatterns =
    [
        ".env", ".env.*", "*.env", "*.pem", "*.key", "*.pfx", "*.p12", "*.cer", "*.crt", "*.jks", "*.keystore",
        "id_rsa*", "id_ed25519*", "id_ecdsa*", "*.ppk", ".npmrc", ".pypirc", ".netrc", ".git-credentials",
        "secrets.json", "appsettings.*.Production.json", "appsettings.Production.json",
        "*.publishsettings", "*.azureProfile", "credentials", "credentials.json", "service-account*.json",
        "*.kdbx", ".aws/**", ".azure/**", ".ssh/**", ".docker/config.json",
    ];

    public static readonly IReadOnlyList<string> AllowedExtensions =
    [
        ".cs", ".csproj", ".sln", ".slnx", ".props", ".targets", ".json", ".xml", ".config", ".razor", ".cshtml",
        ".ts", ".tsx", ".js", ".mjs", ".cjs", ".html", ".css", ".scss", ".less", ".md", ".txt", ".yml", ".yaml",
        ".toml", ".sql", ".sh", ".ps1", ".py", ".gitignore", ".gitattributes", ".editorconfig", ".dockerfile",
    ];

    /// <summary>Files without an allowed extension that are still readable.</summary>
    public static readonly IReadOnlyList<string> AllowedFileNames =
    [
        "Dockerfile", "Makefile", "LICENSE", "README", ".dockerignore",
    ];
}
