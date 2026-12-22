using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using GeminiCodingAgent.Application.Interfaces.Processes;

namespace GeminiCodingAgent.Infrastructure.Processes;

/// <summary>
/// Runs programs without a shell (spec §6.4.2): arguments one by one, secret-looking environment
/// variables removed, output capped, and the whole process tree killed on timeout or cancellation.
/// </summary>
internal sealed class ProcessRunner : IProcessRunner
{
    public const int MaxOutputChars = 1_048_576;

    private static readonly string[] SecretMarkers = ["KEY", "SECRET", "TOKEN", "PASSWORD", "PASSWD", "CREDENTIAL", "CONNECTIONSTRING"];

    public async Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(spec.Executable)
        {
            WorkingDirectory = spec.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in spec.Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        ScrubEnvironment(info.Environment);
        foreach (var (name, value) in spec.Environment)
        {
            info.Environment[name] = value;
        }

        using var process = new Process { StartInfo = info };
        var stdout = new CappedBuffer(MaxOutputChars);
        var stderr = new CappedBuffer(MaxOutputChars);
        process.OutputDataReceived += (_, e) => stdout.AppendLine(e.Data);
        process.ErrorDataReceived += (_, e) => stderr.AppendLine(e.Data);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new ProcessStartException($"'{spec.Executable}' could not be started.", ex);
        }

        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(spec.Timeout);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            KillTree(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            timedOut = true;
        }

        // Let the output readers drain.
        await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        return new ProcessResult(
            timedOut ? -1 : process.ExitCode,
            stdout.ToString(),
            stderr.ToString(),
            stdout.Truncated || stderr.Truncated,
            timedOut,
            stopwatch.ElapsedMilliseconds);
    }

    /// <summary>Removes variables whose name looks like a secret (API keys, tokens, passwords).</summary>
    internal static void ScrubEnvironment(IDictionary<string, string?> environment)
    {
        foreach (var name in environment.Keys.ToList())
        {
            var upper = name.ToUpperInvariant().Replace("_", string.Empty, StringComparison.Ordinal);
            if (SecretMarkers.Any(m => upper.Contains(m, StringComparison.Ordinal)) || upper.StartsWith("GEMINI", StringComparison.Ordinal))
            {
                environment.Remove(name);
            }
        }
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already exited.
        }
    }

    private sealed class CappedBuffer(int maxChars)
    {
        private readonly StringBuilder _text = new();
        private readonly Lock _lock = new();

        public bool Truncated { get; private set; }

        public void AppendLine(string? line)
        {
            if (line is null)
            {
                return;
            }

            lock (_lock)
            {
                if (_text.Length + line.Length + 1 > maxChars)
                {
                    Truncated = true;
                    return;
                }

                _text.Append(line).Append('\n');
            }
        }

        public override string ToString()
        {
            lock (_lock)
            {
                return _text.ToString();
            }
        }
    }
}
