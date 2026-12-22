namespace GeminiCodingAgent.Application.Common;

/// <summary>Base type for expected errors that map to an HTTP problem response.</summary>
public abstract class AppException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class NotFoundException(string resource) : AppException($"{resource} was not found.");

public sealed class RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
    : AppException("One or more validation errors occurred.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;

    public static RequestValidationException For(string field, string error) =>
        new(new Dictionary<string, string[]> { [field] = [error] });
}

public sealed class ConflictException(string message, Exception? inner = null) : AppException(message, inner);

public sealed class AuthenticationFailedException() : AppException("Invalid username or password.");

/// <summary>The AI provider failed. The message is safe to show to the user and never contains secrets.</summary>
public sealed class AIProviderException(string message, int? statusCode = null, Exception? inner = null)
    : AppException(message)
{
    public int? StatusCode { get; } = statusCode;

    public Exception? Inner { get; } = inner;
}
