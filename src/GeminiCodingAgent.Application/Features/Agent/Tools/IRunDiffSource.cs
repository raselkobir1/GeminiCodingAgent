using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>The combined diff of the files a run has changed so far (shown before a command runs).</summary>
public interface IRunDiffSource
{
    Task<string?> GetRunDiffAsync(Guid runId, Workspace workspace, CancellationToken ct);
}
