using Microsoft.Extensions.Hosting;

namespace GeminiCodingAgent.Infrastructure.Mcp;

/// <summary>Reads the MCP tool list in the background at startup, so the first agent run does not wait for it.</summary>
internal sealed class McpWarmupService(McpToolHost host) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        host.Warmup();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
