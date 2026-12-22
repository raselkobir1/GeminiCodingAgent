using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Infrastructure.FileSystem;

namespace GeminiCodingAgent.UnitTests.Security;

/// <summary>Security tests from spec §18: traversal, absolute paths, Windows tricks, links, secrets, exclusions, file types.</summary>
public sealed class PathGuardTests : IDisposable
{
    private readonly TempWorkspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private static PathGuard CreateGuard(bool allowSymlinks = false)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new WorkspaceOptions { AllowSymlinks = allowSymlinks });
        return new PathGuard(new LocalFileSystem(), new SecretFileFilter(options), options);
    }

    private ResolvedPath Resolve(string? path, PathAccess access = PathAccess.ReadFile, bool allowSymlinks = false) =>
        CreateGuard(allowSymlinks).Resolve(_ws.Root, [], path, access);

    private PathDenialReason Denied(string? path, PathAccess access = PathAccess.ReadFile) =>
        Assert.Throws<PathAccessDeniedException>(() => Resolve(path, access)).Reason;

    [Theory]
    [InlineData("src/Program.cs", "src/Program.cs")]
    [InlineData("src\\Program.cs", "src/Program.cs")]
    [InlineData("./src//Program.cs", "src/Program.cs")]
    public void Resolves_normal_relative_paths(string input, string expectedRelative)
    {
        var resolved = Resolve(input);
        Assert.Equal(expectedRelative, resolved.RelativePath);
        Assert.Equal(Path.Combine(_ws.Root, "src", "Program.cs"), resolved.FullPath);
    }

    [Fact]
    public void Empty_path_is_the_root_for_browsing()
    {
        var resolved = Resolve("", PathAccess.Browse);
        Assert.Equal(string.Empty, resolved.RelativePath);
        Assert.Equal(_ws.Root, resolved.FullPath);
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("src/../../outside.txt")]
    [InlineData("..\\outside.txt")]
    [InlineData("src\\..\\..\\outside.txt")]
    [InlineData("src/../Program.cs")]
    public void Rejects_traversal(string path) => Assert.Equal(PathDenialReason.Traversal, Denied(path));

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("\\Windows\\win.ini")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("c:/Windows/win.ini")]
    [InlineData("C:relative.txt")]
    [InlineData("\\\\server\\share\\file.txt")]
    [InlineData("//server/share/file.txt")]
    [InlineData("~/secrets.txt")]
    public void Rejects_absolute_and_drive_paths(string path) => Assert.Equal(PathDenialReason.AbsolutePath, Denied(path));

    [Theory]
    [InlineData("notes.txt:hidden")]
    [InlineData(".env.")]
    [InlineData("src /readme.txt")]
    [InlineData("SECRET~1.JSO")]
    [InlineData("CON")]
    [InlineData("src/nul.txt")]
    [InlineData("com1.md")]
    [InlineData("bad\0name.txt")]
    public void Rejects_windows_path_tricks_on_every_os(string path) => Assert.Equal(PathDenialReason.InvalidPath, Denied(path));

    [Theory]
    [InlineData(".env")]
    [InlineData("src/.env")]
    [InlineData("config/server.pem")]
    [InlineData("appsettings.Production.json")]
    [InlineData(".ssh/config")]
    public void Rejects_secret_files(string path) => Assert.Equal(PathDenialReason.SecretFile, Denied(path));

    [Fact]
    public void Rejects_secret_folders_when_browsing() => Assert.Equal(PathDenialReason.SecretFile, Denied(".aws", PathAccess.Browse));

    [Theory]
    [InlineData("bin/Debug/app.json")]
    [InlineData("src/obj/project.assets.json")]
    [InlineData("node_modules/pkg/index.js")]
    [InlineData(".git/config")]
    [InlineData("NODE_MODULES/pkg/index.js")]
    public void Rejects_excluded_folders(string path) => Assert.Equal(PathDenialReason.ExcludedDirectory, Denied(path));

    [Fact]
    public void Workspace_exclusions_are_applied()
    {
        var guard = CreateGuard();
        var ex = Assert.Throws<PathAccessDeniedException>(() => guard.Resolve(_ws.Root, ["generated"], "generated/a.cs", PathAccess.ReadFile));
        Assert.Equal(PathDenialReason.ExcludedDirectory, ex.Reason);
    }

    [Theory]
    [InlineData("app.exe")]
    [InlineData("data.db")]
    [InlineData("image.png")]
    [InlineData("noextension")]
    public void Rejects_disallowed_file_types_for_reading(string path) =>
        Assert.Equal(PathDenialReason.FileTypeNotAllowed, Denied(path));

    [Theory]
    [InlineData("Dockerfile")]
    [InlineData(".gitignore")]
    [InlineData("src/App/App.csproj")]
    [InlineData("README.md")]
    public void Allows_listed_file_types(string path) => Assert.Equal(path, Resolve(path).RelativePath);

    [Fact]
    public void Disallowed_types_can_still_be_browsed()
    {
        Assert.Equal("app.exe", Resolve("app.exe", PathAccess.Browse).RelativePath);
    }

    [Fact]
    public void Sibling_folder_with_the_same_prefix_is_not_inside()
    {
        Assert.False(PathGuard.IsInside(_ws.Root, _ws.Root + "-evil" + Path.DirectorySeparatorChar + "a.txt"));
        Assert.True(PathGuard.IsInside(_ws.Root, Path.Combine(_ws.Root, "a.txt")));
        Assert.True(PathGuard.IsInside(_ws.Root + Path.DirectorySeparatorChar, _ws.Root));
    }

    [Fact]
    public void Case_handling_follows_the_operating_system()
    {
        var upper = _ws.Root.ToUpperInvariant() + Path.DirectorySeparatorChar + "a.txt";
        var insensitive = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        Assert.Equal(insensitive, PathGuard.IsInside(_ws.Root.ToLowerInvariant(), upper));
    }

    [Fact]
    public void Symlink_escaping_the_workspace_is_rejected()
    {
        using var outside = new TempWorkspace();
        outside.Write("secret-notes.txt", "outside");
        var link = Path.Combine(_ws.Root, "linked");
        if (!TryCreateDirectoryLink(link, outside.Root))
        {
            Assert.Skip("Creating symbolic links needs Developer Mode or admin rights on this machine.");
        }

        Assert.Equal(PathDenialReason.Link, Denied("linked/secret-notes.txt"));

        // Even with links allowed, a link that points outside the workspace is refused.
        var ex = Assert.Throws<PathAccessDeniedException>(() => Resolve("linked/secret-notes.txt", allowSymlinks: true));
        Assert.Equal(PathDenialReason.Link, ex.Reason);
    }

    [Fact]
    public void Symlink_inside_the_workspace_is_allowed_only_when_enabled()
    {
        _ws.Write("real/file.txt", "inside");
        var link = Path.Combine(_ws.Root, "alias");
        if (!TryCreateDirectoryLink(link, Path.Combine(_ws.Root, "real")))
        {
            Assert.Skip("Creating symbolic links needs Developer Mode or admin rights on this machine.");
        }

        Assert.Equal(PathDenialReason.Link, Denied("alias/file.txt"));
        Assert.Equal("alias/file.txt", Resolve("alias/file.txt", allowSymlinks: true).RelativePath);
    }

    [Fact]
    public void Windows_junction_escaping_the_workspace_is_rejected()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Junctions exist only on Windows.");
        }

        using var outside = new TempWorkspace();
        outside.Write("notes.txt", "outside");
        var junction = Path.Combine(_ws.Root, "junction");
        using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", junction, outside.Root },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        })!)
        {
            mklink.WaitForExit();
            Assert.Equal(0, mklink.ExitCode);
        }

        Assert.Equal(PathDenialReason.Link, Denied("junction/notes.txt"));
        Assert.Equal(PathDenialReason.Link, Assert.Throws<PathAccessDeniedException>(
            () => Resolve("junction/notes.txt", allowSymlinks: true)).Reason);
    }

    private static bool TryCreateDirectoryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
