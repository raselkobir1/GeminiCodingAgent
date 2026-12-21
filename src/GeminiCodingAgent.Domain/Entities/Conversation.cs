using GeminiCodingAgent.Domain.Common;

namespace GeminiCodingAgent.Domain.Entities;

public sealed class Conversation : Entity
{
    public const int MaxTitleLength = 200;

    private Conversation()
    {
    }

    public Conversation(Guid userId, string? title, DateTime createdAtUtc)
    {
        UserId = userId;
        Title = NormalizeTitle(title);
        HasCustomTitle = !string.IsNullOrWhiteSpace(title);
        CreatedAt = createdAtUtc;
        UpdatedAt = createdAtUtc;
    }

    public Guid UserId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    /// <summary>True once the user (or the app) has set a real title, so it is not auto-replaced.</summary>
    public bool HasCustomTitle { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public void Rename(string title, DateTime nowUtc)
    {
        Title = NormalizeTitle(title);
        HasCustomTitle = true;
        UpdatedAt = nowUtc;
    }

    /// <summary>Derives a title from the first user message unless a title was set explicitly.</summary>
    public void ApplyAutoTitle(string firstMessage)
    {
        if (HasCustomTitle)
        {
            return;
        }

        var singleLine = string.Join(' ', (firstMessage ?? string.Empty)
            .Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        const int autoTitleLength = 60;
        Title = NormalizeTitle(singleLine.Length <= autoTitleLength ? singleLine : singleLine[..autoTitleLength].TrimEnd() + "…");
        HasCustomTitle = true;
    }

    public void Touch(DateTime nowUtc) => UpdatedAt = nowUtc;

    private static string NormalizeTitle(string? title)
    {
        var trimmed = (title ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return "New conversation";
        }

        return trimmed.Length <= MaxTitleLength ? trimmed : trimmed[..MaxTitleLength];
    }
}
