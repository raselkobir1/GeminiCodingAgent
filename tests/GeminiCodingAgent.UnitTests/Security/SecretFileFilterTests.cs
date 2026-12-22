using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;

namespace GeminiCodingAgent.UnitTests.Security;

public sealed class SecretFileFilterTests
{
    private readonly SecretFileFilter _filter = new(Microsoft.Extensions.Options.Options.Create(new WorkspaceOptions()));

    [Theory]
    [InlineData(".env")]
    [InlineData("src/.env")]
    [InlineData(".env.local")]
    [InlineData("config/prod.env")]
    [InlineData("certs/server.PEM")]
    [InlineData("keys/signing.key")]
    [InlineData("id_rsa")]
    [InlineData("home/id_ed25519.pub")]
    [InlineData("src/App/appsettings.Production.json")]
    [InlineData("src/App/appsettings.Api.Production.json")]
    [InlineData("secrets.json")]
    [InlineData(".aws/credentials")]
    [InlineData("nested/.ssh/config")]
    [InlineData(".ssh")]
    [InlineData(".docker/config.json")]
    [InlineData("deploy/service-account-prod.json")]
    [InlineData("credentials/anything.txt")]
    public void Detects_secret_paths(string path) => Assert.True(_filter.IsSecret(path));

    [Theory]
    [InlineData("src/Program.cs")]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    [InlineData("docs/environment.md")]
    [InlineData("src/keyboard.ts")]
    [InlineData("docker/config.json")]
    [InlineData("environment/settings.yml")]
    public void Allows_normal_paths(string path) => Assert.False(_filter.IsSecret(path));

    [Fact]
    public void Additional_patterns_from_configuration_are_added()
    {
        var filter = new SecretFileFilter(Microsoft.Extensions.Options.Options.Create(
            new WorkspaceOptions { AdditionalSecretPatterns = ["*.secret"] }));
        Assert.True(filter.IsSecret("a/b/token.secret"));
        Assert.True(filter.IsSecret(".env"));
    }
}
