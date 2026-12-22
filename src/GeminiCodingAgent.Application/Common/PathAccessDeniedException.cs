namespace GeminiCodingAgent.Application.Common;

public enum PathDenialReason
{
    InvalidPath,
    AbsolutePath,
    Traversal,
    OutsideWorkspace,
    Link,
    ExcludedDirectory,
    SecretFile,
    FileTypeNotAllowed,
    TooLarge,
    Binary,
}

/// <summary>A file or folder access was refused by the workspace security rules (spec §6.3.2).</summary>
public sealed class PathAccessDeniedException(PathDenialReason reason, string message) : AppException(message)
{
    public PathDenialReason Reason { get; } = reason;
}
