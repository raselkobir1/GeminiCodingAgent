using System.Net.Http.Headers;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Features.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GeminiCodingAgent.IntegrationTests.Infrastructure;

/// <summary>Runs the real API against a fresh database, with the offline fake AI provider.</summary>
public sealed class ApiFactory(PostgresContainerFixture postgres) : WebApplicationFactory<Program>
{
    public const string Username = "tester";
    public const string Password = "integration-test-password";

    private readonly string _database = "test_" + Guid.NewGuid().ToString("N");
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "gca-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", postgres.ConnectionStringFor(_database));
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("AI:Provider", "Fake");
        builder.UseSetting("Auth:Jwt:SigningKey", "integration-tests-signing-key-0123456789abcdef");
        builder.UseSetting("Storage:DataRoot", _dataRoot);
        builder.UseSetting("RateLimiting:LoginPermitsPerMinute", "1000");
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
        if (Directory.Exists(_dataRoot))
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
    }
}
