using System.Security.Cryptography;
using System.Text;
using Codex.Runtime;

namespace Codex.Persistence;

/// <summary>
/// One-time links to set a new password (docs/SERVER_ACCESS_AND_VAULT.md 17). There is no email here, so a link is made by an admin,
/// or at start-up by whoever runs the server (<c>Codex:ResetPassword</c>), and handed over by them. The account keeps only the code's
/// hash; the old password works until the link is used, and a newer link replaces an older one.
/// </summary>
public static class PasswordResets
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>A new code for the account, or null when there is no such account.</summary>
    public static async Task<string?> IssueAsync(IUserRepository users, string userId, DateTime now)
    {
        var code = InviteCodes.New();
        var reset = new PasswordReset { CodeHash = Hash(code), ExpiresAt = now + Lifetime };
        return await users.UpdateUserAsync(userId, stored => stored.PasswordReset = reset) == null ? null : code;
    }

    public static bool Admits(UserDocument? user, string? code, DateTime now) =>
        user?.PasswordReset is { } reset
        && reset.ExpiresAt > now
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(reset.CodeHash), Encoding.ASCII.GetBytes(Hash(InviteCodes.Clean(code))));

    /// <summary>Stores the new password if the code still admits, using the code up and ending every session signed in before. The code
    /// is checked inside the update, so of two uses at once only one wins. Null when the code does not admit.</summary>
    public static async Task<UserDocument?> RedeemAsync(IUserRepository users, string userId, string? code, string passwordHash, DateTime now)
    {
        var done = false;
        var user = await users.UpdateUserAsync(userId, stored =>
        {
            // Runs again on a collision, against what is stored then.
            done = Admits(stored, code, now);
            if (!done) return;
            stored.PasswordHash = passwordHash;
            stored.PasswordReset = null;
            stored.SignInStamp = Guid.NewGuid().ToString("N");
        });
        return done ? user : null;
    }

    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}
