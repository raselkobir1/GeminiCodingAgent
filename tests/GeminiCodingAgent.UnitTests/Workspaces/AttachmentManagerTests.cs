using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Attachments;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using NSubstitute;

namespace GeminiCodingAgent.UnitTests.Workspaces;

public sealed class AttachmentManagerTests
{
    private readonly IAttachmentRepository _repository = Substitute.For<IAttachmentRepository>();
    private readonly IAttachmentStorage _storage = Substitute.For<IAttachmentStorage>();
    private readonly AttachmentManager _manager;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public AttachmentManagerTests()
    {
        var workspaceOptions = Microsoft.Extensions.Options.Options.Create(new WorkspaceOptions());
        var secrets = new SecretFileFilter(workspaceOptions);
        var guard = new PathGuard(Substitute.For<IFileSystem>(), secrets, workspaceOptions);
        _storage.SaveAsync(Arg.Any<Guid>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns("attachments/u/f");
        _manager = new AttachmentManager(
            _repository,
            _storage,
            Substitute.For<IUnitOfWork>(),
            guard,
            secrets,
            Microsoft.Extensions.Options.Options.Create(new AttachmentOptions { MaxFileSizeMB = 1 }),
            TimeProvider.System);
    }

    [Fact]
    public async Task Uploads_a_text_file()
    {
        var dto = await _manager.UploadAsync(Guid.NewGuid(), "Program.cs", new MemoryStream("class A {}"u8.ToArray()), _ct);

        Assert.Equal("text", dto.Kind);
        Assert.Equal("Program.cs", dto.FileName);
        _repository.Received(1).Add(Arg.Is<MessageAttachment>(a => a.Kind == AttachmentKind.Text && a.StoragePath == "attachments/u/f"));
    }

    [Fact]
    public async Task Uploads_a_png_with_a_valid_signature()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        var dto = await _manager.UploadAsync(Guid.NewGuid(), "screen.png", new MemoryStream(png), _ct);
        Assert.Equal("image", dto.Kind);
        Assert.Equal("image/png", dto.ContentType);
    }

    [Theory]
    [InlineData(".env", "API_KEY=1")]
    [InlineData("server.pem", "-----BEGIN")]
    [InlineData("tool.exe", "MZ")]
    [InlineData("fake.png", "not really a png")]
    public async Task Rejects_secret_unsupported_or_mislabeled_files(string name, string content)
    {
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            _manager.UploadAsync(Guid.NewGuid(), name, new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content)), _ct));
        _repository.DidNotReceive().Add(Arg.Any<MessageAttachment>());
    }

    [Fact]
    public async Task Rejects_files_over_the_size_limit_and_empty_files()
    {
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            _manager.UploadAsync(Guid.NewGuid(), "big.txt", new MemoryStream(new byte[(1024 * 1024) + 1]), _ct));
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            _manager.UploadAsync(Guid.NewGuid(), "empty.txt", new MemoryStream(), _ct));
    }

    [Theory]
    [InlineData("../../etc/passwd.txt", "passwd.txt")]
    [InlineData("C:\\Users\\me\\notes.md", "notes.md")]
    [InlineData("  spaced.md ", "spaced.md")]
    public void Sanitizes_file_names(string input, string expected) =>
        Assert.Equal(expected, AttachmentManager.SanitizeFileName(input));
}
