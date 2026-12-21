using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AppRack.Auth;

/// <summary>Issues the signed JWT access tokens that MCP clients send to /mcp.</summary>
public sealed class TokenService(SigningKey signingKey, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    public AccessToken Issue(Data.User user, string origin, string clientId)
    {
        var now = time.GetUtcNow();
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = origin,
            Audience = OAuthEndpoints.ResourceUrl(origin),
            Subject = new ClaimsIdentity(
            [
                new Claim(AuthSetup.SubjectClaim, user.Id.ToString()),
                new Claim(AuthSetup.NameClaim, user.Username),
                new Claim("client_id", clientId),
                new Claim("scope", OAuthEndpoints.Scope)
            ]),
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = (now + Lifetime).UtcDateTime,
            SigningCredentials = new SigningCredentials(signingKey.Key, SecurityAlgorithms.HmacSha256)
        });

        return new AccessToken(token, (int)Lifetime.TotalSeconds);
    }
}

public sealed record AccessToken(string Value, int ExpiresIn);
