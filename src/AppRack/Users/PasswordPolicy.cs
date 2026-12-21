namespace AppRack.Users;

/// <summary>
/// Rules for a new password. A user who signs in with a password that breaks them (such as the first user's
/// admin / admin) must set a new one before using any app.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 12;
    public const int MaxLength = 128;

    public const string Description =
        "At least 12 characters with a lowercase letter, an uppercase letter and a digit, and without the username.";

    /// <summary>Why <paramref name="password"/> cannot be the password of <paramref name="username"/>, or <c>null</c> when it can.</summary>
    public static string? Problem(string? username, string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
        {
            return $"Password must have at least {MinLength} characters.";
        }

        if (password.Length > MaxLength)
        {
            return $"Password can have at most {MaxLength} characters.";
        }

        if (!password.Any(char.IsLower) || !password.Any(char.IsUpper) || !password.Any(char.IsDigit))
        {
            return "Password must contain a lowercase letter, an uppercase letter and a digit.";
        }

        if (!string.IsNullOrWhiteSpace(username) && password.Contains(username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return "Password must not contain the username.";
        }

        return null;
    }
}
