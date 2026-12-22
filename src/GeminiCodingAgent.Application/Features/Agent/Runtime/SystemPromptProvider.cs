using System.Reflection;

namespace GeminiCodingAgent.Application.Features.Agent.Runtime;

/// <summary>The agent's system prompt (spec §14), kept as an embedded, versioned resource.</summary>
public sealed class SystemPromptProvider
{
    public const string Version = "1";

    private readonly string _template;

    public SystemPromptProvider()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("GeminiCodingAgent.Application.Agent.SystemPrompt.md")
            ?? throw new InvalidOperationException("The agent system prompt resource is missing.");
        using var reader = new StreamReader(stream);
        _template = reader.ReadToEnd();
    }

    public string Build(string workspaceName, string operatingSystem) =>
        _template
            .Replace("{{workspace}}", workspaceName, StringComparison.Ordinal)
            .Replace("{{os}}", operatingSystem, StringComparison.Ordinal);
}
