namespace GeminiCodingAgent.Application.Interfaces.AI;

public enum AIRole
{
    User,
    Model,
}

/// <summary>A file sent with a user turn: text files as <see cref="Text"/>, images and PDFs as <see cref="Data"/>.</summary>
public sealed record AIAttachment(string FileName, string MimeType, string? Text, byte[]? Data);

/// <summary>
/// One provider-neutral conversation turn. <see cref="ProviderPayload"/> is the provider's raw turn,
/// sent back unchanged when present (needed for thought signatures).
/// </summary>
public sealed record AIMessage(AIRole Role, string Text, string? ProviderPayload = null)
{
    public IReadOnlyList<AIAttachment> Attachments { get; init; } = [];

    /// <summary>Results of the model's function calls (user turn only).</summary>
    public IReadOnlyList<AIFunctionResponse> FunctionResponses { get; init; } = [];
}

/// <summary>A function the model may call. <see cref="ParametersSchema"/> is a JSON schema (object) as a string.</summary>
public sealed record AIToolDeclaration(string Name, string Description, string ParametersSchema);

/// <summary>A function call requested by the model. <see cref="Id"/> is the provider's call ID, if it sends one.</summary>
public sealed record AIFunctionCall(string? Id, string Name, string ArgumentsJson);

/// <summary>The result of one function call, sent back to the model.</summary>
public sealed record AIFunctionResponse(string? Id, string Name, string Output, bool IsError);

public sealed record AIRequest(
    string Model,
    string? SystemInstruction,
    IReadOnlyList<AIMessage> Messages,
    int? MaxOutputTokens = null)
{
    public IReadOnlyList<AIToolDeclaration> Tools { get; init; } = [];
}

public sealed record AIUsage(int InputTokens, int OutputTokens, int ThinkingTokens, int CachedTokens, int TotalTokens);

public sealed record AIResponse(string Text, string? ProviderPayload, string? FinishReason, AIUsage? Usage, string Model)
{
    public IReadOnlyList<AIFunctionCall> FunctionCalls { get; init; } = [];
}

public abstract record AIStreamChunk;

public sealed record AITextDelta(string Text) : AIStreamChunk;

/// <summary>The last chunk of a stream: the full text, the raw provider turn, and usage.</summary>
public sealed record AIStreamCompleted(AIResponse Response) : AIStreamChunk;
