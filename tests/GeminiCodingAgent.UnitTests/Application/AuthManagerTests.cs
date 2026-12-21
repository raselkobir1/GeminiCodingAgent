using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Auth;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Interfaces.Security;
using GeminiCodingAgent.Domain.Entities;
using NSubstitute;

namespace GeminiCodingAgent.UnitTests.Application;

public sealed class AuthManagerTests
{
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IPasswordService _passwords = Substitute.For<IPasswordService>();
    private readonly ITokenService _tokens = Substitute.For<ITokenService>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly AuthManager _manager;

    public AuthManagerTests()
    {
        _tokens.CreateToken(Arg.Any<User>()).Returns(new AccessToken("token", DateTime.UtcNow.AddHours(1)));
        _passwords.Hash(Arg.Any<User>(), Arg.Any<string>()).Returns("hash");
        _manager = new AuthManager(_users, _passwords, _tokens, _unitOfWork, TimeProvider.System);
    }

    [Fact]
    public async Task Setup_creates_the_user_with_a_normalized_name()
    {
        _users.AnyAsync(Arg.Any<CancellationToken>()).Returns(false);

        var result = await _manager.SetupAsync(new CredentialsRequest("  Rasel ", "a-long-password"), TestContext.Current.CancellationToken);

        Assert.Equal("rasel", result.User.Username);
        _users.Received(1).Add(Arg.Is<User>(u => u.Username == "rasel" && u.PasswordHash == "hash"));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Setup_is_refused_once_a_user_exists()
    {
        _users.AnyAsync(Arg.Any<CancellationToken>()).Returns(true);

        await Assert.ThrowsAsync<ConflictException>(() =>
            _manager.SetupAsync(new CredentialsRequest("rasel", "a-long-password"), TestContext.Current.CancellationToken));
        _users.DidNotReceive().Add(Arg.Any<User>());
    }

    [Theory]
    [InlineData("ab", "a-long-password")]
    [InlineData("bad name", "a-long-password")]
    [InlineData("rasel", "short")]
    public async Task Setup_validates_username_and_password(string username, string password)
    {
        _users.AnyAsync(Arg.Any<CancellationToken>()).Returns(false);

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            _manager.SetupAsync(new CredentialsRequest(username, password), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Login_with_unknown_user_fails_like_a_wrong_password()
    {
        _users.GetByUsernameAsync("nobody", Arg.Any<CancellationToken>()).Returns((User?)null);

        await Assert.ThrowsAsync<AuthenticationFailedException>(() =>
            _manager.LoginAsync(new CredentialsRequest("nobody", "whatever-password"), TestContext.Current.CancellationToken));

        // The hash is still checked (against a dummy) so timing does not reveal whether the user exists.
        _passwords.Received(1).Verify(Arg.Any<User>(), "whatever-password");
    }

    [Fact]
    public async Task Login_with_wrong_password_fails()
    {
        var user = new User("rasel", DateTime.UtcNow);
        _users.GetByUsernameAsync("rasel", Arg.Any<CancellationToken>()).Returns(user);
        _passwords.Verify(user, "wrong-password!").Returns(false);

        await Assert.ThrowsAsync<AuthenticationFailedException>(() =>
            _manager.LoginAsync(new CredentialsRequest("rasel", "wrong-password!"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Login_with_correct_password_returns_token()
    {
        var user = new User("rasel", DateTime.UtcNow);
        _users.GetByUsernameAsync("rasel", Arg.Any<CancellationToken>()).Returns(user);
        _passwords.Verify(user, "a-long-password").Returns(true);

        var result = await _manager.LoginAsync(new CredentialsRequest("RASEL", "a-long-password"), TestContext.Current.CancellationToken);

        Assert.Equal("token", result.AccessToken);
    }
}
