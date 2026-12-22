namespace Codex.Web;

/// <summary>
/// Opens the database before anything else uses it, and turns a failure into the one line the launcher shows. The database is the app: without it nothing
/// works, and an unhandled exception (a locked data folder, a second server, a missing runtime) would leave the user with a stack trace in a log.
/// </summary>
public static class StartupCheck
{
    /// <summary>The launcher shows what follows this to the user (ServerController.StartupProblemPrefix).</summary>
    private const string Prefix = "CODEX_STARTUP_ERROR: ";

    public static string Line(string problem) => Prefix + problem;

    /// <summary>Runs <paramref name="check"/> (a problem in plain words, or null), then <paramref name="open"/>, then <paramref name="use"/>, stopping at
    /// the first that fails. Returns the problem, null when there is none, and the exception behind it for the log.</summary>
    public static async Task<(string? Problem, Exception? Error)> RunAsync(Func<string?> check, Action open, Func<Task> use)
    {
        if (check() is { } unwritable) return (unwritable, null);
        try
        {
            open();
        }
        catch (Exception ex)
        {
            return (Tell("started", ex), ex);
        }

        try
        {
            await use();
        }
        catch (Exception ex)
        {
            return (Tell("read", ex), ex);
        }

        return (null, null);
    }

    private static string Tell(string what, Exception ex) => $"The database could not be {what}: {ex.GetBaseException().Message.Split('\n')[0].TrimEnd()}";
}
