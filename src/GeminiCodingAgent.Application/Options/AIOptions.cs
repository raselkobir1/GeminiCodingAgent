namespace GeminiCodingAgent.Application.Options;

public sealed class AIOptions
{
    public const string SectionName = "AI";

    /// <summary>"Gemini" or "Fake" (offline, for tests and development without a key).</summary>
    public string Provider { get; set; } = "Gemini";

    public ModelOptions Models { get; set; } = new();

    public int MaxResponseTokens { get; set; } = 8192;

    public int RequestTimeoutSeconds { get; set; } = 120;

    /// <summary>Price per model ID, used for cost estimates. Models without a price get a null cost.</summary>
    public Dictionary<string, ModelPrice> Pricing { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public decimal? EstimateCost(string model, int inputTokens, int outputTokens, int thinkingTokens)
    {
        if (!Pricing.TryGetValue(model, out var price))
        {
            return null;
        }

        const decimal perMillion = 1_000_000m;
        return (inputTokens * price.InputPerMillionUsd / perMillion)
            + ((outputTokens + thinkingTokens) * price.OutputPerMillionUsd / perMillion);
    }
}

public sealed class ModelOptions
{
    public string Default { get; set; } = "gemini-helium";

    public string Deep { get; set; } = "gemini-4-carbon";

    public string Fast { get; set; } = "gemini-3.5-flash-lite";

    public string Embedding { get; set; } = "gemini-embedding-2";
}

public sealed class ModelPrice
{
    public decimal InputPerMillionUsd { get; set; }

    public decimal OutputPerMillionUsd { get; set; }
}
