using AppRack.Users;
using Microsoft.AspNetCore.Authentication;

namespace AppRack.Auth;

/// <summary>
/// Browser sign-in. The form is the static page wwwroot/login/index.html; it posts here.
/// </summary>
public static class LoginEndpoints
{
    public static IEndpointRouteBuilder MapLogin(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/login", LoginAsync).DisableAntiforgery();
        endpoints.MapPost("/logout", (Delegate)LogoutAsync).DisableAntiforgery();
        endpoints.MapGet("/api/me", Me).RequireAuthorization(AuthSetup.AppsPolicy);
        return endpoints;
    }

    private static async Task<IResult> LoginAsync(HttpContext context, UserStore users)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var returnUrl = LocalUrlOrHome(form["returnUrl"]);
        var user = await users.VerifyAsync(form["username"], form["password"], context.RequestAborted);
        if (user is null)
        {
            return Results.Redirect(LoginUrl(returnUrl, failed: true));
        }

        // Remember me: the cookie outlives the browser session (AuthSetup.CookieLifetime, renewed while in use).
        // Without it, the browser drops the cookie when it closes.
        var remember = form["remember"] == "true";
        await context.SignInAsync(AuthSetup.CookieScheme, AuthSetup.CreatePrincipal(user), new AuthenticationProperties { IsPersistent = remember });
        return Results.Redirect(returnUrl);
    }

    private static async Task<IResult> LogoutAsync(HttpContext context)
    {
        await context.SignOutAsync(AuthSetup.CookieScheme);
        return Results.Redirect(AuthSetup.LoginPath);
    }

    private static async Task<IResult> Me(HttpContext context, UserStore users)
    {
        var id = context.User.UserId()!.Value;
        return Results.Ok(new CurrentUser(id, context.User.Identity!.Name!, await users.IsAdminAsync(id, context.RequestAborted)));
    }

    /// <summary>Login page that returns to <paramref name="returnUrl"/> after a successful sign-in.</summary>
    public static string LoginUrl(string returnUrl, bool failed = false)
    {
        var query = QueryString.Create("returnUrl", returnUrl);
        return AuthSetup.LoginPath + (failed ? query.Add("error", "1") : query);
    }

    // Only a path on this server, so the login form cannot send the user to another site.
    private static string LocalUrlOrHome(string? url) =>
        url is { Length: > 0 } && url[0] == '/' && !url.StartsWith("//") && !url.StartsWith("/\\") ? url : "/";
}

public sealed record CurrentUser(Guid Id, string Username, bool IsAdmin);
