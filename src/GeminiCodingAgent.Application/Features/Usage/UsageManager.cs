using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.Persistence;

namespace GeminiCodingAgent.Application.Features.Usage;

public sealed record UsageTotalsDto(int Calls, long InputTokens, long OutputTokens, long ThinkingTokens, decimal? CostUsd);

public sealed record UsageDayDto(DateOnly Day, int Calls, long InputTokens, long OutputTokens, long ThinkingTokens, decimal? CostUsd);

/// <summary>One group (a model or an operation such as chat, agent, embedding, summary).</summary>
public sealed record UsageGroupDto(string Name, int Calls, long InputTokens, long OutputTokens, long ThinkingTokens, decimal? CostUsd);

/// <summary>
/// Usage between <paramref name="From"/> and <paramref name="To"/> (both inclusive, UTC days). Every day of the range
/// is listed, also days without usage. Costs are estimates from the configured price table; null when no price is set.
/// </summary>
public sealed record UsageSummaryDto(
    DateOnly From,
    DateOnly To,
    UsageTotalsDto Totals,
    IReadOnlyList<UsageDayDto> Days,
    IReadOnlyList<UsageGroupDto> Models,
    IReadOnlyList<UsageGroupDto> Operations);

/// <summary>The usage and cost dashboard (Phase 7), from the AIUsageRecords written for every AI call.</summary>
public sealed class UsageManager(IAIUsageRepository usage, TimeProvider time)
{
    public const int MaxDays = 366;

    public async Task<UsageSummaryDto> GetSummaryAsync(Guid userId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var end = to ?? today;
        var start = from ?? end.AddDays(-29);
        if (start > end)
        {
            throw RequestValidationException.For("from", "'from' must not be after 'to'.");
        }

        if (end.DayNumber - start.DayNumber + 1 > MaxDays)
        {
            throw RequestValidationException.For("from", $"Choose at most {MaxDays} days.");
        }

        var rows = await usage.GetDailyAsync(
            userId,
            start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            end.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            ct);

        var byDay = rows.GroupBy(r => r.Day).ToDictionary(g => g.Key, g => Sum(g));
        var days = new List<UsageDayDto>();
        for (var day = start; day <= end; day = day.AddDays(1))
        {
            var t = byDay.GetValueOrDefault(day) ?? new UsageTotalsDto(0, 0, 0, 0, null);
            days.Add(new UsageDayDto(day, t.Calls, t.InputTokens, t.OutputTokens, t.ThinkingTokens, t.CostUsd));
        }

        return new UsageSummaryDto(
            start,
            end,
            Sum(rows),
            days,
            Groups(rows, r => r.Model),
            Groups(rows, r => r.Operation));
    }

    private static List<UsageGroupDto> Groups(IReadOnlyList<UsageRow> rows, Func<UsageRow, string> key) =>
    [
        .. rows.GroupBy(key)
            .Select(g => (g.Key, Totals: Sum(g)))
            .OrderByDescending(g => g.Totals.CostUsd ?? 0)
            .ThenByDescending(g => g.Totals.InputTokens + g.Totals.OutputTokens)
            .Select(g => new UsageGroupDto(g.Key, g.Totals.Calls, g.Totals.InputTokens, g.Totals.OutputTokens, g.Totals.ThinkingTokens, g.Totals.CostUsd)),
    ];

    private static UsageTotalsDto Sum(IEnumerable<UsageRow> rows)
    {
        var list = rows as IReadOnlyCollection<UsageRow> ?? [.. rows];
        var priced = list.Where(r => r.CostUsd is not null).ToList();
        return new UsageTotalsDto(
            list.Sum(r => r.Calls),
            list.Sum(r => r.InputTokens),
            list.Sum(r => r.OutputTokens),
            list.Sum(r => r.ThinkingTokens),
            priced.Count == 0 ? null : priced.Sum(r => r.CostUsd!.Value));
    }
}
