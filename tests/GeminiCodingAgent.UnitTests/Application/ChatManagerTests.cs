using System.Runtime.CompilerServices;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Knowledge;
using GeminiCodingAgent.Application.Interfaces.Knowledge;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GeminiCodingAgent.UnitTests.Application;

public sealed class ChatManagerTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid UserId = Guid.NewGuid();

    private readonly IConversationRepository _conversations = Substitute.For<IConversationRepository>();
    private readonly IMessageRepository _messages = Substitute.For<IMessageRepository>();
    private readonly IAIUsageRepository _usage = Substitute.For<IAIUsageRepository>();
    private readonly IAttachmentRepository _attachments = Substitute.For<IAttachmentRepository>();
    private readonly IAttachmentStorage _storage = Substitute.For<IAttachmentStorage>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAIChatService _ai = Substitute.For<IAIChatService>();
    private readonly IKnowledgeRepository _knowledge = Substitute.For<IKnowledgeRepository>();
    private readonly IEmbeddingService _embeddings = Substitute.For<IEmbeddingService>();
    private readonly KnowledgeQueue _queue = new();
    private readonly Conversation _conversation = new(UserId, null, Now);

    public ChatManagerTests()
    {
        _conversations.GetForUserAsync(_conversation.Id, UserId, Arg.Any<CancellationToken>()).Returns(_conversation);
        _messages.GetRecentAsync(_conversation.Id, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([]);
        _attachments.GetForMessagesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    [Fact]
    public async Task StartTurn_links_attachments_and_sends_them_to_the_model()
    {
        var file = new MessageAttachment(UserId, "Program.cs", "text/plain", AttachmentKind.Text, 12, "hash", "attachments/x/y", Now);
        _attachments.GetUnsentForUserAsync(UserId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([file]);
        _storage.ReadAsync("attachments/x/y", Arg.Any<CancellationToken>()).Returns("class Program {}"u8.ToArray());
        var manager = CreateManager();

        var turn = await manager.StartTurnAsync(
            UserId, _conversation.Id, new SendMessageRequest("Explain this", [file.Id]), TestContext.Current.CancellationToken);

        Assert.Equal(turn.UserMessage.Id, file.MessageId);
        var sent = Assert.Single(turn.Request.Messages[^1].Attachments);
        Assert.Equal("Program.cs", sent.FileName);
        Assert.Equal("class Program {}", sent.Text);
    }

    [Fact]
    public async Task StartTurn_rejects_unknown_or_already_sent_attachments()
    {
        _attachments.GetUnsentForUserAsync(UserId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([]);
        var manager = CreateManager();

        await Assert.ThrowsAsync<RequestValidationException>(() => manager.StartTurnAsync(
            UserId, _conversation.Id, new SendMessageRequest("hi", [Guid.NewGuid()]), TestContext.Current.CancellationToken));
        _messages.DidNotReceive().Add(Arg.Any<Message>());
    }

    [Fact]
    public void SelectHistory_counts_attachments_in_the_budget()
    {
        var old = Msg(MessageRole.User, "old question");
        var recent = Msg(MessageRole.User, "recent");
        var bigFile = new MessageAttachment(UserId, "big.txt", "text/plain", AttachmentKind.Text, 500, "h", "p", Now);
        var attachmentsByMessage = new Dictionary<Guid, IReadOnlyList<MessageAttachment>> { [recent.Id] = [bigFile] };

        var selected = ChatManager.SelectHistory([old, recent], attachmentsByMessage, maxChars: 510);

        Assert.Equal([recent.Id], selected.Select(m => m.Id));
    }

    [Fact]
    public void BuildHistory_keeps_newest_messages_within_budget_and_starts_with_user()
    {
        var history = new List<Message>
        {
            Msg(MessageRole.User, new string('a', 50)),
            Msg(MessageRole.Assistant, new string('b', 50)),
            Msg(MessageRole.User, new string('c', 10)),
            Msg(MessageRole.Assistant, new string('d', 10)),
        };

        var result = ChatManager.BuildHistory(history, maxChars: 75);

        Assert.Equal(2, result.Count);
        Assert.Equal(AIRole.User, result[0].Role);
        Assert.Equal(new string('c', 10), result[0].Text);
    }

    [Fact]
    public void BuildHistory_skips_failed_and_empty_assistant_messages()
    {
        var failed = Msg(MessageRole.Assistant, "partial");
        failed.Complete("partial", null, "m", MessageStatus.Failed);
        var history = new List<Message> { Msg(MessageRole.User, "q1"), failed, Msg(MessageRole.User, "q2") };

        var result = ChatManager.BuildHistory(history, 1000);

        Assert.Equal(["q1", "q2"], result.Select(m => m.Text));
    }

    [Fact]
    public async Task StartTurn_rejects_empty_message()
    {
        var manager = CreateManager();
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            manager.StartTurnAsync(UserId, _conversation.Id, new SendMessageRequest("   "), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task StartTurn_rejects_unknown_conversation()
    {
        var manager = CreateManager();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            manager.StartTurnAsync(UserId, Guid.NewGuid(), new SendMessageRequest("hi"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Stream_saves_completed_answer_with_usage()
    {
        _ai.StreamResponseAsync(Arg.Any<AIRequest>(), Arg.Any<CancellationToken>()).Returns(
            Chunks(new AITextDelta("Hi"), new AIStreamCompleted(new AIResponse("Hi", "{}", "STOP", new AIUsage(10, 2, 0, 0, 12), "gemini-helium"))));
        var manager = CreateManager();
        var ct = TestContext.Current.CancellationToken;

        var turn = await manager.StartTurnAsync(UserId, _conversation.Id, new SendMessageRequest("Hello"), ct);
        var events = await Collect(manager.StreamReplyAsync(UserId, turn, ct));

        Assert.IsType<MessageStartedEvent>(events[0]);
        Assert.Equal("Hi", Assert.IsType<TextDeltaEvent>(events[1]).Text);
        Assert.IsType<UsageEvent>(events[2]);
        Assert.Equal("completed", Assert.IsType<MessageCompletedEvent>(events[3]).Status);
        _messages.Received(1).Add(Arg.Is<Message>(m => m.Role == MessageRole.Assistant && m.Content == "Hi" && m.Status == MessageStatus.Completed));
        _usage.Received(1).Add(Arg.Is<AIUsageRecord>(r => r.TotalTokens == 12 && r.Operation == "chat"));
        Assert.Equal("Hello", _conversation.Title);
    }

    [Fact]
    public async Task Stream_provider_error_saves_failed_message_and_reports_error()
    {
        _ai.StreamResponseAsync(Arg.Any<AIRequest>(), Arg.Any<CancellationToken>()).Returns(
            Failing(new AITextDelta("par"), new AIProviderException("Gemini rate limit", 429), ct: TestContext.Current.CancellationToken));
        var manager = CreateManager();
        var ct = TestContext.Current.CancellationToken;

        var turn = await manager.StartTurnAsync(UserId, _conversation.Id, new SendMessageRequest("Hello"), ct);
        var events = await Collect(manager.StreamReplyAsync(UserId, turn, ct));

        Assert.Contains(events, e => e is ChatErrorEvent { Message: "Gemini rate limit" });
        Assert.Equal("failed", Assert.IsType<MessageCompletedEvent>(events[^1]).Status);
        _messages.Received(1).Add(Arg.Is<Message>(m => m.Role == MessageRole.Assistant && m.Content == "par" && m.Status == MessageStatus.Failed));
    }

    [Fact]
    public async Task Stream_cancelled_by_client_saves_interrupted_partial_answer()
    {
        using var cts = new CancellationTokenSource();
        _ai.StreamResponseAsync(Arg.Any<AIRequest>(), Arg.Any<CancellationToken>()).Returns(
            Failing(new AITextDelta("part"), new OperationCanceledException(cts.Token), beforeThrow: cts.Cancel, ct: TestContext.Current.CancellationToken));
        var manager = CreateManager();

        var turn = await manager.StartTurnAsync(UserId, _conversation.Id, new SendMessageRequest("Hello"), TestContext.Current.CancellationToken);
        var events = await Collect(manager.StreamReplyAsync(UserId, turn, cts.Token));

        Assert.DoesNotContain(events, e => e is MessageCompletedEvent);
        _messages.Received(1).Add(Arg.Is<Message>(m => m.Role == MessageRole.Assistant && m.Content == "part" && m.Status == MessageStatus.Interrupted));
        await _unitOfWork.Received().SaveChangesAsync(CancellationToken.None);
    }

    private ChatManager CreateManager() => new(
        _conversations,
        _messages,
        _usage,
        _attachments,
        _storage,
        _unitOfWork,
        _ai,
        Microsoft.Extensions.Options.Options.Create(new AIOptions()),
        Microsoft.Extensions.Options.Options.Create(new ChatOptions()),
        Microsoft.Extensions.Options.Options.Create(new AttachmentOptions()),
        Microsoft.Extensions.Options.Options.Create(new KnowledgeOptions()),
        new ConversationMemory(
            _conversations, _messages, _knowledge, _ai, _embeddings, _usage, _unitOfWork,
            Microsoft.Extensions.Options.Options.Create(new KnowledgeOptions()),
            Microsoft.Extensions.Options.Options.Create(new AIOptions()),
            TimeProvider.System),
        _queue,
        TimeProvider.System,
        NullLogger<ChatManager>.Instance);

    [Fact]
    public async Task StartTurn_adds_summaries_of_chosen_past_conversations_to_the_instruction()
    {
        var past = new Conversation(UserId, "Fix the login bug", Now);
        _conversations.GetForUserAsync(past.Id, UserId, Arg.Any<CancellationToken>()).Returns(past);
        _knowledge.GetSummariesAsync(UserId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new ConversationSummary(past.Id, UserId, "We fixed JWT expiry handling in AuthManager.", 6, "m", 768, Now)]);
        var manager = CreateManager();

        var turn = await manager.StartTurnAsync(
            UserId, _conversation.Id, new SendMessageRequest("Continue", null, [past.Id]), TestContext.Current.CancellationToken);

        Assert.Contains("We fixed JWT expiry handling in AuthManager.", turn.Request.SystemInstruction, StringComparison.Ordinal);
        Assert.Contains("Fix the login bug", turn.Request.SystemInstruction, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartTurn_ignores_past_conversations_of_other_users()
    {
        var foreign = Guid.NewGuid();
        _conversations.GetForUserAsync(foreign, UserId, Arg.Any<CancellationToken>()).Returns((Conversation?)null);
        _knowledge.GetSummariesAsync(UserId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([]);
        var manager = CreateManager();

        var turn = await manager.StartTurnAsync(
            UserId, _conversation.Id, new SendMessageRequest("Hi", null, [foreign]), TestContext.Current.CancellationToken);

        Assert.Equal(new ChatOptions().SystemInstruction, turn.Request.SystemInstruction);
    }

    [Fact]
    public async Task StartTurn_limits_the_number_of_context_conversations()
    {
        var manager = CreateManager();

        await Assert.ThrowsAsync<RequestValidationException>(() => manager.StartTurnAsync(
            UserId, _conversation.Id, new SendMessageRequest("Hi", null, [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()]),
            TestContext.Current.CancellationToken));
    }

    private Message Msg(MessageRole role, string content) => new(_conversation.Id, role, content, Now);

    private static async IAsyncEnumerable<AIStreamChunk> Chunks(params AIStreamChunk[] chunks)
    {
        foreach (var chunk in chunks)
        {
            await Task.Yield();
            yield return chunk;
        }
    }

    private static async IAsyncEnumerable<AIStreamChunk> Failing(
        AIStreamChunk first, Exception error, Action? beforeThrow = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Yield();
        yield return first;
        beforeThrow?.Invoke();
        throw error;
    }

    private static async Task<List<ChatStreamEvent>> Collect(IAsyncEnumerable<ChatStreamEvent> events)
    {
        var list = new List<ChatStreamEvent>();
        await foreach (var e in events)
        {
            list.Add(e);
        }

        return list;
    }
}
