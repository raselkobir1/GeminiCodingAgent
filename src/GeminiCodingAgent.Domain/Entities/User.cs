using GeminiCodingAgent.Domain.Common;

namespace GeminiCodingAgent.Domain.Entities;

public sealed class User : Entity
{
    private User()
    {
    }

    public User(string username, DateTime createdAtUtc)
    {
        Username = username;
        CreatedAt = createdAtUtc;
        UpdatedAt = createdAtUtc;
    }

    public string Username { get; private set; } = string.Empty;

    public string PasswordHash { get; private set; } = string.Empty;

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public void SetPasswordHash(string passwordHash, DateTime nowUtc)
    {
        PasswordHash = passwordHash;
        UpdatedAt = nowUtc;
    }
}
