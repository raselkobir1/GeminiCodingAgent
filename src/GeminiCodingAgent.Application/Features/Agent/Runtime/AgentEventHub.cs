using System.Collections.Concurrent;
using System.Threading.Channels;

namespace GeminiCodingAgent.Application.Features.Agent.Runtime;

public abstract record AgentLiveEvent(Guid RunId);

/// <summary>A step that was just saved. Its sequence number is the SSE event ID.</summary>
public sealed record AgentStepEvent(Guid RunId, AgentStepDto Step) : AgentLiveEvent(RunId);

/// <summary>Model text as it streams. Not saved; the finished model turn arrives as a step.</summary>
public sealed record AgentTextDeltaEvent(Guid RunId, string Text) : AgentLiveEvent(RunId);

/// <summary>
/// Fan-out of live run events to SSE subscribers in this process. Missed events are replayed from the
/// saved steps, so a slow or disconnected subscriber loses nothing that matters.
/// </summary>
public sealed class AgentEventHub
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Channel<AgentLiveEvent>>> _subscribers = new();

    public AgentSubscription Subscribe(Guid runId)
    {
        var channel = Channel.CreateBounded<AgentLiveEvent>(new BoundedChannelOptions(10_000)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        var id = Guid.NewGuid();
        _subscribers.GetOrAdd(runId, _ => new())[id] = channel;
        return new AgentSubscription(channel.Reader, () =>
        {
            if (_subscribers.TryGetValue(runId, out var list))
            {
                list.TryRemove(id, out _);
                channel.Writer.TryComplete();
            }
        });
    }

    public void Publish(AgentLiveEvent liveEvent)
    {
        if (_subscribers.TryGetValue(liveEvent.RunId, out var list))
        {
            foreach (var channel in list.Values)
            {
                channel.Writer.TryWrite(liveEvent);
            }
        }
    }
}

public sealed class AgentSubscription(ChannelReader<AgentLiveEvent> reader, Action unsubscribe) : IDisposable
{
    public ChannelReader<AgentLiveEvent> Reader { get; } = reader;

    public void Dispose() => unsubscribe();
}
