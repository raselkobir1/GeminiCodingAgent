using System.Diagnostics;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.FileSystem;
using GeminiCodingAgent.Infrastructure.Processes;
using GeminiCodingAgent.UnitTests.Security;
using NSubstitute;

namespace GeminiCodingAgent.UnitTests.Agent;

public sealed class GitToolProviderTests : IDisposable
{
    private static readonly Guid UserId = Guid.NewGuid();
    private readonly TempWorkspace _ws = new();
    private readonly Workspace _workspace;
    private readonly GitToolProvider _git;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public GitToolProviderTests()
    {
        _workspace = new Workspace(UserId, "demo", _ws.Root, [], DateTime.UtcNow);
        var repository = Substitute.For<IWorkspaceRepository>();
        repository.GetForUserAsync(_workspace.Id, UserId, Arg.Any<CancellationToken>()).Returns(_workspace);
        var options = Microsoft.Extensions.Options.Options.Create(new WorkspaceOptions());
        var fileSystem = new LocalFileSystem();
        var secrets = new SecretFileFilter(options);
        var workspaces = new WorkspaceManager(repository, Substitute.For<IUnitOfWork>(), fileSystem, secrets, TimeProvider.System);
        _git = new GitToolProvider(workspaces, new ProcessRunner(), new PathGuard(fileSystem, secrets, options), secrets);
    }

    public void Dispose() => _ws.Dispose();

    [Fact]
    public void Status_output_drops_secret_and_excluded_files()
    {
        const string output = "# branch.head main\n" +
            "1 .M N... 100644 100644 100644 abc abc src/Program.cs\n" +
            "1 .M N... 100644 100644 100644 abc abc .env\n" +
            "2 R. N... 100644 100644 100644 abc abc R100 config/prod.pem\tconfig/old.txt\n" +
            "? notes/my file.md\n" +
            "? bin/Debug/app.dll\n" +
            "? secrets.json\n";

        var filtered = _git.FilterStatus(output, _workspace);

        Assert.Equal("# branch.head main\n1 .M N... 100644 100644 100644 abc abc src/Program.cs\n? notes/my file.md\n", filtered);
    }

    [Fact]
    public void Diff_of_secret_files_is_replaced_by_a_note()
    {
        const string output =
            "diff --git a/src/A.cs b/src/A.cs\nindex 1..2 100644\n--- a/src/A.cs\n+++ b/src/A.cs\n@@ -1 +1 @@\n-a\n+b\n" +
            "diff --git a/.env b/.env\nindex 1..2 100644\n--- a/.env\n+++ b/.env\n@@ -1 +1 @@\n-API_KEY=old\n+API_KEY=new\n" +
            "diff --git a/keys/id_rsa b/keys/id_rsa\nnew file mode 100644\nBinary files /dev/null and b/keys/id_rsa differ\n";

        var filtered = _git.FilterDiff(output, _workspace);

        Assert.Contains("+b\n", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("API_KEY", filtered, StringComparison.Ordinal);
        Assert.Contains("[diff of .env hidden: protected file]", filtered, StringComparison.Ordinal);
        Assert.Contains("[diff of keys/id_rsa hidden: protected file]", filtered, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Real_git_status_and_diff_hide_secrets()
    {
        if (!TryGit("init", "-q"))
        {
            Assert.Skip("git is not available.");
        }

        _ws.Write("src/A.cs", "class A {}\n");
        _ws.Write(".env", "API_KEY=do-not-leak\n");
        Assert.True(TryGit("add", "-A"));

        var context = new ToolExecutionContext(UserId, _workspace.Id, Guid.NewGuid());
        var status = await _git.ExecuteAsync(new ToolInvocation("1", "git_status", []), context, _ct);
        var diff = await _git.ExecuteAsync(new ToolInvocation("2", "git_diff", new JsonObject { ["staged"] = true }), context, _ct);

        Assert.Contains("src/A.cs", status.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(".env", status.Output, StringComparison.Ordinal);
        Assert.Contains("+class A {}", diff.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("do-not-leak", diff.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Not_a_repository_is_a_clear_tool_error()
    {
        if (!TryGit("--version"))
        {
            Assert.Skip("git is not available.");
        }

        var context = new ToolExecutionContext(UserId, _workspace.Id, Guid.NewGuid());
        var ex = await Assert.ThrowsAsync<ToolException>(() => _git.ExecuteAsync(new ToolInvocation("1", "git_log", []), context, _ct));
        Assert.Contains("not a git repository", ex.Message, StringComparison.Ordinal);
    }

    private bool TryGit(params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo("git") { WorkingDirectory = _ws.Root, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args)
            {
                info.ArgumentList.Add(a);
            }

            using var process = Process.Start(info)!;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
