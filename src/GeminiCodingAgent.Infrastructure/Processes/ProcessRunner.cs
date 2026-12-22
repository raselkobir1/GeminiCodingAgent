using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using GeminiCodingAgent.Application.Interfaces.Processes;

namespace GeminiCodingAgent.Infrastructure.Processes;

/// <summary>
/// Runs programs without a shell (spec §6.4.2): arguments one by one, secret-looking environment
/// variables removed, output capped, and the whole process tree killed on timeout or cancellation.
/// </summary>
internal sealed partial class ProcessRunner : IProcessRunner
{
    public const int MaxOutputChars = 1_048_576;

    private static readonly string[] SecretMarkers = ["KEY", "SECRET", "TOKEN", "PASSWORD", "PASSWD", "CREDENTIAL", "CONNECTIONSTRING"];

    public async Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
    {
        var executable = ResolveExecutable(spec.Executable, Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsWindows(), File.Exists)
            ?? throw new ProcessStartException($"'{spec.Executable}' was not found on the PATH.");
        if (IsBatchFile(executable) && spec.Arguments.FirstOrDefault(a => !SafeBatchArgument().IsMatch(a)) is { } unsafeArgument)
        {
            // cmd.exe re-parses the arguments of .cmd/.bat files, so only plain values are allowed there.
            throw new ArgumentException($"The argument '{unsafeArgument}' cannot be passed safely to '{executable}'.", nameof(spec));
        }

        var info = new ProcessStartInfo(executable)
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

    /// <summary>
    /// Finds the program to start. On Windows a name without extension is looked up on PATH as .exe, then
    /// .cmd and .bat (for example npm → npm.cmd), because starting a process without a shell only finds .exe
    /// files. Elsewhere the name is used as is and the operating system searches PATH. Returns null when not found.
    /// </summary>
    internal static string? ResolveExecutable(string name, string? path, bool windows, Func<string, bool> fileExists)
    {
        if (!windows || Path.IsPathRooted(name) || Path.HasExtension(name))
        {
            return name;
        }

        foreach (var folder in (path ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var extension in (string[])[".exe", ".cmd", ".bat"])
            {
                var candidate = Path.Combine(folder.Trim('"'), name + extension);
                if (fileExists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static bool IsBatchFile(string executable) =>
        executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9_.=/:\-]+$")]
    private static partial System.Text.RegularExpressions.Regex SafeBatchArgument();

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
