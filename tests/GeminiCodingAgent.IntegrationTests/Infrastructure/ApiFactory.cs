using System.Net.Http.Headers;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Features.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GeminiCodingAgent.IntegrationTests.Infrastructure;

/// <summary>
/// Runs the real API against a fresh database, with the offline fake AI provider. Pass another factory's
/// database and data folder to simulate restarting the API.
/// </summary>
public sealed class ApiFactory(PostgresContainerFixture postgres, string? database = null, string? dataRoot = null)
    : WebApplicationFactory<Program>
{
    public const string Username = "tester";
    public const string Password = "integration-test-password";

    private readonly string _database = database ?? "test_" + Guid.NewGuid().ToString("N");
    private readonly string _dataRoot = dataRoot ?? Path.Combine(Path.GetTempPath(), "gca-tests", Guid.NewGuid().ToString("N"));

    public string Database => _database;

    public string DataRoot => _dataRoot;

    /// <summary>Extra settings, applied after the defaults. Set before the first request.</summary>
    public Dictionary<string, string> Settings { get; } = [];

    /// <summary>Keep the data folder on dispose (another factory continues with it).</summary>
    public bool KeepDataRoot { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", postgres.ConnectionStringFor(_database));
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("AI:Provider", "Fake");
        builder.UseSetting("Auth:Jwt:SigningKey", "integration-tests-signing-key-0123456789abcdef");
        builder.UseSetting("Storage:DataRoot", _dataRoot);
        builder.UseSetting("RateLimiting:LoginPermitsPerMinute", "1000");
        builder.UseSetting("Mcp:ServerPath", McpServerPath.Value);
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }
    }

    /// <summary>Completes first-run setup (once per database) and returns a client with a bearer token.</summary>
    public async Task<HttpClient> CreateAuthenticatedClientAsync(CancellationToken ct)
    {
        var client = CreateClient();
        var status = await client.GetFromJsonAsync<SetupStatusDto>("/api/auth/setup-status", ct);
        var path = status!.SetupRequired ? "/api/auth/setup" : "/api/auth/login";
        var response = await client.PostAsJsonAsync(path, new CredentialsRequest(Username, Password), ct);
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return client;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (!KeepDataRoot && Directory.Exists(_dataRoot))
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
    }
}

/// <summary>The MCP server built next to this solution (the test host does not copy it like the API build does).</summary>
public static class McpServerPath
{
    public static string Value { get; } = Find();

    private static string Find()
    {
        var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            ? "Release"
            : "Debug";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "GeminiCodingAgent.slnx")))
            {
                return Path.Combine(dir.FullName, "src", "GeminiCodingAgent.McpServer", "bin", configuration, "net10.0", "GeminiCodingAgent.McpServer.dll");
            }
        }

        throw new InvalidOperationException("The solution folder was not found.");
    }
}
