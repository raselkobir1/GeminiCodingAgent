using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.WebAPI.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

/// <summary>Workspaces and read-only file access. Paths are always relative to the workspace folder.</summary>
[ApiController]
[Route("api/workspaces")]
public sealed class WorkspacesController(WorkspaceManager workspaces, WorkspaceFileManager files) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<WorkspaceDto>> Register(RegisterWorkspaceRequest request, CancellationToken ct)
    {
        var created = await workspaces.RegisterAsync(User.GetUserId(), request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpGet]
    public Task<IReadOnlyList<WorkspaceDto>> List(CancellationToken ct) => workspaces.ListAsync(User.GetUserId(), ct);

    [HttpGet("{id:guid}")]
    public Task<WorkspaceDto> Get(Guid id, CancellationToken ct) => workspaces.GetAsync(User.GetUserId(), id, ct);

    [HttpPatch("{id:guid}")]
    public Task<WorkspaceDto> Update(Guid id, UpdateWorkspaceRequest request, CancellationToken ct) =>
        workspaces.UpdateAsync(User.GetUserId(), id, request, ct);

    /// <summary>Removes the registration only. Files on disk are never touched.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await workspaces.DeleteAsync(User.GetUserId(), id, ct);
        return NoContent();
    }

    /// <summary>Folder tree from <paramref name="path"/> (default: root), <paramref name="depth"/> levels deep (1-6).</summary>
    [HttpGet("{id:guid}/structure")]
    public Task<WorkspaceTreeDto> Structure(Guid id, [FromQuery] string? path, [FromQuery] int depth = 2, CancellationToken ct = default) =>
        files.GetStructureAsync(User.GetUserId(), id, path, depth, ct);

    /// <summary>Direct children of one folder.</summary>
    [HttpGet("{id:guid}/files")]
    public async Task<IReadOnlyList<TreeNodeDto>> Files(Guid id, [FromQuery] string? path, CancellationToken ct)
    {
        var tree = await files.GetStructureAsync(User.GetUserId(), id, path, 1, ct);
        return tree.Root.Children ?? [];
    }

    [HttpGet("{id:guid}/file")]
    public Task<FileContentDto> File(
        Guid id, [FromQuery] string path, [FromQuery] int? startLine, [FromQuery] int? endLine, CancellationToken ct) =>
        files.ReadFileAsync(User.GetUserId(), id, path, startLine, endLine, ct);

    [HttpGet("{id:guid}/search")]
    public Task<WorkspaceSearchResultDto> Search(
        Guid id,
        [FromQuery] string query,
        [FromQuery] bool regex = false,
        [FromQuery] bool caseSensitive = false,
        [FromQuery] string? path = null,
        [FromQuery] string? glob = null,
        [FromQuery] int? maxResults = null,
        CancellationToken ct = default) =>
        files.SearchAsync(User.GetUserId(), id, new WorkspaceSearchRequest(query, regex, caseSensitive, path, glob, maxResults), ct);
}
