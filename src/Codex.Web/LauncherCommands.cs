using System.Text.Json;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;

namespace Codex.Web;

/// <summary>
/// What the tray launcher may ask of the server it started, one line at a time over the server's standard input:
/// <c>&lt;number&gt; &lt;command&gt; [argument]</c>, answered on standard output by <c>CODEX_ANSWER: &lt;number&gt; &lt;answer&gt;</c>.
/// Only the program that started the server holds those two pipes, so this needs no address and no password. The launcher does not
/// reference this project: its <c>ServerController</c> writes the same words.
/// </summary>
public static class LauncherCommands
{
    public const string AnswerPrefix = "CODEX_ANSWER: ";

    /// <summary>Answers with a JSON list of the accounts whose password can be reset, admins first: none when only external sign-in is on.</summary>
    public const string ListAccounts = "list-accounts";

    /// <summary>With an account's id: answers with the local path of a new reset link, or nothing when there is no such account.</summary>
    public const string ResetPassword = "reset-password";

    /// <summary>Answers with the number of running tables.</summary>
    public const string LiveTables = "live-tables";

    /// <summary>Writes a backup now, before an update: answers <c>done</c>, or <c>failed</c> when it is not whole (the log says why).</summary>
    public const string BackUp = "back-up";

    /// <summary>The answer to a line, or null for one that is not a request.</summary>
    public static async Task<string?> AnswerAsync(string line, IUserRepository users, IConfiguration configuration,
        CampaignRuntimeManager? tables = null, BackupService? backups = null)
    {
        var parts = line.Trim().Split(' ', 3);
        if (parts.Length < 2 || !int.TryParse(parts[0], out var number)) return null;
        var localLogin = configuration.GetValue("Authentication:EnableLocalLogin", true);
        switch (parts[1])
        {
            case ListAccounts:
                var accounts = localLogin ? await users.ListAsync() : [];
                // The default encoder writes only ASCII, so a name survives whatever encoding the console has.
                return $"{AnswerPrefix}{number} " + JsonSerializer.Serialize(accounts
                    .Select(u => new { u.Id, Name = u.Username, Admin = u.Roles.Contains(UserRoles.ServerAdmin), Off = u.Status == AccountStatus.Disabled })
                    .OrderByDescending(u => u.Admin)
                    .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase));
            case ResetPassword when parts.Length == 3:
                var code = localLogin ? await PasswordResets.IssueAsync(users, parts[2], DateTime.UtcNow) : null;
                return $"{AnswerPrefix}{number} " + (code == null ? "" : InviteLinks.BuildPasswordReset("/", null, parts[2], code));
            case LiveTables when tables != null:
                return $"{AnswerPrefix}{number} {tables.LiveTables}";
            case BackUp when backups != null:
                return $"{AnswerPrefix}{number} " + (await backups.RunBeforeUpdateAsync(DateTime.UtcNow) ? "done" : "failed");
            default:
                return null;
        }
    }
}
