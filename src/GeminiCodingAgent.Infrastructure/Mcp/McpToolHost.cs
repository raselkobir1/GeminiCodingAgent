using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Options;
using GeminiCodingAgent.Infrastructure.Processes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GeminiCodingAgent.Infrastructure.Mcp;

/// <summary>
/// Starts the MCP server as a child process per workspace (stdio, no network port) and calls its tools
/// (spec §10). The tool list is read once from a server started on an empty folder. A workspace's server
/// is reused while it is active and stopped after <see cref="McpOptions.IdleMinutes"/>; if it crashes,
/// the next call starts a new one. Secret-looking environment variables are not passed to it.
/// </summary>
internal sealed partial class McpToolHost : IMcpToolHost, IAsyncDisposable
{
    public const string ServerFolder = "mcp-server";
    public const string ServerAssembly = "GeminiCodingAgent.McpServer.dll";

    private static readonly string[] ForwardedSections = [WorkspaceOptions.SectionName, AgentOptions.SectionName];

    private readonly McpOptions _options;
    private readonly IConfiguration _configuration;
    private readonly string _dataRoot;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<McpToolHost> _logger;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Dictionary<Guid, Session> _sessions = [];
    private readonly Lock _catalogLock = new();
    private readonly ITimer _idleTimer;
    private Task<IReadOnlyList<McpToolInfo>?>? _catalog;
    private bool _disposed;

