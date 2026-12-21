using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Chat;
using GeminiCodingAgent.Application.Features.Conversations;
using GeminiCodingAgent.WebAPI.Extensions;
using GeminiCodingAgent.WebAPI.Streaming;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

[ApiController]
[Route("api/conversations")]
public sealed class ConversationsController(ConversationManager conversations, ChatManager chat) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ConversationDto>> Create(CreateConversationRequest request, CancellationToken ct)
    {
        var created = await conversations.CreateAsync(User.GetUserId(), request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpGet]
    public Task<PagedResult<ConversationDto>> List(
        [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int pageSize = 30, CancellationToken ct = default) =>
        conversations.ListAsync(User.GetUserId(), search, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<ConversationDto> Get(Guid id, CancellationToken ct) => conversations.GetAsync(User.GetUserId(), id, ct);

    [HttpPatch("{id:guid}")]
    public Task<ConversationDto> Rename(Guid id, RenameConversationRequest request, CancellationToken ct) =>
        conversations.RenameAsync(User.GetUserId(), id, request, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await conversations.DeleteAsync(User.GetUserId(), id, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/messages")]
    public Task<IReadOnlyList<MessageDto>> GetMessages(Guid id, CancellationToken ct) =>
        conversations.GetMessagesAsync(User.GetUserId(), id, ct);

    /// <summary>
    /// Sends a message and streams the answer as Server-Sent Events:
    /// message-start, text-delta (repeated), usage, message-end, and error on failure.
    /// </summary>
    [HttpPost("{id:guid}/messages")]
    [Produces("text/event-stream")]
    public async Task SendMessage(Guid id, SendMessageRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();

        // Validation and "not found" errors are thrown here, before the stream starts, as normal problem responses.
        var turn = await chat.StartTurnAsync(userId, id, request, ct);

        await using var sse = SseWriter.Start(Response);
        await foreach (var evt in chat.StreamReplyAsync(userId, turn, ct))
        {
            await sse.WriteEventAsync(EventName(evt), evt);
        }
    }

    private static string EventName(ChatStreamEvent evt) => evt switch
    {
        MessageStartedEvent => "message-start",
        TextDeltaEvent => "text-delta",
        UsageEvent => "usage",
        MessageCompletedEvent => "message-end",
        ChatErrorEvent => "error",
        _ => throw new ArgumentOutOfRangeException(nameof(evt), evt.GetType().Name, "Unknown chat event."),
    };
}
