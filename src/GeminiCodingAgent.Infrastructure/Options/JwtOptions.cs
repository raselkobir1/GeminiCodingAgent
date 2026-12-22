namespace GeminiCodingAgent.Infrastructure.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Auth:Jwt";

    public string Issuer { get; set; } = "gemini-coding-agent";

    public string Audience { get; set; } = "gemini-coding-agent";

    public int TokenLifetimeHours { get; set; } = 8;

    /// <summary>
    /// Optional, at least 32 bytes when set (User Secrets or environment variable only).
    /// When empty, a random key is created once and kept in the data folder.
    /// </summary>
    public string SigningKey { get; set; } = string.Empty;
}
