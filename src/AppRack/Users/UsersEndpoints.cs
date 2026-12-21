using AppRack.Auth;

namespace AppRack.Users;

/// <summary>API of the Users mini app. Password hashes never leave the server.</summary>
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
        return Results.Ok(new UserListResponse([.. users.Select(user => new UserResponse(
            user.Id,
            user.Username,
            new DateTimeOffset(user.Created, TimeSpan.Zero)))]));
    }

    private static async Task<IResult> CreateAsync(CreateUserRequest request, UserStore store, CancellationToken cancellationToken)
    {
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
        return Results.Created(
            $"/api/users/{user.Id}",
            new UserResponse(user.Id, user.Username, new DateTimeOffset(user.Created, TimeSpan.Zero)));
    }

    private static async Task<IResult> SetPasswordAsync(
        Guid id,
        SetPasswordRequest request,
        UserStore store,
        CancellationToken cancellationToken)
    {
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
}

public sealed record CreateUserRequest(string? Username, string? Password);

public sealed record SetPasswordRequest(string? Password);

public sealed record UserResponse(Guid Id, string Username, DateTimeOffset Created);

public sealed record UserListResponse(IReadOnlyList<UserResponse> Items);
