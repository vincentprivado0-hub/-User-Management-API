using System.Text.Json;

namespace UserManagementAPI.Middleware;

public sealed class ExceptionHandlingMiddleware(
    RequestDelegate next,
    ILogger<ExceptionHandlingMiddleware> logger,
    IHostEnvironment environment)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (BadHttpRequestException ex)
        {
            logger.LogWarning(ex, "Bad HTTP request on {Method} {Path}",
                context.Request.Method, context.Request.Path);

            await WriteErrorResponseAsync(
                context,
                StatusCodes.Status400BadRequest,
                "Invalid request payload.",
                environment.IsDevelopment() ? ex.Message : null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception on {Method} {Path}",
                context.Request.Method, context.Request.Path);

            await WriteErrorResponseAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "Internal server error.",
                environment.IsDevelopment() ? ex.Message : null);
        }
    }

    private static async Task WriteErrorResponseAsync(
        HttpContext context,
        int statusCode,
        string error,
        string? detail)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";

        var payload = detail is null
            ? new { error }
            : new { error, detail };

        await context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
    }
}