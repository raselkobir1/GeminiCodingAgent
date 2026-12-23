using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Knowledge;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GeminiCodingAgent.Infrastructure.Knowledge;

/// <summary>Runs project-memory jobs one at a time: workspace indexing and conversation summaries.</summary>
internal sealed partial class KnowledgeWorker(
    IServiceScopeFactory scopes,
    KnowledgeQueue queue,
    IndexJobTracker tracker,
    TimeProvider time,
    ILogger<KnowledgeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
            {
                switch (job)
                {
                    case IndexWorkspaceJob index:
                        await IndexAsync(index, stoppingToken);
                        break;
                    case SummarizeConversationJob summary:
                        queue.Taken(summary);
                        await SummarizeAsync(summary, stoppingToken);
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    private async Task IndexAsync(IndexWorkspaceJob job, CancellationToken stoppingToken)
    {
        var progress = tracker.Start(job.WorkspaceId, time.GetUtcNow().UtcDateTime);
        string? error = null;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ProjectIndexer>().IndexAsync(job.UserId, job.WorkspaceId, progress, stoppingToken);
            LogIndexed(logger, job.WorkspaceId, progress.FilesIndexed, progress.FilesRemoved, progress.ChunksEmbedded);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            error = "Indexing stopped because the server shut down. Start it again to continue.";
            throw;
        }
        catch (NotFoundException)
        {
            tracker.Forget(job.WorkspaceId);
            return;
        }
        catch (Exception ex)
        {
            LogIndexFailed(logger, job.WorkspaceId, ex);
            error = ex is AIProviderException or InvalidOperationException ? ex.Message : "Indexing failed. See the server log for details.";
        }
        finally
        {
            tracker.Finish(job.WorkspaceId, time.GetUtcNow().UtcDateTime, error);
        }
    }

    private async Task SummarizeAsync(SummarizeConversationJob job, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ConversationMemory>().SummarizeAsync(job.UserId, job.ConversationId, force: false, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A summary is optional: the conversation still works without it.
            LogSummaryFailed(logger, job.ConversationId, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Indexed workspace {WorkspaceId}: {Files} file(s) updated, {Removed} removed, {Chunks} chunk(s) embedded")]
    private static partial void LogIndexed(ILogger logger, Guid workspaceId, int files, int removed, int chunks);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Indexing workspace {WorkspaceId} failed")]
    private static partial void LogIndexFailed(ILogger logger, Guid workspaceId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Summarizing conversation {ConversationId} failed")]
    private static partial void LogSummaryFailed(ILogger logger, Guid conversationId, Exception exception);
}
