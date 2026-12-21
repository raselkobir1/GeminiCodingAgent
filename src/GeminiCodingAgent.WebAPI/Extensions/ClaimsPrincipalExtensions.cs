using System.Security.Claims;

namespace GeminiCodingAgent.WebAPI.Extensions;

internal static class ClaimsPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub"), out var id)
            ? id
            : throw new InvalidOperationException("The access token has no valid 'sub' claim.");
}
