using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Oakhaven.AspNetCore;

public sealed class RequestDiagnostics(RequestDelegate next, ILogger<RequestDiagnostics> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var trace = context.TraceIdentifier;
        context.Response.Headers["X-Request-ID"] = trace;
        using var scope = logger.BeginScope("Request {TraceId}", trace);
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error)
        {
            logger.LogError("Request {TraceId} failed with {ErrorType}", trace, error.GetType().Name);
            if (context.Response.HasStarted)
            {
                context.Abort();
                return;
            }
            context.Response.Clear();
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["X-Request-ID"] = trace;
            await Results.Problem(statusCode: 500, title: "The request could not be completed.",
                extensions: new Dictionary<string, object?> { ["traceId"] = trace }).ExecuteAsync(context);
        }

        logger.LogInformation("{Method} {Endpoint} returned {StatusCode} for {TraceId}",
            context.Request.Method, context.GetEndpoint()?.DisplayName, context.Response.StatusCode, trace);
    }
}
