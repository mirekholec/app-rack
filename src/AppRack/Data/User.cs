namespace AppRack.Data;

/// <summary>A person who can sign in. Every user can use every mini app and the whole MCP server.</summary>
public sealed class User
{
    public Guid Id { get; set; }

    public required string Username { get; set; }

    /// <summary>Hash from ASP.NET Core <c>PasswordHasher</c>, never the password itself.</summary>
    public required string PasswordHash { get; set; }

    public DateTime Created { get; set; }
}
