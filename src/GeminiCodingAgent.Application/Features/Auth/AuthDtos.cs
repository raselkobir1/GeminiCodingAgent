namespace GeminiCodingAgent.Application.Features.Auth;

public sealed record SetupStatusDto(bool SetupRequired);

public sealed record CredentialsRequest(string Username, string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record LoginResponse(string AccessToken, DateTime ExpiresAt, UserDto User);

public sealed record UserDto(Guid Id, string Username);
