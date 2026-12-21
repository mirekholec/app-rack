using AppRack.Auth;

namespace AppRack.Users;

/// <summary>
/// API of the Users mini app. Password hashes never leave the server. Every user can change their own password;
/// only the admin (the first user) can add users, delete them and change their passwords.
/// </summary>
public static class UsersEndpoints
{
    public static IEndpointRouteBuilder MapUsers(this IEndpointRouteBuilder endpoints)
    {
        var users = endpoints.MapGroup("/api/users").RequireAuthorization(AuthSetup.AppsPolicy);
        users.MapGet("", ListAsync);
        users.MapPost("", CreateAsync);
        users.MapPut("/{id:guid}/password", SetPasswordAsync);
        users.MapDelete("/{id:guid}", DeleteAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(UserStore store, CancellationToken cancellationToken)
    {
        var users = await store.ListAsync(cancellationToken);
        var adminId = await store.AdminIdAsync(cancellationToken);
        return Results.Ok(new UserListResponse([.. users.Select(user => ToResponse(user, user.Id == adminId))]));
    }

    private static async Task<IResult> CreateAsync(
        CreateUserRequest request,
        HttpContext context,
        UserStore store,
        CancellationToken cancellationToken)
    {
        if (!await store.IsAdminAsync(context.User.UserId(), cancellationToken))
        {
            return AdminOnly("add users");
        }

        var username = UserStore.NormalizeUsername(request.Username);
        if (username is null)
        {
            return Error("Username can contain only lowercase letters, digits, '.', '-' and '_' (at most 50 characters).");
        }

        if (!IsValidPassword(request.Password))
        {
            return Error($"Password must have at least {UserStore.MinPasswordLength} characters.");
        }

        if (await store.ExistsAsync(username, cancellationToken))
        {
            return Results.Conflict(new { message = $"User '{username}' already exists." });
        }

        var user = await store.AddAsync(username, request.Password!, cancellationToken);
        return Results.Created($"/api/users/{user.Id}", ToResponse(user, isAdmin: false));
    }

    private static async Task<IResult> SetPasswordAsync(
        Guid id,
        SetPasswordRequest request,
        HttpContext context,
        UserStore store,
        CancellationToken cancellationToken)
    {
        var callerId = context.User.UserId();
        if (id != callerId && !await store.IsAdminAsync(callerId, cancellationToken))
        {
            return AdminOnly("change the password of another user");
        }

        if (!IsValidPassword(request.Password))
        {
            return Error($"Password must have at least {UserStore.MinPasswordLength} characters.");
        }

        if (await store.FindAsync(id, cancellationToken) is not { } user)
        {
            return Results.NotFound();
        }

        await store.SetPasswordAsync(user, request.Password!, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(
        Guid id,
        HttpContext context,
        UserStore store,
        CancellationToken cancellationToken)
    {
        if (id == context.User.UserId())
        {
            return Error("You cannot delete yourself.");
        }

        if (!await store.IsAdminAsync(context.User.UserId(), cancellationToken))
        {
            return AdminOnly("delete users");
        }

        if (await store.FindAsync(id, cancellationToken) is not { } user)
        {
            return Results.NotFound();
        }

        if (await store.CountAsync(cancellationToken) <= 1)
        {
            return Error("The last user cannot be deleted.");
        }

        await store.DeleteAsync(user, cancellationToken);
        return Results.NoContent();
    }

    private static bool IsValidPassword(string? password) =>
        password is not null && password.Length >= UserStore.MinPasswordLength;

    private static IResult Error(string message) => Results.BadRequest(new { message });

    private static IResult AdminOnly(string action) =>
        Results.Json(new { message = $"Only the admin can {action}." }, statusCode: StatusCodes.Status403Forbidden);

    private static UserResponse ToResponse(Data.User user, bool isAdmin) =>
        new(user.Id, user.Username, new DateTimeOffset(user.Created, TimeSpan.Zero), isAdmin);
}

public sealed record CreateUserRequest(string? Username, string? Password);

public sealed record SetPasswordRequest(string? Password);

public sealed record UserResponse(Guid Id, string Username, DateTimeOffset Created, bool IsAdmin);

public sealed record UserListResponse(IReadOnlyList<UserResponse> Items);
