namespace GeminiCodingAgent.Domain.Enums;

public enum AttachmentKind
{
    /// <summary>Source code or another text file; sent to the model as text.</summary>
    Text,

    /// <summary>PNG, JPEG or WebP image; sent as inline image data.</summary>
    Image,

    /// <summary>PDF document; sent as inline document data.</summary>
    Pdf,
}
