using System.Collections.Concurrent;
using System.Net.Mail;
using UserManagementAPI.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

// 1. Error-handling middleware first
app.UseMiddleware<ExceptionHandlingMiddleware>();

// 2. Authentication middleware next
app.UseMiddleware<TokenAuthenticationMiddleware>();

// 3. Logging middleware last (captures final status code on response unwind)
app.UseMiddleware<AuditLoggingMiddleware>();

var users = new ConcurrentDictionary<int, User>();
var emailIndex = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
var nextId = 1;

bool TryAddUser(string fullName, string email, string department, string role, bool isActive, out User? created, out string? conflictMessage)
{
    created = null;
    conflictMessage = null;

    var normalizedEmail = NormalizeEmail(email);
    var id = Interlocked.Increment(ref nextId) - 1;

    if (!emailIndex.TryAdd(normalizedEmail, id))
    {
        conflictMessage = $"A user with email '{normalizedEmail}' already exists.";
        return false;
    }

    var record = new User(
        id,
        fullName.Trim(),
        normalizedEmail,
        NormalizeDepartment(department),
        role.Trim(),
        isActive
    );

    users[id] = record;
    created = record;
    return true;
}

void SeedUser(string fullName, string email, string department, string role)
{
    TryAddUser(fullName, email, department, role, true, out _, out _);
}

SeedUser("Maya Reyes", "maya.reyes@techhive.io", "HR", "HR Specialist");
SeedUser("Liam Cruz", "liam.cruz@techhive.io", "IT", "Systems Administrator");

// Optional test route to verify ExceptionHandlingMiddleware + AuditLoggingMiddleware
app.MapGet("/api/users/trigger-error", () =>
{
    throw new InvalidOperationException("Simulated failure for middleware verification.");
});

app.MapGet("/api/users", (string? department) =>
{
    IEnumerable<User> results = users.Values;

    if (!string.IsNullOrWhiteSpace(department))
    {
        var normalizedDept = NormalizeDepartment(department);
        results = results.Where(u =>
            string.Equals(u.Department, normalizedDept, StringComparison.OrdinalIgnoreCase));
    }

    return Results.Ok(results.OrderBy(u => u.Id).ToArray());
});

app.MapGet("/api/users/{id:int}", (int id) =>
{
    if (id <= 0)
    {
        return Results.BadRequest(new { message = "User ID must be a positive integer." });
    }

    return users.TryGetValue(id, out var user)
        ? Results.Ok(user)
        : Results.NotFound(new { message = $"User with ID {id} not found." });
});

app.MapPost("/api/users", (CreateUserRequest? request) =>
{
    if (request is null)
    {
        return Results.BadRequest(new { message = "Request body cannot be empty." });
    }

    var validationError = ValidateUserInput(
        request.FullName, request.Email, request.Department, request.Role);
    if (validationError is not null)
    {
        return Results.BadRequest(new { message = validationError });
    }

    if (!TryAddUser(
        request.FullName,
        request.Email,
        request.Department,
        request.Role,
        request.IsActive ?? true,
        out var created,
        out var conflictMessage))
    {
        return Results.Conflict(new { message = conflictMessage });
    }

    return Results.Created($"/api/users/{created!.Id}", created);
});

app.MapPut("/api/users/{id:int}", (int id, UpdateUserRequest? request) =>
{
    if (id <= 0)
    {
        return Results.BadRequest(new { message = "User ID must be a positive integer." });
    }

    if (request is null)
    {
        return Results.BadRequest(new { message = "Request body cannot be empty." });
    }

    if (!users.TryGetValue(id, out var existing))
    {
        return Results.NotFound(new { message = $"User with ID {id} not found." });
    }

    var validationError = ValidateUserInput(
        request.FullName, request.Email, request.Department, request.Role);
    if (validationError is not null)
    {
        return Results.BadRequest(new { message = validationError });
    }

    var newEmail = NormalizeEmail(request.Email);
    var oldEmail = existing.Email;

    if (!string.Equals(oldEmail, newEmail, StringComparison.OrdinalIgnoreCase))
    {
        if (!emailIndex.TryAdd(newEmail, id))
        {
            return Results.Conflict(new { message = $"Email '{newEmail}' is already assigned to another user." });
        }

        emailIndex.TryRemove(oldEmail, out _);
    }

    var updated = existing with
    {
        FullName = request.FullName.Trim(),
        Email = newEmail,
        Department = NormalizeDepartment(request.Department),
        Role = request.Role.Trim(),
        IsActive = request.IsActive ?? existing.IsActive
    };

    users[id] = updated;
    return Results.Ok(updated);
});

app.MapDelete("/api/users/{id:int}", (int id) =>
{
    if (id <= 0)
    {
        return Results.BadRequest(new { message = "User ID must be a positive integer." });
    }

    if (!users.TryRemove(id, out var removed))
    {
        return Results.NotFound(new { message = $"User with ID {id} not found." });
    }

    emailIndex.TryRemove(removed.Email, out _);
    return Results.NoContent();
});

static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

static string NormalizeDepartment(string department)
{
    var trimmed = department.Trim();
    return trimmed.Equals("hr", StringComparison.OrdinalIgnoreCase) ? "HR"
         : trimmed.Equals("it", StringComparison.OrdinalIgnoreCase) ? "IT"
         : trimmed;
}

static string? ValidateUserInput(string? fullName, string? email, string? department, string? role)
{
    if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length < 2)
        return "FullName is required and must be at least 2 characters.";

    if (string.IsNullOrWhiteSpace(email))
        return "Email is required.";

    try
    {
        var addr = new MailAddress(email.Trim());
        if (!string.Equals(addr.Address, email.Trim(), StringComparison.OrdinalIgnoreCase) || !addr.Host.Contains('.'))
            return "Email must be a valid address (for example, name@techhive.io).";
    }
    catch (FormatException)
    {
        return "Email format is invalid.";
    }

    if (string.IsNullOrWhiteSpace(department))
        return "Department is required (for example, HR or IT).";

    if (string.IsNullOrWhiteSpace(role))
        return "Role is required.";

    return null;
}

app.Run();

record User(
    int Id,
    string FullName,
    string Email,
    string Department,
    string Role,
    bool IsActive
);

record CreateUserRequest(
    string FullName,
    string Email,
    string Department,
    string Role,
    bool? IsActive
);

record UpdateUserRequest(
    string FullName,
    string Email,
    string Department,
    string Role,
    bool? IsActive
);