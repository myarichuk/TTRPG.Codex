namespace Codex.Web.Services;

/// <summary>Telling a later version from an earlier one: of the app, and of a game system.</summary>
public static class Versions
{
    /// <summary>Whether <paramref name="offered"/> is a later version than <paramref name="installed"/>. Versions that are not
    /// numbers are told apart only by being different.</summary>
    public static bool IsNewer(string offered, string installed)
    {
        static bool Parse(string text, out Version version, out string pre)
        {
            var core = text.Split('+')[0];
            var dash = core.IndexOf('-');
            pre = dash < 0 ? string.Empty : core[(dash + 1)..];
            return Version.TryParse(dash < 0 ? core : core[..dash], out version!);
        }

        if (Parse(offered, out var a, out var preA) && Parse(installed, out var b, out var preB))
        {
            if (a != b) return a > b;
            // The same numbers: a final release is later than its pre-releases, never the other way round.
            if (preA.Length == 0 || preB.Length == 0) return preA.Length == 0 && preB.Length > 0;
            return string.CompareOrdinal(preA, preB) > 0;
        }

        return !string.Equals(offered, installed, StringComparison.Ordinal);
    }
}
