using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UserManagementAPI.Middleware;

public sealed class TokenAuthenticationMiddleware(
    RequestDelegate next,
    IConfiguration configuration,
    ILogger<TokenAuthenticationMiddleware> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;

        // Allow Swagger/OpenAPI docs in local development without requiring a token
        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var authHeader = context.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(authHeader) ||
            !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Missing or malformed Bearer token for {Method} {Path}",
                context.Request.Method, path);
            await RejectUnauthorizedAsync(context, "Missing or invalid Bearer token.");
            return;
        }

        var providedToken = authHeader["Bearer ".Length..].Trim();
        var configuredToken = configuration["Auth:ApiToken"] ?? "techhive-dev-token";

        if (!FixedTimeEquals(providedToken, configuredToken))
        {
            logger.LogWarning("Unauthorized token attempt for {Method} {Path}",
                context.Request.Method, path);
            await RejectUnauthorizedAsync(context, "Invalid authentication token.");
            return;
        }

        await next(context);
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length &&
               CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static async Task RejectUnauthorizedAsync(HttpContext context, string message)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";
        context.Response.Headers.WWWAuthenticate = "Bearer realm=\"TechHiveUserManagementAPI\"";

        await context.Response.WriteAsync(
            JsonSerializer.Serialize(new { error = message }, JsonOptions));
    }
}