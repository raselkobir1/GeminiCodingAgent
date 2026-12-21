using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.Application.Interfaces.Security;

public interface IPasswordService
{
    string Hash(User user, string password);

    bool Verify(User user, string password);
}

public sealed record AccessToken(string Token, DateTime ExpiresAt);

public interface ITokenService
{
    AccessToken CreateToken(User user);
}
