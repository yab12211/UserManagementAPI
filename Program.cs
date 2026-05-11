using System.Collections.Concurrent;
using System.Net.Mail;

const string DefaultApiToken = "techhive-secure-token";

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseMiddleware<ErrorHandlingMiddleware>();
app.UseMiddleware<TokenAuthenticationMiddleware>(DefaultApiToken);
app.UseMiddleware<RequestResponseLoggingMiddleware>();

if (!string.IsNullOrWhiteSpace(app.Configuration["HTTPS_PORT"]))
{
    app.UseHttpsRedirection();
}

var users = new ConcurrentDictionary<int, User>();
var nextId = 2;

users.TryAdd(1, new User(1, "Amina Hassan", "amina.hassan@techhive.local", "HR Specialist", true));
users.TryAdd(2, new User(2, "Noah Carter", "noah.carter@techhive.local", "IT Administrator", true));

var userEndpoints = app.MapGroup("/api/users")
    .WithTags("Users");

userEndpoints.MapGet("/", () =>
{
    var userList = users.Values
        .OrderBy(user => user.Id)
        .ToArray();

    return Results.Ok(userList);
})
.WithName("GetUsers")
.WithSummary("Retrieve all users.");

userEndpoints.MapGet("/{id:int}", (int id) =>
{
    var idError = ValidateId(id);
    if (idError is not null)
    {
        return Results.BadRequest(idError);
    }

    return users.TryGetValue(id, out var user)
        ? Results.Ok(user)
        : Results.NotFound(new ApiError($"User with ID {id} was not found."));
})
.WithName("GetUserById")
.WithSummary("Retrieve a user by ID.");

userEndpoints.MapPost("/", (CreateUserRequest request) =>
{
    var validationError = ValidateUserRequest(request.Name, request.Email, request.Department);
    if (validationError is not null)
    {
        return Results.BadRequest(validationError);
    }

    var normalizedEmail = request.Email!.Trim().ToLowerInvariant();
    if (users.Values.Any(user => string.Equals(user.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)))
    {
        return Results.Conflict(new ApiError("A user with this email already exists."));
    }

    var id = Interlocked.Increment(ref nextId);
    var user = new User(id, request.Name!.Trim(), normalizedEmail, request.Department!.Trim(), request.IsActive);

    users[id] = user;

    return Results.Created($"/api/users/{id}", user);
})
.WithName("CreateUser")
.WithSummary("Add a new user.");

userEndpoints.MapPut("/{id:int}", (int id, UpdateUserRequest request) =>
{
    var idError = ValidateId(id);
    if (idError is not null)
    {
        return Results.BadRequest(idError);
    }

    if (!users.ContainsKey(id))
    {
        return Results.NotFound(new ApiError($"User with ID {id} was not found."));
    }

    var validationError = ValidateUserRequest(request.Name, request.Email, request.Department);
    if (validationError is not null)
    {
        return Results.BadRequest(validationError);
    }

    var normalizedEmail = request.Email!.Trim().ToLowerInvariant();
    if (users.Values.Any(user => user.Id != id && string.Equals(user.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)))
    {
        return Results.Conflict(new ApiError("A different user with this email already exists."));
    }

    var updatedUser = new User(id, request.Name!.Trim(), normalizedEmail, request.Department!.Trim(), request.IsActive);
    users[id] = updatedUser;

    return Results.Ok(updatedUser);
})
.WithName("UpdateUser")
.WithSummary("Update an existing user's details.");

userEndpoints.MapDelete("/{id:int}", (int id) =>
{
    var idError = ValidateId(id);
    if (idError is not null)
    {
        return Results.BadRequest(idError);
    }

    return users.TryRemove(id, out _)
        ? Results.NoContent()
        : Results.NotFound(new ApiError($"User with ID {id} was not found."));
})
.WithName("DeleteUser")
.WithSummary("Remove a user by ID.");

app.MapGet("/api/test/error", () =>
{
    throw new InvalidOperationException("Intentional middleware test exception.");
})
.WithTags("Diagnostics")
.WithName("TriggerError")
.WithSummary("Trigger an exception to validate error-handling middleware.");

app.Run();

static ApiError? ValidateId(int id)
{
    return id > 0 ? null : new ApiError("User ID must be greater than zero.");
}

static ApiError? ValidateUserRequest(string? name, string? email, string? department)
{
    if (string.IsNullOrWhiteSpace(name))
    {
        return new ApiError("Name is required.");
    }

    if (name.Trim().Length > 100)
    {
        return new ApiError("Name must be 100 characters or fewer.");
    }

    if (string.IsNullOrWhiteSpace(email) || !IsValidEmail(email))
    {
        return new ApiError("A valid email address is required.");
    }

    if (email.Trim().Length > 254)
    {
        return new ApiError("Email must be 254 characters or fewer.");
    }

    if (string.IsNullOrWhiteSpace(department))
    {
        return new ApiError("Department is required.");
    }

    if (department.Trim().Length > 100)
    {
        return new ApiError("Department must be 100 characters or fewer.");
    }

    return null;
}

static bool IsValidEmail(string email)
{
    try
    {
        var address = new MailAddress(email.Trim());
        return string.Equals(address.Address, email.Trim(), StringComparison.OrdinalIgnoreCase);
    }
    catch
    {
        return false;
    }
}

sealed class ErrorHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorHandlingMiddleware> _logger;

    public ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unhandled exception while processing {Method} {Path}.", context.Request.Method, context.Request.Path);

            if (!context.Response.HasStarted)
            {
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(new ErrorResponse("Internal server error."));
            }
        }
    }
}

sealed class TokenAuthenticationMiddleware
{
    private const string AuthorizationPrefix = "Bearer ";
    private readonly RequestDelegate _next;
    private readonly string _validToken;

    public TokenAuthenticationMiddleware(RequestDelegate next, string validToken)
    {
        _next = next;
        _validToken = validToken;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsPublicEndpoint(context.Request.Path))
        {
            await _next(context);
            return;
        }

        var authorizationHeader = context.Request.Headers.Authorization.ToString();
        var token = authorizationHeader.StartsWith(AuthorizationPrefix, StringComparison.OrdinalIgnoreCase)
            ? authorizationHeader[AuthorizationPrefix.Length..].Trim()
            : string.Empty;

        if (!string.Equals(token, _validToken, StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new ErrorResponse("Unauthorized."));
            return;
        }

        await _next(context);
    }

    private static bool IsPublicEndpoint(PathString path)
    {
        return path.StartsWithSegments("/openapi") ||
            path.StartsWithSegments("/swagger") ||
            path.StartsWithSegments("/favicon.ico");
    }
}

sealed class RequestResponseLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RequestResponseLoggingMiddleware> _logger;

    public RequestResponseLoggingMiddleware(RequestDelegate next, ILogger<RequestResponseLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        _logger.LogInformation("Incoming request: {Method} {Path}", context.Request.Method, context.Request.Path);

        await _next(context);

        _logger.LogInformation("Outgoing response: {Method} {Path} {StatusCode}", context.Request.Method, context.Request.Path, context.Response.StatusCode);
    }
}

record User(int Id, string Name, string Email, string Department, bool IsActive);

record CreateUserRequest(string? Name, string? Email, string? Department, bool IsActive = true);

record UpdateUserRequest(string? Name, string? Email, string? Department, bool IsActive);

record ApiError(string Message);

record ErrorResponse(string Error);