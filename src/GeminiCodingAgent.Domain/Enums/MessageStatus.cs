namespace GeminiCodingAgent.Domain.Enums;

public enum MessageStatus
{
    /// <summary>The message is complete.</summary>
    Completed,

    /// <summary>The response stopped early (client disconnected or cancelled); the content is partial.</summary>
    Interrupted,

    /// <summary>The AI provider returned an error; the content is partial or empty.</summary>
    Failed,
}
