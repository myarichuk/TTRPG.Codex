namespace Codex.Web;

/// <summary>What a new password must be: the sign-up form's and the setup's rule.</summary>
public static class PasswordRules
{
    /// <summary>The longest name a new account may have.</summary>
    public const int MaxUsernameLength = 64;

    /// <summary>The longest name the sign-in form looks up. Far above <see cref="MaxUsernameLength"/>, because accounts made before
    /// that limit must still sign in.</summary>
    public const int MaxSignInNameLength = 1024;

    /// <summary>The resource key of what is wrong with a username and password pair, or null when they will do.</summary>
    public static string? Problem(string? username, string? password, string? confirm)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password)) return "Page.Register.Required";
        if (username.Length > MaxUsernameLength || username.Any(char.IsControl)) return "Page.Register.BadName";
        if (password != confirm) return "Page.Register.Mismatch";
        if (password.Length < 8) return "Page.Register.TooShort";
        if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit)) return "Page.Register.Weak";
        return null;
    }
}
