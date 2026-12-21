using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

[ApiController]
[Route("api/health")]
[AllowAnonymous]
public sealed class HealthController(AppDbContext db) : ControllerBase
{
    public sealed record HealthDto(string Status, string Database);

    [HttpGet]
    public async Task<ActionResult<HealthDto>> Get(CancellationToken ct)
    {
        var databaseOk = await db.Database.CanConnectAsync(ct);
        var health = new HealthDto(databaseOk ? "healthy" : "degraded", databaseOk ? "ok" : "unavailable");
        return databaseOk ? Ok(health) : StatusCode(StatusCodes.Status503ServiceUnavailable, health);
    }
}
