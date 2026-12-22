using System.Text.RegularExpressions;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Interfaces.Security;
using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.Application.Features.Auth;

/// <summary>
/// Single local user. The first run shows a setup screen that creates the user;
/// after that, setup is closed and only login works.
/// </summary>
public sealed partial class AuthManager(
    IUserRepository users,
    IPasswordService passwords,
    ITokenService tokens,
    IUnitOfWork unitOfWork,
    TimeProvider time)
{
    public const int MinPasswordLength = 12;
    public const int MaxPasswordLength = 256;

    // One process serves one user, so a process-wide lock is enough to make setup race-free.
    private static readonly SemaphoreSlim SetupLock = new(1, 1);

    // Used when the username does not exist, so a failed login takes as long as a wrong password.
    private static readonly User TimingDummy = new("timing-dummy", DateTime.UnixEpoch);

    public async Task<SetupStatusDto> GetSetupStatusAsync(CancellationToken ct) =>
        new(!await users.AnyAsync(ct));

    public async Task<LoginResponse> SetupAsync(CredentialsRequest request, CancellationToken ct)
    {
        var username = ValidateUsername(request.Username);
        ValidateNewPassword(request.Password, nameof(request.Password));

        await SetupLock.WaitAsync(ct);
        try
        {
            if (await users.AnyAsync(ct))
            {
                throw new ConflictException("Setup has already been completed. Log in instead.");
            }

            var now = time.GetUtcNow().UtcDateTime;
            var user = new User(username, now);
            user.SetPasswordHash(passwords.Hash(user, request.Password), now);
            users.Add(user);
            await unitOfWork.SaveChangesAsync(ct);
            return CreateLoginResponse(user);
        }
        finally
        {
            SetupLock.Release();
        }
    }

    public async Task<LoginResponse> LoginAsync(CredentialsRequest request, CancellationToken ct)
    {
        var username = NormalizeUsername(request.Username);
        var password = request.Password ?? string.Empty;
        if (username.Length == 0 || password.Length == 0 || password.Length > MaxPasswordLength)
        {
            throw new AuthenticationFailedException();
        }

        var user = await users.GetByUsernameAsync(username, ct);
        if (user is null)
        {
            passwords.Verify(TimingDummy, password);
            throw new AuthenticationFailedException();
        }

        if (!passwords.Verify(user, password))
        {
            throw new AuthenticationFailedException();
        }

        return CreateLoginResponse(user);
    }

    public async Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new NotFoundException("User");
        if (!passwords.Verify(user, request.CurrentPassword ?? string.Empty))
        {
            throw RequestValidationException.For(nameof(request.CurrentPassword), "The current password is wrong.");
        }

        ValidateNewPassword(request.NewPassword, nameof(request.NewPassword));
        user.SetPasswordHash(passwords.Hash(user, request.NewPassword), time.GetUtcNow().UtcDateTime);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<UserDto> GetCurrentUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new NotFoundException("User");
        return new UserDto(user.Id, user.Username);
    }

    internal static string NormalizeUsername(string? username) =>
        (username ?? string.Empty).Trim().ToLowerInvariant();

    private static string ValidateUsername(string? username)
    {
        var normalized = NormalizeUsername(username);
        if (!UsernamePattern().IsMatch(normalized))
        {
            throw RequestValidationException.For(
                "Username", "Use 3-50 characters: letters, digits, '.', '_' or '-'.");
        }

        return normalized;
    }

    private static void ValidateNewPassword(string? password, string field)
    {
        if (password is null || password.Length < MinPasswordLength || password.Length > MaxPasswordLength)
        {
            throw RequestValidationException.For(
                field, $"The password must be {MinPasswordLength}-{MaxPasswordLength} characters long.");
        }
    }

    private LoginResponse CreateLoginResponse(User user)
    {
        var token = tokens.CreateToken(user);
        return new LoginResponse(token.Token, token.ExpiresAt, new UserDto(user.Id, user.Username));
    }

    [GeneratedRegex("^[a-z0-9._-]{3,50}$")]
    private static partial Regex UsernamePattern();
}
