using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Files;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure;
using GeminiCodingAgent.McpServer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

// The MCP server for one workspace (spec §10). stdout carries the protocol, so everything else goes to stderr.
ServerArguments cli;
try
{
    cli = ServerArguments.Parse(args);
}
catch (ArgumentException ex)
{
    await Console.Error.WriteLineAsync($"{ex.Message}\n\n{ServerArguments.Usage}");
    return 2;
}

if (Environment.IsPrivilegedProcess)
{
    await Console.Error.WriteLineAsync("Refusing to run as Administrator/root: tools would run with full rights.");
    return 4;
}

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = [],
    ContentRootPath = AppContext.BaseDirectory,
    DisableDefaults = true,
});

// Settings come from the app that starts the server (environment variables with this prefix).
builder.Configuration.AddEnvironmentVariables(McpServerSettings.EnvironmentPrefix);
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

var services = builder.Services;
services.Configure<WorkspaceOptions>(builder.Configuration.GetSection(WorkspaceOptions.SectionName));
services.Configure<AgentOptions>(builder.Configuration.GetSection(AgentOptions.SectionName));
services.AddSingleton(TimeProvider.System);
services.AddLocalToolRuntime();
services.AddSingleton<SecretFileFilter>();
services.AddSingleton<PathGuard>();

// The workspace root is checked with the same rules as when it is registered in the app.
string root;
using (var check = new ServiceCollection()
    .AddSingleton(TimeProvider.System)
    .AddLocalToolRuntime()
    .AddSingleton(Options.Create(builder.Configuration.GetSection(WorkspaceOptions.SectionName).Get<WorkspaceOptions>() ?? new WorkspaceOptions()))
    .AddSingleton<SecretFileFilter>()
    .AddSingleton<IWorkspaceRepository>(new SingleWorkspaceRepository(new Workspace(cli.UserId, "check", AppContext.BaseDirectory, [], DateTime.UtcNow)))
    .AddSingleton<IUnitOfWork, NoDatabase>()
    .AddSingleton<WorkspaceManager>()
    .BuildServiceProvider())
{
    try
    {
        root = check.GetRequiredService<WorkspaceManager>().ValidateRoot(cli.Root);
    }
    catch (RequestValidationException ex)
    {
        await Console.Error.WriteLineAsync($"The workspace folder cannot be used: {string.Join(" ", ex.Errors.SelectMany(e => e.Value))}");
        return 3;
    }
}

var workspace = new Workspace(cli.UserId, Path.GetFileName(root), root, cli.Exclusions, DateTime.UtcNow);
var changeSets = new InMemoryChangeSets();
services.AddSingleton(cli);
services.AddSingleton(workspace);
services.AddSingleton<IWorkspaceRepository>(new SingleWorkspaceRepository(workspace));
services.AddSingleton<IUnitOfWork, NoDatabase>();
services.AddSingleton<IFileChangeSetRepository>(changeSets);
services.AddSingleton<ISnapshotStore>(changeSets);
services.AddSingleton<IRunDiffSource>(changeSets);
services.AddScoped<WorkspaceManager>();
services.AddScoped<WorkspaceFileManager>();
services.AddScoped<FileEditService>();
services.AddScoped<IToolProvider, WorkspaceToolProvider>();
services.AddScoped<IToolProvider, GitToolProvider>();
services.AddScoped<IToolProvider, CommandToolProvider>();
services.AddSingleton<WorkspaceToolServer>();

services.AddMcpServer(o => o.ServerInfo = new() { Name = "gemini-coding-agent", Version = "1.0.0" })
    .WithStdioServerTransport()
    .WithListToolsHandler((request, ct) =>
        ValueTask.FromResult(request.Services!.GetRequiredService<WorkspaceToolServer>().List(request.Services!)))
    .WithCallToolHandler((request, ct) =>
        request.Services!.GetRequiredService<WorkspaceToolServer>().CallAsync(request.Services!, request.Params!, ct));

await builder.Build().RunAsync();
return 0;
