using Codex.Localization;
using Codex.Runtime;
using Microsoft.Extensions.Logging;

namespace Codex.Web.Services;

/// <summary>How a page sends a command to the live table. The loop rethrows a command's failure into the caller, and an exception escaping a Blazor handler ends
/// the whole circuit: a typo in the dice box, a database hiccup while saving a turn, or a table evicted between render and click would close the
/// page (D8). They become a message.</summary>
public static class TableSend
{
    /// <summary>Sends the command. <c>Done</c> says whether the table was changed, which it also was when only the store failed: a page goes on as after any other
    /// change then, and shows <c>Problem</c>, which is null when all went well.</summary>
    public static async Task<(bool Done, Flash? Problem)> TrySendAsync(this CampaignRuntime? live, IRuntimeCommand command, Localizer L, ILogger logger)
    {
        if (live == null) return (false, Flash.Error(L["Combat.TableClosed"]));
        try
        {
            await live.EnqueueAsync(command);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (ex is TableNotSavedException, Problem(ex, L, logger, command.GetType().Name));
        }
    }

    /// <summary>What to tell the person about a failed command.</summary>
    public static Flash Problem(Exception ex, Localizer L, ILogger logger, string command)
    {
        switch (ex)
        {
            case FormatException:
                // A mistyped dice expression. The parser's own sentence is English, for the log; the person reads it in their language.
                return Flash.Error(L["Combat.DiceUnreadable"]);
            case LocalizedException:
                // The user's own input; nothing for the log.
                return Flash.Error(L.Describe(ex));
            case TableClosedException or OperationCanceledException or ObjectDisposedException:
                return Flash.Error(L["Combat.TableClosed"]);
            case TableNotSavedException:
                // Done, and logged by the table with the store's error: asking for a retry would do it twice.
                return Flash.Error(L["Combat.NotSavedYet"]);
            default:
                logger.LogError(ex, "Runtime command {Command} failed.", command);
                return Flash.Error(L["Combat.CommandFailed"]);
        }
    }
}
