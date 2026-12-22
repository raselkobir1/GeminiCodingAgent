using System.Net;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Features.Auth;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class AuthTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly ApiFactory _factory = new(postgres);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task First_run_setup_then_login_flow()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = _factory.CreateClient();

        var status = await client.GetFromJsonAsync<SetupStatusDto>("/api/auth/setup-status", ct);
        Assert.True(status!.SetupRequired);

        var setup = await client.PostAsJsonAsync("/api/auth/setup", new CredentialsRequest("Owner", "first-run-password"), ct);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        status = await client.GetFromJsonAsync<SetupStatusDto>("/api/auth/setup-status", ct);
        Assert.False(status!.SetupRequired);

        var secondSetup = await client.PostAsJsonAsync("/api/auth/setup", new CredentialsRequest("intruder", "another-password"), ct);
        Assert.Equal(HttpStatusCode.Conflict, secondSetup.StatusCode);

        var wrong = await client.PostAsJsonAsync("/api/auth/login", new CredentialsRequest("owner", "not-the-password"), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        var login = await client.PostAsJsonAsync("/api/auth/login", new CredentialsRequest("OWNER", "first-run-password"), ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<LoginResponse>(ct);
        Assert.Equal("owner", body!.User.Username);

        client.DefaultRequestHeaders.Authorization = new("Bearer", body.AccessToken);
        var me = await client.GetFromJsonAsync<UserDto>("/api/auth/me", ct);
        Assert.Equal("owner", me!.Username);
    }

    [Fact]
    public async Task Protected_endpoints_require_a_token()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/conversations", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", ct)).StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", "not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/conversations", ct)).StatusCode);
    }

    [Fact]
    public async Task Health_is_public_and_reports_database()
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _factory.CreateClient().GetAsync("/api/health", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"database\":\"ok\"", await response.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }
}
