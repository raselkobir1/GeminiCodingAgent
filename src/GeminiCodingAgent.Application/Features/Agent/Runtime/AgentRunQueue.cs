using System.Collections.Concurrent;
using System.Threading.Channels;

namespace GeminiCodingAgent.Application.Features.Agent.Runtime;

/// <summary>Runs waiting for the worker. The database is the source of truth; this only wakes the worker.</summary>
public sealed class AgentRunQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();

    public ChannelReader<Guid> Reader => _channel.Reader;

    public void Enqueue(Guid runId) => _channel.Writer.TryWrite(runId);
}

/// <summary>Runs being processed right now, so a user can cancel one mid-work.</summary>
public sealed class AgentRunRegistry
{
    private readonly ConcurrentDictionary<Guid, Entry> _running = new();

    public CancellationTokenSource Register(Guid runId, CancellationToken stopping)
    {
        var entry = new Entry(CancellationTokenSource.CreateLinkedTokenSource(stopping));
        if (!_running.TryAdd(runId, entry))
        {
            entry.Source.Dispose();
            throw new InvalidOperationException("The run is already being processed.");
        }

        return entry.Source;
    }

    public void Unregister(Guid runId)
    {
        if (_running.TryRemove(runId, out var entry))
        {
            entry.Source.Dispose();
        }
    }

    public bool IsRunning(Guid runId) => _running.ContainsKey(runId);

    /// <summary>Asks a running run to stop. Returns false if it is not being processed here.</summary>
    public bool RequestCancel(Guid runId)
    {
        if (!_running.TryGetValue(runId, out var entry))
        {
            return false;
        }

        entry.CancelRequested = true;
        try
        {
            entry.Source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        return true;
    }

    public bool WasCancelRequested(Guid runId) => _running.TryGetValue(runId, out var entry) && entry.CancelRequested;

    private sealed class Entry(CancellationTokenSource source)
    {
        public CancellationTokenSource Source { get; } = source;

        public volatile bool CancelRequested;
    }
}
