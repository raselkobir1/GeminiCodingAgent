using GeminiCodingAgent.Application.Features.Usage;
using GeminiCodingAgent.WebAPI.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

/// <summary>Token usage and estimated cost (Phase 7 dashboard).</summary>
[ApiController]
[Route("api/usage")]
public sealed class UsageController(UsageManager usage) : ControllerBase
{
    /// <summary>Default: the last 30 days (UTC). Dates as yyyy-MM-dd, both inclusive.</summary>
    [HttpGet]
    public Task<UsageSummaryDto> Get([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        usage.GetSummaryAsync(User.GetUserId(), from, to, ct);
}
