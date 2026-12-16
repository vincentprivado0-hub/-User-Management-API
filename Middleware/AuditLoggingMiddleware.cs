using System.Diagnostics;

namespace UserManagementAPI.Middleware;

public sealed class AuditLoggingMiddleware(
    RequestDelegate next,
    ILogger<AuditLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var stopwatch = Stopwatch.StartNew();
        var method = context.Request.Method;
        var path = context.Request.Path.Value ?? "/";

        logger.LogInformation("Incoming request: {Method} {Path}", method, path);

        await next(context);

        stopwatch.Stop();
        var statusCode = context.Response.StatusCode;

        logger.LogInformation(
            "Outgoing response: {Method} {Path} responded {StatusCode} in {ElapsedMs} ms",
            method,
            path,
            statusCode,
            stopwatch.ElapsedMilliseconds);
    }
}