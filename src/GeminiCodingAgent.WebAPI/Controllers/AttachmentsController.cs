using GeminiCodingAgent.Application.Features.Attachments;
using GeminiCodingAgent.WebAPI.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

[ApiController]
[Route("api/attachments")]
public sealed class AttachmentsController(AttachmentManager attachments) : ControllerBase
{
    // The manager enforces the configured limit (default 10 MB); this only stops much larger bodies early.
    private const long MaxRequestBytes = 50L * 1024 * 1024;

    /// <summary>Uploads one file (multipart field "file"). Pass the returned ID with the next chat message.</summary>
    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<ActionResult<AttachmentDto>> Upload(IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var created = await attachments.UploadAsync(User.GetUserId(), file.FileName, stream, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>Removes an attachment that has not been sent yet.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await attachments.DeleteAsync(User.GetUserId(), id, ct);
        return NoContent();
    }
}
