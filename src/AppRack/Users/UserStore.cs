using System.Text.RegularExpressions;
using AppRack.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AppRack.Users;

/// <summary>Users and their passwords. Passwords are stored only as hashes from <see cref="PasswordHasher{TUser}"/>.</summary>
public sealed partial class UserStore(
    AppDbContext db,
    TimeProvider time,
    ILogger<UserStore> logger)
{
    public const int MinPasswordLength = 8;

    private static readonly PasswordHasher<User> Hasher = new();

    /// <summary>Lowercase letters, digits, dot, dash and underscore; 1 to 50 characters.</summary>
    public static string? NormalizeUsername(string? username)
    {
        var normalized = username?.Trim().ToLowerInvariant();
        return normalized is not null && UsernamePattern().IsMatch(normalized) ? normalized : null;
    }

    public async Task EnsureFirstUserAsync(CancellationToken cancellationToken = default)
    {
        if (await db.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        await AddAsync(AppRackSettings.DefaultAdminUsername, AppRackSettings.DefaultAdminPassword, cancellationToken);
        logger.LogWarning(
            "Created user '{Username}' with the password '{Password}'. Change it in the Users app.",
            AppRackSettings.DefaultAdminUsername,
            AppRackSettings.DefaultAdminPassword);
    }

    /// <summary>The user with this name and password, otherwise <c>null</c>.</summary>
    public async Task<User?> VerifyAsync(string? username, string? password, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeUsername(username);
        if (normalized is null || string.IsNullOrEmpty(password))
        {
            return null;
        }

        var user = await db.Users.SingleOrDefaultAsync(user => user.Username == normalized, cancellationToken);
        if (user is null)
        {
            return null;
        }

        return Hasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed ? null : user;
    }

    public Task<User?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Users.SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<List<User>> ListAsync(CancellationToken cancellationToken = default) =>
        db.Users.OrderBy(user => user.Username).ToListAsync(cancellationToken);

    /// <summary>The admin is the first user ever created; only the admin manages other users.</summary>
    public async Task<bool> IsAdminAsync(Guid? id, CancellationToken cancellationToken = default) =>
        id is not null && await AdminIdAsync(cancellationToken) == id;

    public Task<Guid> AdminIdAsync(CancellationToken cancellationToken = default) =>
        db.Users.OrderBy(user => user.Created).ThenBy(user => user.Id).Select(user => user.Id).FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ExistsAsync(string username, CancellationToken cancellationToken = default) =>
        db.Users.AnyAsync(user => user.Username == username, cancellationToken);

    public Task<int> CountAsync(CancellationToken cancellationToken = default) =>
        db.Users.CountAsync(cancellationToken);

    /// <summary>Adds a user; <paramref name="username"/> must already be normalized.</summary>
    public async Task<User> AddAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = username,
            PasswordHash = string.Empty,
            Created = time.GetUtcNow().UtcDateTime
        };
        user.PasswordHash = Hasher.HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        return user;
    }

    public async Task SetPasswordAsync(User user, string password, CancellationToken cancellationToken = default)
    {
        user.PasswordHash = Hasher.HashPassword(user, password);
        db.Users.Update(user);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(User user, CancellationToken cancellationToken = default)
    {
        db.Users.Remove(user);
        await db.SaveChangesAsync(cancellationToken);
    }

    [GeneratedRegex("^[a-z0-9._-]{1,50}$")]
    private static partial Regex UsernamePattern();
}