    public McpToolHost(
        IOptions<McpOptions> options,
        IOptions<StorageOptions> storage,
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        TimeProvider time)
    {
        _options = options.Value;
        _configuration = configuration;
        _dataRoot = storage.Value.ResolveDataRoot();
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<McpToolHost>();
        _time = time;
        _idleTimer = time.CreateTimer(_ => _ = StopIdleSessionsAsync(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>Starts reading the tool list in the background (at application start).</summary>
    public void Warmup()
    {
        if (_options.Enabled)
        {
            _ = CatalogTask();
        }
    }

    public IReadOnlyList<McpToolInfo>? GetCatalog()
    {
        if (!_options.Enabled)
        {
            return null;
        }

        var task = CatalogTask();
        return task.Wait(TimeSpan.FromSeconds(Math.Max(1, _options.StartTimeoutSeconds))) ? task.Result : null;
    }

    public async Task<ToolResult> CallAsync(Workspace workspace, Guid userId, string tool, JsonObject arguments, CancellationToken ct)
    {
        var session = await GetSessionAsync(workspace, userId, ct);
        CallToolResult result;
        try
        {
            var args = arguments.ToDictionary(p => p.Key, p => (object?)JsonSerializer.SerializeToElement(p.Value), StringComparer.Ordinal);
            result = await session.Client.CallToolAsync(tool, args, cancellationToken: ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogCallFailed(ex, tool);
            await StopSessionAsync(workspace.Id, session);
            throw new ToolException("The MCP tool server stopped unexpectedly. It will be restarted for the next call.");
        }
        finally
        {
            session.Release(_time.GetUtcNow());
        }

        var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(c => c.Text));
        var structured = result.StructuredContent is { ValueKind: JsonValueKind.Object } element
            ? JsonNode.Parse(element.GetRawText()) as JsonObject
            : null;
        return McpWire.ToResult(text, result.IsError == true, structured);
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await _shutdown.CancelAsync();
        await _idleTimer.DisposeAsync();
        if (_catalog is { } catalog)
        {
            // A server still starting must not outlive the app.
            await ((Task)catalog).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await _gate.WaitAsync();
        try
        {
            foreach (var session in _sessions.Values)
            {
                await session.Client.DisposeAsync();
            }

            _sessions.Clear();
        }
        finally
        {
            _gate.Release();
        }
    }

    private Task<IReadOnlyList<McpToolInfo>?> CatalogTask()
    {
        lock (_catalogLock)
        {
            return _catalog ??= LoadCatalogAsync();
        }
    }

    private async Task<IReadOnlyList<McpToolInfo>?> LoadCatalogAsync()
    {
        try
        {
            // An empty folder: the tool list does not depend on the workspace.
            var folder = Path.Combine(_dataRoot, "mcp-catalog");
            Directory.CreateDirectory(folder);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.StartTimeoutSeconds)));
            await using var client = await StartAsync(folder, [], Guid.Empty, timeout.Token);
            var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
            var catalog = tools.Select(t => new McpToolInfo(t.Name, t.Description, t.JsonSchema.GetRawText())).ToList();
            LogCatalog(catalog.Count);
            return catalog;
        }
        catch (Exception ex)
        {
            // The app keeps working: the same tools then run inside the API.
            LogStartFailed(ex);
            return null;
        }
    }

    private async Task<Session> GetSessionAsync(Workspace workspace, Guid userId, CancellationToken ct)
    {
        var key = SessionKey(workspace, userId);
        await _gate.WaitAsync(ct);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_sessions.TryGetValue(workspace.Id, out var existing))
            {
                if (existing.Key == key)
                {
                    existing.Acquire();
                    return existing;
                }

                // The workspace's folder or exclusions changed: start a server for the new settings.
                _sessions.Remove(workspace.Id);
                await existing.Client.DisposeAsync();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.StartTimeoutSeconds)));
            McpClient client;
            try
            {
                client = await StartAsync(workspace.RootPath, workspace.ExcludedDirectories, userId, timeout.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                LogStartFailed(ex);
                throw new ToolException("The MCP tool server could not be started for this workspace.");
            }

            var session = new Session(client, key, _time.GetUtcNow());
            session.Acquire();
            _sessions[workspace.Id] = session;
            return session;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<McpClient> StartAsync(string root, IReadOnlyCollection<string> exclusions, Guid userId, CancellationToken ct)
    {
        var (command, prefix, serverFolder) = ServerCommand();
        List<string> arguments = [.. prefix, McpWire.CliRoot, root, McpWire.CliUserId, userId.ToString(), McpWire.CliAllowCommands];
        foreach (var exclusion in exclusions)
        {
            arguments.AddRange([McpWire.CliExclude, exclusion]);
        }

        var transport = new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Name = "gemini-coding-agent-tools",
                Command = command,
                Arguments = arguments,
                // Not the workspace: a process's working folder cannot be renamed or deleted on Windows.
                WorkingDirectory = serverFolder,
                EnvironmentVariables = ServerEnvironment(),
                ShutdownTimeout = TimeSpan.FromSeconds(5),
                StandardErrorLines = line => LogServerOutput(line),
            },
            _loggerFactory);
        return await McpClient.CreateAsync(transport, new McpClientOptions(), _loggerFactory, ct);
    }

    /// <summary>The server program: a .dll is started with the dotnet host that runs the API.</summary>
    private (string Command, string[] Prefix, string Folder) ServerCommand()
    {
        var path = string.IsNullOrWhiteSpace(_options.ServerPath)
            ? Path.Combine(AppContext.BaseDirectory, ServerFolder, ServerAssembly)
            : Path.GetFullPath(_options.ServerPath);
        var folder = Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir) ? dir : AppContext.BaseDirectory;
        if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return (path, [], folder);
        }

        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrEmpty(host))
        {
            host = Path.GetFileNameWithoutExtension(Environment.ProcessPath) is "dotnet" ? Environment.ProcessPath! : "dotnet";
        }

        return (host, [path], folder);
    }

    /// <summary>The API's environment minus secret-looking variables, plus the workspace and agent settings.</summary>
    private Dictionary<string, string?> ServerEnvironment()
    {
        var current = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string?)e.Value, StringComparer.OrdinalIgnoreCase);
        var kept = new Dictionary<string, string?>(current, StringComparer.OrdinalIgnoreCase);
        ProcessRunner.ScrubEnvironment(kept);

        var environment = current.Keys.Where(k => !kept.ContainsKey(k)).ToDictionary(k => k, _ => (string?)null, StringComparer.OrdinalIgnoreCase);
        foreach (var section in ForwardedSections)
        {
            foreach (var (key, value) in _configuration.GetSection(section).AsEnumerable())
            {
                if (value is not null)
                {
                    environment[McpServerSettings.EnvironmentPrefix + key.Replace(":", "__", StringComparison.Ordinal)] = value;
                }
            }
        }

        return environment;
    }

    private static string SessionKey(Workspace workspace, Guid userId) =>
        $"{workspace.RootPath}|{userId}|{string.Join('|', workspace.ExcludedDirectories.Order(StringComparer.Ordinal))}";

    private async Task StopIdleSessionsAsync()
    {
        if (_disposed || !await _gate.WaitAsync(0))
        {
            return;
        }

        try
        {
            var cutoff = _time.GetUtcNow() - TimeSpan.FromMinutes(Math.Max(1, _options.IdleMinutes));
            foreach (var (id, session) in _sessions.Where(s => s.Value.IsIdleSince(cutoff)).ToList())
            {
                _sessions.Remove(id);
                await session.Client.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            LogCallFailed(ex, "idle cleanup");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopSessionAsync(Guid workspaceId, Session session)
    {
        await _gate.WaitAsync();
        try
        {
            if (_sessions.TryGetValue(workspaceId, out var current) && ReferenceEquals(current, session))
            {
                _sessions.Remove(workspaceId);
            }
        }
        finally
        {
            _gate.Release();
        }

        try
        {
            await session.Client.DisposeAsync();
        }
        catch (Exception ex)
        {
            LogCallFailed(ex, "shutdown");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "MCP tool server offers {Count} tools.")]
    private partial void LogCatalog(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The MCP tool server could not be started; tools run inside the API instead.")]
    private partial void LogStartFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP call {Tool} failed.")]
    private partial void LogCallFailed(Exception exception, string tool);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MCP server: {Line}")]
    private partial void LogServerOutput(string line);

    /// <summary>A running server for one workspace; counts calls in progress so it is never stopped mid-call.</summary>
    private sealed class Session(McpClient client, string key, DateTimeOffset now)
    {
        private int _inFlight;
        private DateTimeOffset _lastUsed = now;

        public McpClient Client { get; } = client;

        public string Key { get; } = key;

        public void Acquire() => Interlocked.Increment(ref _inFlight);

        public void Release(DateTimeOffset now)
        {
            _lastUsed = now;
            Interlocked.Decrement(ref _inFlight);
        }

        public bool IsIdleSince(DateTimeOffset cutoff) => Volatile.Read(ref _inFlight) == 0 && _lastUsed < cutoff;
    }
}
