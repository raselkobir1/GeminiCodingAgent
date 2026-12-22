using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class WorkspaceTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly ApiFactory _factory = new(postgres);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gca-it-" + Guid.NewGuid().ToString("N"));
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        Write("src/Api/CustomerController.cs", "public class CustomerController { }\n");
        Write("src/Api/Program.cs", "var app = WebApplication.Create();\napp.Run();\n");
        Write(".env", "GEMINI_API_KEY=do-not-leak");
        Write("node_modules/lib/index.js", "module.exports = 'Customer';");
        _client = await _factory.CreateAuthenticatedClientAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Register_browse_read_and_search_a_workspace()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = await RegisterAsync(ct);
        Assert.Equal(Path.GetFileName(_root), workspace.Name);

        var tree = await _client.GetFromJsonAsync<WorkspaceTreeDto>($"/api/workspaces/{workspace.Id}/structure?depth=3", ct);
        var top = tree!.Root.Children!.Select(c => c.Name).ToList();
        Assert.Equal(["src"], top);

        var file = await _client.GetFromJsonAsync<FileContentDto>(
            $"/api/workspaces/{workspace.Id}/file?path=src/Api/Program.cs&startLine=2&endLine=2", ct);
        Assert.Equal("app.Run();", file!.Content);
        Assert.Equal(2, file.TotalLines);

        var search = await _client.GetFromJsonAsync<WorkspaceSearchResultDto>(
            $"/api/workspaces/{workspace.Id}/search?query=customer", ct);
        Assert.Equal(["src/Api/CustomerController.cs"], search!.Matches.Select(m => m.Path));
    }

    [Theory]
    [InlineData(".env", "SecretFile")]
    [InlineData("../outside.txt", "Traversal")]
    [InlineData("node_modules/lib/index.js", "ExcludedDirectory")]
    [InlineData("C:/Windows/win.ini", "AbsolutePath")]
    public async Task Blocked_paths_return_403_with_a_reason(string path, string reason)
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = await RegisterAsync(ct);

        var response = await _client.GetAsync($"/api/workspaces/{workspace.Id}/file?path={Uri.EscapeDataString(path)}", ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(reason, problem.GetProperty("reason").GetString());
        Assert.DoesNotContain("do-not-leak", problem.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Secrets_never_appear_in_search_results()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = await RegisterAsync(ct);

        var search = await _client.GetFromJsonAsync<WorkspaceSearchResultDto>(
            $"/api/workspaces/{workspace.Id}/search?query=do-not-leak", ct);

        Assert.Empty(search!.Matches);
    }

    [Fact]
    public async Task Duplicate_registration_conflicts_and_delete_keeps_files()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = await RegisterAsync(ct);

        var duplicate = await _client.PostAsJsonAsync("/api/workspaces", new RegisterWorkspaceRequest(_root, null, null), ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var deleted = await _client.DeleteAsync($"/api/workspaces/{workspace.Id}", ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.True(File.Exists(Path.Combine(_root, "src", "Api", "Program.cs")));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/workspaces/{workspace.Id}", ct)).StatusCode);
    }

    [Fact]
    public async Task Invalid_roots_are_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var relative = await _client.PostAsJsonAsync("/api/workspaces", new RegisterWorkspaceRequest("relative/folder", null, null), ct);
        Assert.Equal(HttpStatusCode.BadRequest, relative.StatusCode);

        var missing = await _client.PostAsJsonAsync(
            "/api/workspaces", new RegisterWorkspaceRequest(Path.Combine(_root, "missing"), null, null), ct);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    private async Task<WorkspaceDto> RegisterAsync(CancellationToken ct)
    {
        var existing = await _client.GetFromJsonAsync<List<WorkspaceDto>>("/api/workspaces", ct);
        if (existing!.FirstOrDefault() is { } found)
        {
            return found;
        }

        var response = await _client.PostAsJsonAsync("/api/workspaces", new RegisterWorkspaceRequest(_root, null, null), ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WorkspaceDto>(ct))!;
    }

    private void Write(string relative, string content)
    {
        var full = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }
}
