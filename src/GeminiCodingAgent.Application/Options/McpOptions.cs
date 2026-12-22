namespace GeminiCodingAgent.Application.Options;

/// <summary>The local MCP tool server (spec §10).</summary>
public sealed class McpOptions
{
    public const string SectionName = "Mcp";

    /// <summary>
    /// Run the read, git and build/test tools through the MCP server. When false, or when the server cannot
    /// start, the same tools run inside the API process.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// The server program: a .dll (started with dotnet) or an executable. Empty: GeminiCodingAgent.McpServer.dll
    /// next to the API.
    /// </summary>
    public string ServerPath { get; set; } = string.Empty;

    /// <summary>A workspace's server process is stopped after this many idle minutes.</summary>
    public int IdleMinutes { get; set; } = 10;

    /// <summary>How long to wait for a server to start and list its tools.</summary>
    public int StartTimeoutSeconds { get; set; } = 30;
}
