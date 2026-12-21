using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Persistence;

namespace GeminiCodingAgent.Infrastructure.Repositories;

internal sealed class AIUsageRepository(AppDbContext db) : IAIUsageRepository
{
    public void Add(AIUsageRecord record) => db.AIUsageRecords.Add(record);
}
