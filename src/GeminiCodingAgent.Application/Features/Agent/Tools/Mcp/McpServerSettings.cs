namespace GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;

/// <summary>Settings the app passes to the MCP server process, as environment variables.</summary>
public static class McpServerSettings
{
    /// <summary>Prefix of the variables; e.g. GCA_MCP_Workspace__MaxFileSizeBytes is Workspace:MaxFileSizeBytes.</summary>
    public const string EnvironmentPrefix = "GCA_MCP_";
}
