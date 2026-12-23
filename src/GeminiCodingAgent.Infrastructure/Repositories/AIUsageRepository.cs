using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GeminiCodingAgent.Infrastructure.Repositories;

internal sealed class AIUsageRepository(AppDbContext db) : IAIUsageRepository
{
    public void Add(AIUsageRecord record) => db.AIUsageRecords.Add(record);

    public async Task<IReadOnlyList<UsageRow>> GetDailyAsync(Guid userId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken)
    {
        var rows = await db.AIUsageRecords.AsNoTracking()
            .Where(r => r.UserId == userId && r.CreatedAt >= fromUtc && r.CreatedAt < toUtc)
            .GroupBy(r => new { Day = r.CreatedAt.Date, r.Model, r.Operation })
            .Select(g => new
            {
                g.Key.Day,
                g.Key.Model,
                g.Key.Operation,
                Calls = g.Count(),
                Input = g.Sum(r => (long)r.InputTokens),
                Output = g.Sum(r => (long)r.OutputTokens),
                Thinking = g.Sum(r => (long)r.ThinkingTokens),
                Cost = g.Sum(r => r.EstimatedCostUsd),
                Priced = g.Count(r => r.EstimatedCostUsd != null),
            })
            .ToListAsync(cancellationToken);

        return [.. rows
            .OrderBy(r => r.Day)
            .Select(r => new UsageRow(
                DateOnly.FromDateTime(r.Day), r.Model, r.Operation, r.Calls, r.Input, r.Output, r.Thinking, r.Priced > 0 ? r.Cost : null))];
    }
}
