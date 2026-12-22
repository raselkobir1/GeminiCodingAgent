using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.WebAPI.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

[ApiController]
[Route("api/approvals")]
public sealed class ApprovalsController(ApprovalManager approvals) : ControllerBase
{
    [HttpGet("pending")]
    public Task<IReadOnlyList<PendingApprovalDto>> Pending(CancellationToken ct) => approvals.ListPendingAsync(User.GetUserId(), ct);

    [HttpPost("{id:guid}/approve")]
    public Task<ApprovalDto> Approve(Guid id, CancellationToken ct) => approvals.ApproveAsync(User.GetUserId(), id, ct);

    [HttpPost("{id:guid}/reject")]
    public Task<ApprovalDto> Reject(Guid id, RejectApprovalRequest? request, CancellationToken ct) =>
        approvals.RejectAsync(User.GetUserId(), id, request?.Reason, ct);
}
