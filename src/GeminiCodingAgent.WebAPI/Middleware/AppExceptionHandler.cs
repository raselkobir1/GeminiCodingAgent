using GeminiCodingAgent.Application.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Middleware;

/// <summary>Maps application exceptions to RFC 7807 problem responses.</summary>
internal sealed partial class AppExceptionHandler(IProblemDetailsService problemDetails, ILogger<AppExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            // The client went away; there is nobody to answer.
            return true;
        }

        if (httpContext.Response.HasStarted)
        {
            LogAfterStart(logger, exception);
            return true;
        }

        ProblemDetails problem = exception switch
        {
            RequestValidationException v => new ValidationProblemDetails(v.Errors.ToDictionary(e => e.Key, e => e.Value))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = v.Message,
            },
            NotFoundException => new() { Status = StatusCodes.Status404NotFound, Title = exception.Message },
            PathAccessDeniedException denied => new()
            {
                Status = StatusCodes.Status403Forbidden,
                Title = denied.Message,
                Extensions = { ["reason"] = denied.Reason.ToString() },
            },
            ConflictException => new() { Status = StatusCodes.Status409Conflict, Title = exception.Message },
            AuthenticationFailedException => new() { Status = StatusCodes.Status401Unauthorized, Title = exception.Message },
            AIProviderException => new() { Status = StatusCodes.Status502BadGateway, Title = exception.Message },
            _ => new() { Status = StatusCodes.Status500InternalServerError, Title = "An unexpected error occurred." },
        };

        if (problem.Status == StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, exception);
        }

        httpContext.Response.StatusCode = problem.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception")]
    private static partial void LogUnhandled(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Exception after the response had started")]
    private static partial void LogAfterStart(ILogger logger, Exception exception);
}
