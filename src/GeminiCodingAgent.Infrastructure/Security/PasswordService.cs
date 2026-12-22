using GeminiCodingAgent.Application.Interfaces.Security;
using GeminiCodingAgent.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace GeminiCodingAgent.Infrastructure.Security;

/// <summary>PBKDF2 hashing from ASP.NET Core Identity.</summary>
internal sealed class PasswordService : IPasswordService
{
    private readonly PasswordHasher<User> _hasher = new();

    public string Hash(User user, string password) => _hasher.HashPassword(user, password);

    public bool Verify(User user, string password)
    {
        if (string.IsNullOrEmpty(user.PasswordHash))
        {
            // Still do the work so timing does not reveal anything.
            _hasher.HashPassword(user, password);
            return false;
        }

        return _hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;
    }
}
