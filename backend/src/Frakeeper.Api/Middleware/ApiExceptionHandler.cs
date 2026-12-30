using Frakeeper.Application;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Api.Middleware;

internal sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, code) = exception switch
        {
            LibraryError error => (error.Status, error.Code),
            DbUpdateConcurrencyException => (409, "versionConflict"),
            BadHttpRequestException bad => (bad.StatusCode, "invalidRequest"),
            UnauthorizedAccessException => (409, "inaccessible"),
            IOException => (409, "storageError"),
            _ => (500, "error")
        };
        if (status >= 500) logger.LogError("Request {Trace} failed ({Type})", context.TraceIdentifier, exception.GetType().Name);
        await Results.Problem(statusCode: status, title: code,
            extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(context);
        return true;
    }
}
