namespace GeminiCodingAgent.Application.Options;

/// <summary>Agent limits (spec §9.5). A run that reaches a limit stops with a clear reason.</summary>
public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    /// <summary>Maximum model calls per run.</summary>
    public int MaxToolIterations { get; set; } = 25;

    /// <summary>Maximum working time per run; time spent waiting for approval does not count.</summary>
    public int MaxActiveMinutes { get; set; } = 30;

    /// <summary>A build, test or npm command is stopped (with its whole process tree) after this long.</summary>
    public int CommandTimeoutMinutes { get; set; } = 5;

    public long MaxInputTokensPerRun { get; set; } = 1_000_000;

    /// <summary>Stop when the estimated cost reaches this. Null: no cost limit.</summary>
    public decimal? MaxCostPerRunUsd { get; set; } = 1.00m;

    /// <summary>Tool output longer than this (in characters) is shortened to its head and tail before it goes to the model.</summary>
    public int ToolResultMaxChars { get; set; } = 20_000;

    public int ApprovalExpiryMinutes { get; set; } = 30;

    /// <summary>How many runs (in different workspaces) may work at the same time.</summary>
    public int MaxConcurrentRuns { get; set; } = 2;
}
