using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

namespace GeminiCodingAgent.WebAPI.Streaming;

/// <summary>
/// Writes Server-Sent Events. Sends a heartbeat comment while idle so proxies keep the connection open.
/// Write failures after the client disconnects are ignored: the caller keeps going and saves its work.
/// </summary>
internal sealed class SseWriter : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpResponse _response;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _heartbeat;
    private long _nextId;

    private SseWriter(HttpResponse response, TimeSpan heartbeatInterval)
    {
        _response = response;
        _heartbeat = RunHeartbeatAsync(heartbeatInterval);
    }

    public bool ClientDisconnected { get; private set; }

    public static SseWriter Start(HttpResponse response, TimeSpan? heartbeatInterval = null)
    {
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/event-stream; charset=utf-8";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
        response.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        return new SseWriter(response, heartbeatInterval ?? TimeSpan.FromSeconds(15));
    }

    public Task WriteEventAsync(string eventName, object data)
    {
        var id = Interlocked.Increment(ref _nextId);
        return WriteEventAsync(eventName, data, id);
    }

    /// <summary>Writes an event with a caller-chosen ID (for replay with Last-Event-ID), or no ID when null.</summary>
    public Task WriteEventAsync(string eventName, object data, long? id)
    {
        var payload = JsonSerializer.Serialize(data, data.GetType(), Json);
        var idLine = id is null ? string.Empty : $"id: {id}\n";
        return WriteRawAsync($"{idLine}event: {eventName}\ndata: {payload}\n\n");
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try
        {
            await _heartbeat;
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }

        _stop.Dispose();
        _lock.Dispose();
    }

    private async Task WriteRawAsync(string text)
    {
        if (ClientDisconnected)
        {
            return;
        }

        await _lock.WaitAsync();
        try
        {
            await _response.Body.WriteAsync(Encoding.UTF8.GetBytes(text));
            await _response.Body.FlushAsync();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException
            or InvalidOperationException)
        {
            ClientDisconnected = true;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task RunHeartbeatAsync(TimeSpan interval)
    {
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(_stop.Token))
        {
            await WriteRawAsync(": ping\n\n");
        }
    }
}
