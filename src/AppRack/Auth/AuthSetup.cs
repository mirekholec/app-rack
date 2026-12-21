using System.Security.Claims;
using System.Security.Cryptography;
using AppRack.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace AppRack.Auth;

/// <summary>
/// Two ways to sign in, both for users from the database:
/// a cookie for the browser (mini apps, /api, /docs) and an OAuth bearer token for MCP clients (/mcp).
/// </summary>
public static class AuthSetup
{
    public const string CookieScheme = "AppRack";
    public const string CookieName = "app_rack";
    public const string AppsPolicy = "Apps";
    public const string McpPolicy = "Mcp";

    /// <summary>Signed in, even when a new password is still required: only for setting that password.</summary>
    public const string PasswordChangePolicy = "PasswordChange";

    public const string LoginPath = "/login/";
    public const string PasswordChangePath = "/login/password/";

    /// <summary>Response header of a request refused until the user sets a new password; app-storage.js then opens that page.</summary>
    public const string PasswordChangeHeader = "X-Password-Change-Required";

    /// <summary>How long a remembered sign-in lasts without a visit; every visit renews it.</summary>
    public static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(30);

    public const string SubjectClaim = "sub";
    public const string NameClaim = "name";

    /// <summary>In the login cookie of a user who signed in with a password that breaks <see cref="PasswordPolicy"/>.</summary>
    public const string PasswordChangeClaim = "password_change";

    public static IServiceCollection AddAppRackAuthentication(this IServiceCollection services, AppRackSettings settings)
    {
        var signingKey = LoadSigningKey(settings);
        services.AddSingleton(signingKey);
        services.AddSingleton<TokenService>();
        services.AddSingleton<OAuthClients>();
        services.AddSingleton<OAuthCodes>();
        services.AddScoped<UserStore>();
        services.TryAddSingleton(TimeProvider.System);

        // Encrypts the login cookie and OAuth client IDs. Keys live in the data folder, so sign-ins survive a restart.
        services.AddDataProtection()
            .SetApplicationName("AppRack")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(settings.DataDirectory, "keys")));

        services
            .AddAuthentication(CookieScheme)
            .AddCookie(CookieScheme, options =>
            {
                options.Cookie.Name = CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = CookieLifetime;
                options.SlidingExpiration = true;
                options.Events = new CookieAuthenticationEvents
                {
                    // The API answers 401; app-storage.js then redirects the browser to the login page.
                    OnRedirectToLogin = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    },
                    OnRedirectToAccessDenied = async context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        if (context.HttpContext.User.MustChangePassword())
                        {
                            context.Response.Headers[PasswordChangeHeader] = "1";
                            await context.Response.WriteAsJsonAsync(new { message = "Set a new password first." });
                        }
                    },
                    // A deleted user loses access immediately, not when the cookie expires.
                    OnValidatePrincipal = async context =>
                    {
                        if (!await UserStillExistsAsync(context.HttpContext, context.Principal))
                        {
                            context.RejectPrincipal();
                            await context.HttpContext.SignOutAsync(CookieScheme);
                        }
                    }
                };
            })
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    // Issuer and audience depend on the public address, so OnTokenValidated checks them per request.
                    ValidateIssuer = false,
                    ValidateAudience = false,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey.Key,
                    NameClaimType = NameClaim,
                    ClockSkew = TimeSpan.FromMinutes(1)
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var origin = context.HttpContext.RequestServices.GetRequiredService<AppRackSettings>().PublicOrigin(context.Request);
                        var principal = context.Principal;
                        if (principal?.FindFirstValue("iss") != origin
                            || principal.FindFirstValue("aud") != OAuthEndpoints.ResourceUrl(origin)
                            || !await UserStillExistsAsync(context.HttpContext, principal))
                        {
                            context.Fail("Token was issued for another server or user.");
                        }
                    },
                    // Tells the MCP client where to start the OAuth flow (MCP authorization spec).
                    OnChallenge = context =>
                    {
                        context.HandleResponse();
                        var origin = context.HttpContext.RequestServices.GetRequiredService<AppRackSettings>().PublicOrigin(context.Request);
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{OAuthEndpoints.ResourceMetadataUrl(origin)}\"";
                        return Task.CompletedTask;
                    }
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(AppsPolicy, policy => policy
                .AddAuthenticationSchemes(CookieScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => !context.User.MustChangePassword()))
            .AddPolicy(PasswordChangePolicy, policy => policy.AddAuthenticationSchemes(CookieScheme).RequireAuthenticatedUser())
            .AddPolicy(McpPolicy, policy => policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser());

        return services;
    }

    /// <param name="mustChangePassword">The user signed in with a weak password and can only set a new one.</param>
    public static ClaimsPrincipal CreatePrincipal(Data.User user, bool mustChangePassword = false)
    {
        List<Claim> claims = [new(SubjectClaim, user.Id.ToString()), new(NameClaim, user.Username)];
        if (mustChangePassword)
        {
            claims.Add(new Claim(PasswordChangeClaim, "1"));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieScheme, NameClaim, "role"));
    }

    public static bool MustChangePassword(this ClaimsPrincipal principal) => principal.HasClaim(claim => claim.Type == PasswordChangeClaim);

    public static Guid? UserId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(SubjectClaim), out var id) ? id : null;

    private static async Task<bool> UserStillExistsAsync(HttpContext context, ClaimsPrincipal? principal)
    {
        if (principal?.UserId() is not { } id)
        {
            return false;
        }

        var users = context.RequestServices.GetRequiredService<UserStore>();
        return await users.FindAsync(id, context.RequestAborted) is not null;
    }

    // The key that signs MCP access tokens. Generated on first start and kept in the data folder.
    private static SigningKey LoadSigningKey(AppRackSettings settings)
    {
        var path = Path.Combine(settings.DataDirectory, "token-signing.key");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
        }

        return new SigningKey(new SymmetricSecurityKey(Convert.FromBase64String(File.ReadAllText(path).Trim())));
    }
}

public sealed record SigningKey(SymmetricSecurityKey Key);
