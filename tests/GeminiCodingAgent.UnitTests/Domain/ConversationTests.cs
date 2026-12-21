using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.UnitTests.Domain;

public sealed class ConversationTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Auto_title_uses_first_message_on_one_line_and_truncates()
    {
        var conversation = new Conversation(Guid.NewGuid(), null, Now);
        Assert.Equal("New conversation", conversation.Title);

        conversation.ApplyAutoTitle("Explain\nClean Architecture in .NET with a long example that goes on and on and on");

        Assert.StartsWith("Explain Clean Architecture", conversation.Title, StringComparison.Ordinal);
        Assert.EndsWith("…", conversation.Title, StringComparison.Ordinal);
        Assert.True(conversation.Title.Length <= 61);
    }

    [Fact]
    public void Auto_title_does_not_replace_an_explicit_title()
    {
        var conversation = new Conversation(Guid.NewGuid(), "My title", Now);
        conversation.ApplyAutoTitle("Something else");
        Assert.Equal("My title", conversation.Title);
    }

    [Fact]
    public void Auto_title_is_applied_only_once()
    {
        var conversation = new Conversation(Guid.NewGuid(), null, Now);
        conversation.ApplyAutoTitle("First");
        conversation.ApplyAutoTitle("Second");
        Assert.Equal("First", conversation.Title);
    }
}
