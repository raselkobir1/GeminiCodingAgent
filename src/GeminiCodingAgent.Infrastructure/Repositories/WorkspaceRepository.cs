using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GeminiCodingAgent.Infrastructure.Repositories;

internal sealed class WorkspaceRepository(AppDbContext db) : IWorkspaceRepository
{
    public Task<Workspace?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken) =>
        db.Workspaces.FirstOrDefaultAsync(w => w.Id == id && w.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<Workspace>> ListForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Workspaces.AsNoTracking().Where(w => w.UserId == userId).OrderBy(w => w.Name).ToListAsync(cancellationToken);

    public void Add(Workspace workspace) => db.Workspaces.Add(workspace);

    public void Remove(Workspace workspace) => db.Workspaces.Remove(workspace);
}
