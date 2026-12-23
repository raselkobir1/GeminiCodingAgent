namespace GeminiCodingAgent.Application.Options;

/// <summary>Semantic search and project memory (spec §6.6, Phase 6).</summary>
public sealed class KnowledgeOptions
{
    public const string SectionName = "Knowledge";

    /// <summary>The pgvector column is vector(768); changing this needs a migration.</summary>
    public const int Dimensions = 768;

    /// <summary>Files larger than this are not indexed.</summary>
    public int MaxFileSizeKB { get; set; } = 256;

    /// <summary>A workspace with more indexable files than this is indexed only up to this many.</summary>
    public int MaxFilesPerWorkspace { get; set; } = 5000;

    /// <summary>Texts per embedding request.</summary>
    public int EmbeddingBatchSize { get; set; } = 50;

    /// <summary>About 1,500 tokens.</summary>
    public int MaxChunkChars { get; set; } = 6000;

    public int WindowLines { get; set; } = 60;

    public int OverlapLines { get; set; } = 10;

    /// <summary>File extensions that are indexed (lower case, with the dot). Other files are skipped.</summary>
    public List<string> IndexedExtensions { get; set; } =
    [
        ".cs", ".csx", ".fs", ".vb", ".razor", ".cshtml", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".html", ".htm",
        ".css", ".scss", ".less", ".json", ".xml", ".csproj", ".fsproj", ".props", ".targets", ".slnx", ".sql",
        ".md", ".txt", ".yml", ".yaml", ".toml", ".py", ".java", ".kt", ".go", ".rs", ".rb", ".php", ".swift",
        ".c", ".h", ".cpp", ".hpp", ".sh", ".ps1", ".psm1", ".dockerfile", ".proto", ".graphql",
    ];

    /// <summary>File names that are never indexed (generated or lock files).</summary>
    public List<string> SkippedFileNames { get; set; } =
    [
        "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "packages.lock.json", "npm-shrinkwrap.json",
    ];

    /// <summary>Summarize a conversation again once it has this many new messages.</summary>
    public int SummarizeEveryMessages { get; set; } = 4;

    /// <summary>Characters of the conversation sent to the model to write a summary.</summary>
    public int MaxSummaryInputChars { get; set; } = 30_000;

    public int MaxSearchResults { get; set; } = 10;

    /// <summary>Past conversations a new message can use as context.</summary>
    public int MaxContextConversations { get; set; } = 3;
}
