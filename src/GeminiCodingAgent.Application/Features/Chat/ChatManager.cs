using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Attachments;
using GeminiCodingAgent.Application.Features.Knowledge;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Chat;

/// <summary>A user message that has been saved and is ready to be answered.</summary>
public sealed record ChatTurn(Conversation Conversation, Message UserMessage, AIRequest Request);

public sealed partial class ChatManager(
    IConversationRepository conversations,
    IMessageRepository messages,
    IAIUsageRepository usageRecords,
    IAttachmentRepository attachments,
    IAttachmentStorage attachmentStorage,
    IUnitOfWork unitOfWork,
    IAIChatService ai,
    IOptions<AIOptions> aiOptions,
    IOptions<ChatOptions> chatOptions,
    IOptions<AttachmentOptions> attachmentOptions,
    IOptions<KnowledgeOptions> knowledgeOptions,
    ConversationMemory memory,
    KnowledgeQueue knowledgeQueue,
    TimeProvider time,
    ILogger<ChatManager> logger)
{
    private readonly AIOptions _ai = aiOptions.Value;
    private readonly ChatOptions _chat = chatOptions.Value;
    private readonly AttachmentOptions _attachments = attachmentOptions.Value;

    /// <summary>
    /// Validates the request, saves the user message and builds the AI request.
    /// Errors here (not found, validation) happen before any streaming starts.
    /// </summary>
    public async Task<ChatTurn> StartTurnAsync(Guid userId, Guid conversationId, SendMessageRequest request, CancellationToken ct)
    {
        var content = request.Content?.Trim() ?? string.Empty;
        if (content.Length == 0)
        {
            throw RequestValidationException.For(nameof(request.Content), "The message cannot be empty.");
        }

        if (content.Length > _chat.MaxMessageChars)
        {
            throw RequestValidationException.For(
                nameof(request.Content), $"The message can be at most {_chat.MaxMessageChars} characters.");
        }

        var attachmentIds = request.AttachmentIds?.Distinct().ToList() ?? [];
        if (attachmentIds.Count > _attachments.MaxFilesPerMessage)
        {
            throw RequestValidationException.For(
                nameof(request.AttachmentIds), $"At most {_attachments.MaxFilesPerMessage} files can be attached to one message.");
        }

        var model = request.Mode?.Trim().ToLowerInvariant() switch
        {
            null or "" or "default" => _ai.Models.Default,
            "deep" => _ai.Models.Deep,
            _ => throw RequestValidationException.For(nameof(request.Mode), "Use 'default' or 'deep'."),
        };

        var contextIds = request.ContextConversationIds?.Distinct().ToList() ?? [];
        if (contextIds.Count > knowledgeOptions.Value.MaxContextConversations)
        {
            throw RequestValidationException.For(
                nameof(request.ContextConversationIds),
                $"At most {knowledgeOptions.Value.MaxContextConversations} earlier conversations can be added as context.");
        }

        var conversation = await conversations.GetForUserAsync(conversationId, userId, ct)
            ?? throw new NotFoundException("Conversation");

        var newAttachments = attachmentIds.Count == 0 ? [] : await attachments.GetUnsentForUserAsync(userId, attachmentIds, ct);
        if (newAttachments.Count != attachmentIds.Count)
        {
            throw RequestValidationException.For(
                nameof(request.AttachmentIds), "One or more attachments were not found or were already sent.");
        }

        var history = await messages.GetRecentAsync(conversationId, _chat.MaxHistoryMessages, ct);
        var historyAttachments = (await attachments.GetForMessagesAsync([.. history.Select(m => m.Id)], ct))
            .GroupBy(a => a.MessageId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<MessageAttachment>)[.. g]);

        var now = time.GetUtcNow().UtcDateTime;
        var userMessage = new Message(conversationId, MessageRole.User, content, now);
        messages.Add(userMessage);
        foreach (var attachment in newAttachments)
        {
            attachment.AttachTo(userMessage.Id);
        }

        conversation.ApplyAutoTitle(content);
        conversation.Touch(now);
        await unitOfWork.SaveChangesAsync(ct);

        var selected = SelectHistory(history, historyAttachments, _chat.MaxHistoryChars);
        var aiMessages = new List<AIMessage>(selected.Count + 1);
        foreach (var message in selected)
        {
            aiMessages.Add(await ToAIMessageAsync(message, historyAttachments.GetValueOrDefault(message.Id) ?? [], ct));
        }

        // Keep the order the user attached them in.
        var ordered = attachmentIds.Select(id => newAttachments.First(a => a.Id == id)).ToList();
        aiMessages.Add(await ToAIMessageAsync(userMessage, ordered, ct));

        var context = await memory.BuildContextAsync(userId, contextIds, conversationId, ct);
        var instruction = context is null ? _chat.SystemInstruction : _chat.SystemInstruction + "\n\n" + context;
        var aiRequest = new AIRequest(model, instruction, aiMessages, _ai.MaxResponseTokens);
        return new ChatTurn(conversation, userMessage, aiRequest);
    }

    /// <summary>
    /// Streams the assistant's answer. The answer is always saved, also when the client disconnects
    /// (status Interrupted) or the provider fails (status Failed).
    /// </summary>
    public async IAsyncEnumerable<ChatStreamEvent> StreamReplyAsync(
        Guid userId, ChatTurn turn, [EnumeratorCancellation] CancellationToken ct)
    {
        var request = turn.Request;
        var assistant = new Message(
            turn.Conversation.Id, MessageRole.Assistant, string.Empty, time.GetUtcNow().UtcDateTime);

        yield return new MessageStartedEvent(
            turn.Conversation.Id, turn.UserMessage.Id, assistant.Id, request.Model, turn.Conversation.Title);

        var text = new StringBuilder();
        AIResponse? completed = null;
        string? error = null;
        var status = MessageStatus.Completed;
        var stopwatch = Stopwatch.StartNew();

        // yield is not allowed inside try/catch, so the enumerator is driven by hand.
        var enumerator = ai.StreamResponseAsync(request, ct).GetAsyncEnumerator(ct);
        try
        {
            while (true)
            {
                AIStreamChunk chunk;
                try
                {
                    if (!await enumerator.MoveNextAsync())
                    {
                        break;
                    }

                    chunk = enumerator.Current;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    status = MessageStatus.Interrupted;
                    break;
                }
                catch (AIProviderException ex)
                {
                    LogProviderError(logger, ex, turn.Conversation.Id, ex.StatusCode);
                    status = MessageStatus.Failed;
                    error = ex.Message;
                    break;
                }

                switch (chunk)
                {
                    case AITextDelta delta when delta.Text.Length > 0:
                        text.Append(delta.Text);
                        yield return new TextDeltaEvent(delta.Text);
                        break;
                    case AIStreamCompleted done:
                        completed = done.Response;
                        break;
                }
            }
        }
        finally
        {
            await enumerator.DisposeAsync();
        }

        if (status == MessageStatus.Completed && completed is null)
        {
            status = MessageStatus.Failed;
            error = "The AI response ended unexpectedly.";
        }

        stopwatch.Stop();
        var finalText = completed?.Text ?? text.ToString();
        var payload = status == MessageStatus.Completed ? completed?.ProviderPayload : null;
        assistant.Complete(finalText, payload, completed?.Model ?? request.Model, status);

        decimal? cost = null;
        var usage = completed?.Usage;
        if (usage is not null)
        {
            var model = completed!.Model;
            cost = _ai.EstimateCost(model, usage.InputTokens, usage.OutputTokens, usage.ThinkingTokens);
            usageRecords.Add(new AIUsageRecord(
                userId,
                turn.Conversation.Id,
                assistant.Id,
                model,
                "chat",
                usage.InputTokens,
                usage.OutputTokens,
                usage.ThinkingTokens,
                usage.CachedTokens,
                usage.TotalTokens,
                cost,
                stopwatch.ElapsedMilliseconds,
                time.GetUtcNow().UtcDateTime));
        }

        // Save even when the client has gone away, so nothing that was generated is lost.
        messages.Add(assistant);
        turn.Conversation.Touch(time.GetUtcNow().UtcDateTime);
        await unitOfWork.SaveChangesAsync(CancellationToken.None);

        if (status == MessageStatus.Completed)
        {
            // Project memory (Phase 6): the worker decides whether enough is new to write a summary.
            knowledgeQueue.Enqueue(new SummarizeConversationJob(userId, turn.Conversation.Id));
        }

        if (status == MessageStatus.Interrupted)
        {
            yield break;
        }

        if (error is not null)
        {
            yield return new ChatErrorEvent(error);
        }

        if (usage is not null)
        {
            yield return new UsageEvent(usage.InputTokens, usage.OutputTokens, usage.ThinkingTokens, usage.TotalTokens, cost);
        }

        yield return new MessageCompletedEvent(
            assistant.Id, status.ToString().ToLowerInvariant(), completed?.FinishReason);
    }

    /// <summary>Converts stored messages to AI messages (without attachments), keeping the newest that fit in the budget.</summary>
    internal static List<AIMessage> BuildHistory(IReadOnlyList<Message> history, int maxChars) =>
        [.. SelectHistory(history, new Dictionary<Guid, IReadOnlyList<MessageAttachment>>(), maxChars)
            .Select(m => m.Role == MessageRole.User
                ? new AIMessage(AIRole.User, m.Content)
                : new AIMessage(AIRole.Model, m.Content, m.ProviderPayload))];

    /// <summary>
    /// Picks the newest messages that fit in the character budget (attachments included).
    /// Failed or empty assistant messages are skipped, and the result always starts with a user turn.
    /// </summary>
    internal static List<Message> SelectHistory(
        IReadOnlyList<Message> history, IReadOnlyDictionary<Guid, IReadOnlyList<MessageAttachment>> attachmentsByMessage, int maxChars)
    {
        var selected = new List<Message>();
        var used = 0;
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var m = history[i];
            if (m.Role == MessageRole.Assistant && (m.Status == MessageStatus.Failed || m.Content.Length == 0))
            {
                continue;
            }

            var size = Math.Max(m.Content.Length, m.ProviderPayload?.Length ?? 0)
                + (attachmentsByMessage.GetValueOrDefault(m.Id)?.Sum(AttachmentManager.EstimateChars) ?? 0);
            if (used + size > maxChars)
            {
                break;
            }

            used += size;
            selected.Add(m);
        }

        selected.Reverse();
        while (selected.Count > 0 && selected[0].Role != MessageRole.User)
        {
            selected.RemoveAt(0);
        }

        return selected;
    }

    private async Task<AIMessage> ToAIMessageAsync(Message message, IReadOnlyList<MessageAttachment> files, CancellationToken ct)
    {
        if (message.Role == MessageRole.Assistant)
        {
            return new AIMessage(AIRole.Model, message.Content, message.ProviderPayload);
        }

        var aiAttachments = new List<AIAttachment>(files.Count);
        foreach (var file in files)
        {
            var bytes = await attachmentStorage.ReadAsync(file.StoragePath, ct);
            aiAttachments.Add(file.Kind == AttachmentKind.Text
                ? new AIAttachment(file.FileName, file.ContentType, AttachmentManager.DecodeText(bytes), null)
                : new AIAttachment(file.FileName, file.ContentType, null, bytes));
        }

        return new AIMessage(AIRole.User, message.Content) { Attachments = aiAttachments };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI provider failed for conversation {ConversationId} (status {StatusCode})")]
    private static partial void LogProviderError(ILogger logger, Exception exception, Guid conversationId, int? statusCode);
}
