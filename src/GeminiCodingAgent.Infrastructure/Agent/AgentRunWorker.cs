using System.Collections.Concurrent;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Agent.Runtime;
using GeminiCodingAgent.Application.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Infrastructure.Agent;

/// <summary>
/// Works on queued agent runs in the background (spec §9.3). On start it re-queues runs that were
/// interrupted by a restart; every 30 seconds it expires approvals that waited too long.
/// </summary>
internal sealed partial class AgentRunWorker(
    IServiceScopeFactory scopes,
    AgentRunQueue queue,
    AgentRunRegistry registry,
    IOptions<AgentOptions> options,
    ILogger<AgentRunWorker> logger) : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<Task, byte> _inFlight = new();

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await Task.WhenAll(_inFlight.Keys).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverAsync(stoppingToken);
        var sweeper = SweepAsync(stoppingToken);

        using var slots = new SemaphoreSlim(Math.Max(1, options.Value.MaxConcurrentRuns));
        try
        {
            await foreach (var runId in queue.Reader.ReadAllAsync(stoppingToken))
            {
                await slots.WaitAsync(stoppingToken);
                var work = Task.Run(async () =>
                {
                    try
                    {
                        await ProcessAsync(runId, stoppingToken);
                    }
                    finally
                    {
                        slots.Release();
                    }
                }, CancellationToken.None);
                _inFlight[work] = 0;
                _ = work.ContinueWith(t => _inFlight.TryRemove(t, out _), TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }

        await sweeper.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task ProcessAsync(Guid runId, CancellationToken stoppingToken)
    {
        CancellationTokenSource source;
        try
        {
            source = registry.Register(runId, stoppingToken);
        }
        catch (InvalidOperationException)
        {
            // Still finishing its previous step (for example right after an approval): try again shortly.
            _ = Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken)
                .ContinueWith(_ => queue.Enqueue(runId), TaskContinuationOptions.OnlyOnRanToCompletion);
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AgentRunProcessor>().ProcessAsync(runId, source.Token);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down: the run is picked up again on the next start.
        }
        catch (Exception ex)
        {
            LogProcessingFailed(logger, runId, ex);
        }
        finally
        {
            registry.Unregister(runId);
        }
    }

    private async Task RecoverAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var ids = await scope.ServiceProvider.GetRequiredService<AgentMaintenance>().RecoverAsync(ct);
            foreach (var id in ids)
            {
                queue.Enqueue(id);
            }

            if (ids.Count > 0)
            {
                LogRecovered(logger, ids.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRecoveryFailed(logger, ex);
        }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(SweepInterval);
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AgentMaintenance>().ExpireApprovalsAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSweepFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Processing agent run {RunId} failed")]
    private static partial void LogProcessingFailed(ILogger logger, Guid runId, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Re-queued {Count} agent run(s) after start-up")]
    private static partial void LogRecovered(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Recovering agent runs failed")]
    private static partial void LogRecoveryFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Expiring approvals failed")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}
