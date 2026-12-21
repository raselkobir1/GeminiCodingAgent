using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.AI;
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
    IUnitOfWork unitOfWork,
    IAIChatService ai,
    IOptions<AIOptions> aiOptions,
    IOptions<ChatOptions> chatOptions,
    TimeProvider time,
    ILogger<ChatManager> logger)
{
    private readonly AIOptions _ai = aiOptions.Value;
    private readonly ChatOptions _chat = chatOptions.Value;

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

        var conversation = await conversations.GetForUserAsync(conversationId, userId, ct)
            ?? throw new NotFoundException("Conversation");

        var history = await messages.GetRecentAsync(conversationId, _chat.MaxHistoryMessages, ct);

        var now = time.GetUtcNow().UtcDateTime;
        var userMessage = new Message(conversationId, MessageRole.User, content, now);
        messages.Add(userMessage);
        conversation.ApplyAutoTitle(content);
        conversation.Touch(now);
        await unitOfWork.SaveChangesAsync(ct);

        var aiMessages = BuildHistory(history, _chat.MaxHistoryChars);
        aiMessages.Add(new AIMessage(AIRole.User, content));

        var aiRequest = new AIRequest(_ai.Models.Default, _chat.SystemInstruction, aiMessages, _ai.MaxResponseTokens);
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

    /// <summary>
    /// Converts stored messages to AI messages, keeping the newest ones that fit in the character budget.
    /// Failed or empty assistant messages are skipped, and the result always starts with a user turn.
    /// </summary>
    internal static List<AIMessage> BuildHistory(IReadOnlyList<Message> history, int maxChars)
    {
        var selected = new List<AIMessage>();
        var used = 0;
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var m = history[i];
            if (m.Role == MessageRole.Assistant && (m.Status == MessageStatus.Failed || m.Content.Length == 0))
            {
                continue;
            }

            var size = Math.Max(m.Content.Length, m.ProviderPayload?.Length ?? 0);
            if (used + size > maxChars)
            {
                break;
            }

            used += size;
            selected.Add(m.Role == MessageRole.User
                ? new AIMessage(AIRole.User, m.Content)
                : new AIMessage(AIRole.Model, m.Content, m.ProviderPayload));
        }

        selected.Reverse();
        while (selected.Count > 0 && selected[0].Role != AIRole.User)
        {
            selected.RemoveAt(0);
        }

        return selected;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI provider failed for conversation {ConversationId} (status {StatusCode})")]
    private static partial void LogProviderError(ILogger logger, Exception exception, Guid conversationId, int? statusCode);
}
