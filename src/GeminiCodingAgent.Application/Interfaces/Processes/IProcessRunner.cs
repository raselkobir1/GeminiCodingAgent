namespace GeminiCodingAgent.Application.Interfaces.Processes;

/// <summary>
/// A program to run. Arguments are passed one by one (never through a shell), so nothing in them is
/// interpreted as a command.
/// </summary>
public sealed record ProcessSpec(string Executable, IReadOnlyList<string> Arguments, string WorkingDirectory)
{
    /// <summary>Extra environment variables (added after secret-looking variables are removed).</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
}

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError, bool OutputTruncated, bool TimedOut, long DurationMs);

public interface IProcessRunner
{
    /// <summary>
    /// Runs the program and captures its output. On timeout or cancellation the whole process tree is killed.
    /// Throws <see cref="ProcessStartException"/> when the program cannot be started (for example not installed).
    /// </summary>
    Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken);
}

public sealed class ProcessStartException(string message, Exception? inner = null) : Exception(message, inner);
