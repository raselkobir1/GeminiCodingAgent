using System.Text;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Files;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using GeminiCodingAgent.Infrastructure.FileSystem;
using GeminiCodingAgent.UnitTests.Security;
using NSubstitute;

namespace GeminiCodingAgent.UnitTests.Agent;

/// <summary>The write rules of spec §6.3.3 against a real temporary folder.</summary>
public sealed class FileEditServiceTests : IDisposable
{
    private static readonly Guid UserId = Guid.NewGuid();
    private readonly TempWorkspace _ws = new();
    private readonly Workspace _workspace;
    private readonly FileEditService _edits;
    private readonly ToolExecutionContext _context;
    private readonly IFileChangeSetRepository _changeSets = Substitute.For<IFileChangeSetRepository>();
    private readonly ISnapshotStore _snapshots = Substitute.For<ISnapshotStore>();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public FileEditServiceTests()
    {
        _workspace = new Workspace(UserId, "demo", _ws.Root, [], DateTime.UtcNow);
        var repository = Substitute.For<IWorkspaceRepository>();
        repository.GetForUserAsync(_workspace.Id, UserId, Arg.Any<CancellationToken>()).Returns(_workspace);
        var options = Microsoft.Extensions.Options.Options.Create(new WorkspaceOptions());
        var fileSystem = new LocalFileSystem();
        var secrets = new SecretFileFilter(options);
        var workspaces = new WorkspaceManager(repository, Substitute.For<IUnitOfWork>(), fileSystem, secrets, TimeProvider.System);
        _snapshots.SaveAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns("snapshots/x/y");
        _edits = new FileEditService(
            workspaces, fileSystem, new PathGuard(fileSystem, secrets, options), _changeSets, _snapshots, Substitute.For<IUnitOfWork>(), TimeProvider.System);
        _context = new ToolExecutionContext(UserId, _workspace.Id, Guid.NewGuid());
    }

    public void Dispose() => _ws.Dispose();

    private string Sha(string relative) => TextFileDecoder.Sha256(File.ReadAllBytes(Path.Combine(_ws.Root, relative)));

    [Fact]
    public async Task Edit_replaces_exactly_one_match_and_keeps_crlf_line_endings()
    {
        _ws.Write("a.cs", "class A\r\n{\r\n    int x = 1;\r\n}\r\n");

        var write = await _edits.PrepareEditAsync(_context, "a.cs", "{\n    int x = 1;", "{\n    int x = 2;\n    int y = 3;", Sha("a.cs"), _ct);
        var applied = await _edits.ApplyAsync(_context, write, _ct);

        Assert.Equal("class A\r\n{\r\n    int x = 2;\r\n    int y = 3;\r\n}\r\n", File.ReadAllText(Path.Combine(_ws.Root, "a.cs")));
        Assert.Equal(Sha("a.cs"), applied.Sha256);
        Assert.Equal((2, 1), (applied.Diff.Added, applied.Diff.Removed));
    }

    [Fact]
    public async Task Edit_keeps_a_utf8_bom()
    {
        _ws.WriteBytes("b.cs", [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("var s = \"ä\";\n")]);

        var write = await _edits.PrepareEditAsync(_context, "b.cs", "\"ä\"", "\"ö\"", Sha("b.cs"), _ct);
        await _edits.ApplyAsync(_context, write, _ct);

        var bytes = File.ReadAllBytes(Path.Combine(_ws.Root, "b.cs"));
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        Assert.Equal("var s = \"ö\";\n", Encoding.UTF8.GetString(bytes[3..]));
    }

