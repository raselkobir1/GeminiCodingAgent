using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.FileSystem;
using GeminiCodingAgent.UnitTests.Security;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace GeminiCodingAgent.UnitTests.Workspaces;

public sealed class WorkspaceFileManagerTests : IDisposable
{
    private static readonly Guid UserId = Guid.NewGuid();
    private readonly TempWorkspace _ws = new();
    private readonly Workspace _workspace;
    private readonly WorkspaceFileManager _files;
    private readonly WorkspaceManager _manager;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public WorkspaceFileManagerTests()
    {
        _ws.Write("src/Program.cs", "using System;\nclass Program\n{\n    static void Main() => Console.WriteLine(\"Hello\");\n}\n");
        _ws.Write("src/Customer.cs", "public class Customer { public string Name { get; set; } }\n");
        _ws.Write("README.md", "# Demo\nCustomer API sample\n");
        _ws.Write(".env", "API_KEY=super-secret");
        _ws.Write("bin/Debug/output.json", "{\"Customer\":1}");
        _ws.WriteBytes("logo.png", [0x89, 0x50, 0x4E, 0x47, 0, 0, 0]);
        _ws.WriteBytes("src/data.json", [0x7B, 0x00, 0x7D]);

        _workspace = new Workspace(UserId, "demo", _ws.Root, [], DateTime.UtcNow);
        var repository = Substitute.For<IWorkspaceRepository>();
        repository.GetForUserAsync(_workspace.Id, UserId, Arg.Any<CancellationToken>()).Returns(_workspace);

        var options = Microsoft.Extensions.Options.Options.Create(new WorkspaceOptions { MaxSearchResults = 50 });
        var fileSystem = new LocalFileSystem();
        var secrets = new SecretFileFilter(options);
        _manager = new WorkspaceManager(repository, Substitute.For<IUnitOfWork>(), fileSystem, secrets, TimeProvider.System);
        _files = new WorkspaceFileManager(
            _manager, fileSystem, new PathGuard(fileSystem, secrets, options), options, NullLogger<WorkspaceFileManager>.Instance);
    }

    public void Dispose() => _ws.Dispose();

    [Fact]
    public async Task Structure_hides_secrets_and_excluded_folders_and_lists_folders_first()
    {
        var tree = await _files.GetStructureAsync(UserId, _workspace.Id, null, 2, _ct);

        var names = tree.Root.Children!.Select(c => c.Name).ToList();
        Assert.Equal(["src", "logo.png", "README.md"], names);
        Assert.False(tree.Root.Children!.Single(c => c.Name == "logo.png").Readable);
        Assert.Equal(["Customer.cs", "data.json", "Program.cs"], tree.Root.Children![0].Children!.Select(c => c.Name));
    }

    [Fact]
    public async Task Depth_limit_leaves_deeper_folders_unloaded()
    {
        var tree = await _files.GetStructureAsync(UserId, _workspace.Id, null, 1, _ct);
        Assert.Null(tree.Root.Children!.Single(c => c.Name == "src").Children);
    }

    [Fact]
    public async Task Reads_a_file_with_hash_and_line_range()
    {
        var full = await _files.ReadFileAsync(UserId, _workspace.Id, "src/Program.cs", null, null, _ct);
        Assert.Equal(5, full.TotalLines);
        Assert.Equal(64, full.Sha256.Length);

        var range = await _files.ReadFileAsync(UserId, _workspace.Id, "src/Program.cs", 2, 3, _ct);
        Assert.Equal("class Program\n{", range.Content);
        Assert.Equal(2, range.StartLine);
        Assert.Equal(3, range.EndLine);
        Assert.Equal(full.Sha256, range.Sha256);
    }

    [Fact]
    public async Task Reading_binary_secret_or_missing_files_fails()
    {
        var binary = await Assert.ThrowsAsync<PathAccessDeniedException>(() =>
            _files.ReadFileAsync(UserId, _workspace.Id, "src/data.json", null, null, _ct));
        Assert.Equal(PathDenialReason.Binary, binary.Reason);

        var secret = await Assert.ThrowsAsync<PathAccessDeniedException>(() =>
            _files.ReadFileAsync(UserId, _workspace.Id, ".env", null, null, _ct));
        Assert.Equal(PathDenialReason.SecretFile, secret.Reason);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            _files.ReadFileAsync(UserId, _workspace.Id, "src/Missing.cs", null, null, _ct));
    }

    [Fact]
    public async Task Search_finds_text_but_skips_secrets_excluded_and_binary_files()
    {
        var result = await _files.SearchAsync(UserId, _workspace.Id, new WorkspaceSearchRequest("customer"), _ct);

        Assert.Equal(["README.md", "src/Customer.cs"], result.Matches.Select(m => m.Path).Order(StringComparer.Ordinal));
        var match = result.Matches.Single(m => m.Path == "src/Customer.cs");
        Assert.Equal(1, match.Line);
        Assert.Equal(14, match.Column);

        var secret = await _files.SearchAsync(UserId, _workspace.Id, new WorkspaceSearchRequest("super-secret"), _ct);
        Assert.Empty(secret.Matches);
    }

    [Fact]
    public async Task Search_supports_regex_case_sensitivity_and_glob()
    {
        var regex = await _files.SearchAsync(UserId, _workspace.Id, new WorkspaceSearchRequest(@"class\s+\w+", Regex: true), _ct);
        Assert.Equal(2, regex.Matches.Count);

        var caseSensitive = await _files.SearchAsync(UserId, _workspace.Id, new WorkspaceSearchRequest("customer", CaseSensitive: true), _ct);
        Assert.Empty(caseSensitive.Matches);

        var glob = await _files.SearchAsync(UserId, _workspace.Id, new WorkspaceSearchRequest("Customer", Glob: "*.md"), _ct);
        Assert.Equal(["README.md"], glob.Matches.Select(m => m.Path));
    }

    [Fact]
    public async Task Invalid_regex_is_a_validation_error()
    {
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            _files.SearchAsync(UserId, _workspace.Id, new WorkspaceSearchRequest("(unclosed", Regex: true), _ct));
    }

    [Fact]
    public void Register_rejects_missing_relative_root_and_home_folders()
    {
        Assert.Throws<RequestValidationException>(() => _manager.ValidateRoot("relative/path"));
        Assert.Throws<RequestValidationException>(() => _manager.ValidateRoot(Path.Combine(_ws.Root, "does-not-exist")));
        Assert.Throws<RequestValidationException>(() => _manager.ValidateRoot(Path.GetPathRoot(_ws.Root)));
        Assert.Throws<RequestValidationException>(() =>
            _manager.ValidateRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.Equal(_ws.Root, _manager.ValidateRoot(_ws.Root + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData("logs/old")]
    [InlineData("..")]
    [InlineData("C:")]
    public void Exclusions_must_be_single_folder_names(string exclusion) =>
        Assert.Throws<RequestValidationException>(() => WorkspaceManager.NormalizeExclusions([exclusion]));
}
