namespace GeminiCodingAgent.Infrastructure.Options;

public sealed class GeminiOptions
{
    public const string SectionName = "Gemini";

    /// <summary>Set with User Secrets or the Gemini__ApiKey environment variable. Never in appsettings files.</summary>
    public string ApiKey { get; set; } = string.Empty;

    public Uri BaseUrl { get; set; } = new("https://generativelanguage.googleapis.com/v1beta/");
}
