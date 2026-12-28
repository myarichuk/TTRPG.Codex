namespace Codex.Web.Services;

public static class InviteLinks
{
    /// <summary>The link a DM gives players. It uses <c>Codex:PublicUrl</c> when the host (the tray launcher)
    /// knows an address players can reach, because the DM's own browser is usually on <c>localhost</c>,
    /// which means nothing on a player's phone.</summary>
    public static string Build(string browserBaseUri, string? publicUrl, string inviteCode)
    {
        var root = string.IsNullOrWhiteSpace(publicUrl) ? browserBaseUri : publicUrl.Trim();
        return $"{root.TrimEnd('/')}/campaigns/join/{inviteCode}";
    }

    /// <summary>The link names this very computer (<c>localhost</c>), so nobody else can open it: Codex runs for one person, or was opened that way.</summary>
    public static bool OnlyHere(string link) => Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.IsLoopback;

    /// <summary>The one-time link that sets an account's new password (docs/SERVER_ACCESS_AND_VAULT.md 17), at the same address as
    /// <see cref="Build"/>.</summary>
    public static string BuildPasswordReset(string baseUri, string? publicUrl, string userId, string code) =>
        $"{(string.IsNullOrWhiteSpace(publicUrl) ? baseUri : publicUrl).TrimEnd('/')}/reset-password?user={Uri.EscapeDataString(userId)}&code={code}";

    /// <summary>The second link, for players who reach the host another way (<c>Codex:RemoteUrl</c>, the
    /// Tailscale address), or <c>null</c> when there is only one way in.</summary>
    public static string? BuildRemote(string? remoteUrl, string inviteCode) =>
        string.IsNullOrWhiteSpace(remoteUrl) ? null : Build("", remoteUrl, inviteCode);
}
