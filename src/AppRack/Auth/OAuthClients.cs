using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace AppRack.Auth;

/// <summary>An MCP client registered through dynamic client registration (RFC 7591).</summary>
public sealed record OAuthClient(string? Name, string[] RedirectUris, string AuthMethod);

/// <summary>
/// Registered OAuth clients without a database table: the client ID is the registration itself, encrypted with
/// ASP.NET Core Data Protection. A confidential client's secret is an HMAC of its ID. Clients therefore survive a
/// restart and nothing has to be cleaned up.
/// </summary>
public sealed class OAuthClients(IDataProtectionProvider dataProtection, SigningKey signingKey)
{
    public static readonly string[] AuthMethods = ["none", "client_secret_post", "client_secret_basic"];

    private readonly IDataProtector protector = dataProtection.CreateProtector("AppRack.OAuthClient");

    public (string ClientId, string? ClientSecret) Register(OAuthClient client)
    {
        var clientId = protector.Protect(JsonSerializer.Serialize(client));
        return (clientId, client.AuthMethod == "none" ? null : SecretFor(clientId));
    }

    public OAuthClient? Find(string? clientId)
    {
        if (string.IsNullOrEmpty(clientId))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<OAuthClient>(protector.Unprotect(clientId));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public bool IsValidSecret(string clientId, string? secret) =>
        secret is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(SecretFor(clientId)),
            Encoding.UTF8.GetBytes(secret));

    private string SecretFor(string clientId) =>
        WebEncoders.Base64UrlEncode(HMACSHA256.HashData(signingKey.Key.Key, Encoding.UTF8.GetBytes(clientId)));
}

/// <summary>A one-time authorization code waiting to be exchanged for a token at /token.</summary>
public sealed record AuthorizationCode(
    string ClientId,
    string RedirectUri,
    string CodeChallenge,
    string Resource,
    Guid UserId,
    DateTimeOffset ExpiresAt);

/// <summary>Authorization codes live only in memory for a few minutes; each can be redeemed once.</summary>
public sealed class OAuthCodes(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, AuthorizationCode> codes = new();

    public string Create(string clientId, string redirectUri, string codeChallenge, string resource, Guid userId)
    {
        foreach (var expired in codes.Where(entry => entry.Value.ExpiresAt <= time.GetUtcNow()))
        {
            codes.TryRemove(expired.Key, out _);
        }

        var code = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        codes[code] = new AuthorizationCode(clientId, redirectUri, codeChallenge, resource, userId, time.GetUtcNow() + Lifetime);
        return code;
    }

    public AuthorizationCode? Redeem(string? code) =>
        code is not null && codes.TryRemove(code, out var stored) && stored.ExpiresAt > time.GetUtcNow() ? stored : null;
}
