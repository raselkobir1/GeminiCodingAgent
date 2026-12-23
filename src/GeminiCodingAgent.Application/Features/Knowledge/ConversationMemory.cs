using System.Diagnostics;
using System.Text;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Interfaces.Knowledge;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Knowledge;

/// <summary>
/// Summaries of conversations (written with the cheap model, then embedded), used for semantic search over
/// past conversations and as context for new ones (spec §6.1.3).
/// </summary>
public sealed class ConversationMemory(
    IConversationRepository conversations,
    IMessageRepository messages,
    IKnowledgeRepository knowledge,
    IAIChatService ai,
    IEmbeddingService embeddings,
    IAIUsageRepository usage,
    IUnitOfWork unitOfWork,
    IOptions<KnowledgeOptions> knowledgeOptions,
    IOptions<AIOptions> aiOptions,
    TimeProvider time)
{
    public const string SummaryInstruction =
        "You write short summaries of conversations between a developer and an AI assistant, to help find the " +
        "conversation again later. In at most 150 words, state the topic, the problem, the decisions or answers " +
        "reached, and the important names (projects, files, classes, libraries, errors). Write plain text, no " +
        "Markdown headings. Do not include secrets, keys or passwords even if they appear in the conversation.";

    private readonly KnowledgeOptions _options = knowledgeOptions.Value;
    private readonly AIOptions _ai = aiOptions.Value;

    /// <summary>
    /// Writes or refreshes the summary when enough new messages arrived since the last one (or when
    /// <paramref name="force"/> is set). Returns true when a summary was written.
    /// </summary>
    public async Task<bool> SummarizeAsync(Guid userId, Guid conversationId, bool force, CancellationToken ct)
    {
        var conversation = await conversations.GetForUserAsync(conversationId, userId, ct);
        if (conversation is null)
        {
            return false;
        }

        var all = (await messages.GetAllAsync(conversationId, ct))
            .Where(m => m.Content.Length > 0 && (m.Role == MessageRole.User || m.Status == MessageStatus.Completed))
            .ToList();
        if (all.Count < 2)
        {
            return false;
        }

        var existing = await knowledge.GetSummaryAsync(conversationId, ct);
        var sameModel = existing is not null && existing.EmbeddingModel == embeddings.Model && existing.Dimensions == embeddings.Dimensions;
        if (!force && sameModel && all.Count - existing!.MessageCount < Math.Max(1, _options.SummarizeEveryMessages))
        {
            return false;
        }

        var transcript = BuildTranscript(all, _options.MaxSummaryInputChars);
        var stopwatch = Stopwatch.StartNew();
        var request = new AIRequest(
            _ai.Models.Fast,
            SummaryInstruction,
            [new AIMessage(AIRole.User, $"Conversation title: {conversation.Title}\n\n{transcript}")],
            MaxOutputTokens: 600);
        var response = await ai.GetResponseAsync(request, ct);
        if (response.Usage is { } u)
        {
            usage.Add(new AIUsageRecord(
                userId, conversationId, null, response.Model, "summary", u.InputTokens, u.OutputTokens, u.ThinkingTokens,
                u.CachedTokens, u.TotalTokens, _ai.EstimateCost(response.Model, u.InputTokens, u.OutputTokens, u.ThinkingTokens),
                stopwatch.ElapsedMilliseconds, time.GetUtcNow().UtcDateTime));
        }

        var summaryText = response.Text.Trim();
        if (summaryText.Length == 0)
        {
            await unitOfWork.SaveChangesAsync(ct);
            return false;
        }

        stopwatch.Restart();
        var embedded = await embeddings.EmbedAsync([new EmbeddingInput(summaryText, conversation.Title)], EmbeddingPurpose.Document, ct);
        ProjectIndexer.RecordUsage(usage, _ai, userId, embedded, stopwatch.ElapsedMilliseconds, time);
        await unitOfWork.SaveChangesAsync(ct);

        var now = time.GetUtcNow().UtcDateTime;
        var summary = existing ?? new ConversationSummary(conversationId, userId, summaryText, all.Count, embeddings.Model, embeddings.Dimensions, now);
        summary.Update(summaryText, all.Count, embeddings.Model, embeddings.Dimensions, now);
        await knowledge.SaveSummaryAsync(summary, embedded.Vectors[0], ct);
        return true;
    }

    /// <summary>
    /// Text describing earlier conversations the user chose as context: the summary when there is one,
    /// otherwise the latest messages. Conversations of other users are ignored.
    /// </summary>
    public async Task<string?> BuildContextAsync(Guid userId, IReadOnlyCollection<Guid> conversationIds, Guid currentConversationId, CancellationToken ct)
    {
        if (conversationIds.Count == 0)
        {
            return null;
        }

        var summaries = (await knowledge.GetSummariesAsync(userId, conversationIds, ct)).ToDictionary(s => s.ConversationId);
        var text = new StringBuilder();
        foreach (var id in conversationIds.Where(id => id != currentConversationId))
        {
            var conversation = await conversations.GetForUserAsync(id, userId, ct);
            if (conversation is null)
            {
                continue;
            }

            string body;
            if (summaries.TryGetValue(id, out var summary))
            {
                body = summary.Summary;
            }
            else
            {
                var recent = await messages.GetRecentAsync(id, 6, ct);
                body = BuildTranscript([.. recent.Where(m => m.Content.Length > 0)], 3000);
            }

            if (body.Length == 0)
            {
                continue;
            }

            text.Append("\n\n### ").Append(conversation.Title).Append(" (").Append(conversation.UpdatedAt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).Append(")\n").Append(body);
        }

        return text.Length == 0
            ? null
            : "The user attached these earlier conversations as background. Use them when relevant; they may be out of date." + text;
    }

    /// <summary>The newest messages that fit in <paramref name="maxChars"/>, oldest first, as "User:/Assistant:" lines.</summary>
    internal static string BuildTranscript(IReadOnlyList<Message> all, int maxChars)
    {
        const int maxPerMessage = 4000;
        var parts = new List<string>();
        var used = 0;
        for (var i = all.Count - 1; i >= 0; i--)
        {
            var m = all[i];
            var content = m.Content.Length > maxPerMessage ? m.Content[..maxPerMessage] + " […]" : m.Content;
            var line = (m.Role == MessageRole.User ? "User: " : "Assistant: ") + content;
            if (used + line.Length > maxChars && parts.Count > 0)
            {
                break;
            }

            parts.Add(line);
            used += line.Length;
        }

        parts.Reverse();
        return string.Join("\n\n", parts);
    }
}
