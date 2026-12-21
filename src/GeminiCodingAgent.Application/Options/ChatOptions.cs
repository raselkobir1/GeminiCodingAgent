namespace GeminiCodingAgent.Application.Options;

public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    /// <summary>Longest user message accepted, in characters.</summary>
    public int MaxMessageChars { get; set; } = 100_000;

    /// <summary>Most messages loaded from history for one request.</summary>
    public int MaxHistoryMessages { get; set; } = 200;

    /// <summary>Character budget for history sent to the model (roughly 4 characters per token).</summary>
    public int MaxHistoryChars { get; set; } = 400_000;

    public string SystemInstruction { get; set; } =
        "You are a professional software engineering assistant. Answer clearly and accurately. " +
        "Use Markdown, and put code in fenced code blocks with a language tag. " +
        "If you are not sure about something, say so instead of guessing.";
}
