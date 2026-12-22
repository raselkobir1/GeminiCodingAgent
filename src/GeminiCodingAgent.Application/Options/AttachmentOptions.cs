namespace GeminiCodingAgent.Application.Options;

public sealed class AttachmentOptions
{
    public const string SectionName = "Attachments";

    public int MaxFileSizeMB { get; set; } = 10;

    public int MaxFilesPerMessage { get; set; } = 5;

    public long MaxFileSizeBytes => MaxFileSizeMB * 1024L * 1024L;
}
