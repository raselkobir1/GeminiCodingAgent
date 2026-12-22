using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GeminiCodingAgent.Infrastructure.Persistence;

internal sealed class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Someone else changed the same row first (for example a double-clicked approval).
            throw new ConflictException("The item was changed by another request. Reload and try again.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("This conflicts with an existing item.", ex);
        }
    }
}
