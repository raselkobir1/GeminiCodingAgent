using GeminiCodingAgent.Application.Features.Auth;
using GeminiCodingAgent.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GeminiCodingAgent.WebAPI.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(AuthManager auth) : ControllerBase
{
    /// <summary>True until the single local user has been created.</summary>
    [AllowAnonymous]
    [HttpGet("setup-status")]
    public Task<SetupStatusDto> GetSetupStatus(CancellationToken ct) => auth.GetSetupStatusAsync(ct);

    /// <summary>Creates the local user. Only works once.</summary>
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    [HttpPost("setup")]
    public Task<LoginResponse> Setup(CredentialsRequest request, CancellationToken ct) => auth.SetupAsync(request, ct);

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    [HttpPost("login")]
    public Task<LoginResponse> Login(CredentialsRequest request, CancellationToken ct) => auth.LoginAsync(request, ct);

    [HttpGet("me")]
    public Task<UserDto> Me(CancellationToken ct) => auth.GetCurrentUserAsync(User.GetUserId(), ct);

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(User.GetUserId(), request, ct);
        return NoContent();
    }
}
