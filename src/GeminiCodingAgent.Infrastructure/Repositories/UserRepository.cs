using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GeminiCodingAgent.Infrastructure.Repositories;

internal sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<bool> AnyAsync(CancellationToken cancellationToken) => db.Users.AnyAsync(cancellationToken);

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<User?> GetByUsernameAsync(string normalizedUsername, CancellationToken cancellationToken) =>
        db.Users.FirstOrDefaultAsync(u => u.Username == normalizedUsername, cancellationToken);

    public void Add(User user) => db.Users.Add(user);
}