    [Theory]
    [InlineData("missing text", "was not found")]
    [InlineData("x", "occurs 3 times")]
    [InlineData("", "must not be empty")]
    public async Task Edit_requires_one_exact_match(string oldText, string error)
    {
        _ws.Write("c.txt", "x x x");
        var ex = await Assert.ThrowsAsync<ToolException>(() => _edits.PrepareEditAsync(_context, "c.txt", oldText, "y", Sha("c.txt"), _ct));
        Assert.Contains(error, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_with_an_old_hash_is_refused()
    {
        _ws.Write("d.txt", "one");
        var ex = await Assert.ThrowsAsync<ToolException>(() => _edits.PrepareEditAsync(_context, "d.txt", "one", "two", new string('0', 64), _ct));
        Assert.Contains("changed since you read it", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_refuses_when_the_file_changed_after_preparing()
    {
        _ws.Write("e.txt", "one");
        var write = await _edits.PrepareEditAsync(_context, "e.txt", "one", "two", Sha("e.txt"), _ct);
        _ws.Write("e.txt", "changed by the user");

        await Assert.ThrowsAsync<ToolException>(() => _edits.ApplyAsync(_context, write, _ct));
        Assert.Equal("changed by the user", File.ReadAllText(Path.Combine(_ws.Root, "e.txt")));
    }

    [Fact]
    public async Task Create_makes_folders_and_refuses_existing_files()
    {
        var write = await _edits.PrepareCreateAsync(_context, "src/Api/New.cs", "class New {}\n", _ct);
        var applied = await _edits.ApplyAsync(_context, write, _ct);

        Assert.Equal("class New {}\n", File.ReadAllText(Path.Combine(_ws.Root, "src", "Api", "New.cs")));
        Assert.Equal(FileChangeOperation.Create, applied.Operation);
        _changeSets.Received(1).AddChange(Arg.Is<FileChange>(c => c.Path == "src/Api/New.cs" && c.BeforeSha256 == null && c.SnapshotPath == null));

        await Assert.ThrowsAsync<ToolException>(() => _edits.PrepareCreateAsync(_context, "src/Api/New.cs", "again", _ct));
    }

    [Fact]
    public async Task Existing_files_are_snapshotted_before_the_first_write()
    {
        _ws.Write("f.txt", "original");
        var write = await _edits.PrepareOverwriteAsync(_context, "f.txt", "replaced", Sha("f.txt"), _ct);
        await _edits.ApplyAsync(_context, write, _ct);

        await _snapshots.Received(1).SaveAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Is<ReadOnlyMemory<byte>>(b => Encoding.UTF8.GetString(b.ToArray()) == "original"), Arg.Any<CancellationToken>());
        _changeSets.Received(1).AddChange(Arg.Is<FileChange>(c => c.SnapshotPath == "snapshots/x/y" && c.Operation == FileChangeOperation.Overwrite));
    }

    [Theory]
    [InlineData(".env", PathDenialReason.SecretFile)]
    [InlineData("keys/server.pem", PathDenialReason.SecretFile)]
    [InlineData("bin/app.json", PathDenialReason.ExcludedDirectory)]
    [InlineData("tool.exe", PathDenialReason.FileTypeNotAllowed)]
    [InlineData("../outside.cs", PathDenialReason.Traversal)]
    public async Task Protected_paths_cannot_be_created(string path, PathDenialReason reason)
    {
        var ex = await Assert.ThrowsAsync<PathAccessDeniedException>(() => _edits.PrepareCreateAsync(_context, path, "x", _ct));
        Assert.Equal(reason, ex.Reason);
    }

    [Fact]
    public async Task Utf16_and_binary_files_cannot_be_edited()
    {
        _ws.WriteBytes("u.txt", [0xFF, 0xFE, (byte)'a', 0]);
        _ws.WriteBytes("bin.json", [(byte)'{', 0, (byte)'}']);

        await Assert.ThrowsAsync<ToolException>(() => _edits.PrepareEditAsync(_context, "u.txt", "a", "b", Sha("u.txt"), _ct));
        await Assert.ThrowsAsync<ToolException>(() => _edits.PrepareEditAsync(_context, "bin.json", "{", "[", Sha("bin.json"), _ct));
    }
}
