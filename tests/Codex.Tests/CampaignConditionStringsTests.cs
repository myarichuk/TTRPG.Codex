using System.Text.RegularExpressions;
using Codex.Localization;
using Codex.Rules;

namespace Codex.Tests;

/// <summary>
/// CC7 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (5.3): the checks' problems are said in the reader's language, through <c>Wizard.Condition.*</c> keys. The English resource text of each is
/// the English <see cref="CampaignConditionProblems.Formats"/> says (so a problem reads the same wherever it is shown), and every key is in every language.
/// </summary>
public class CampaignConditionStringsTests
{
    private static readonly object?[] Args = { "Aa", 5, "Cc" };

    public static IEnumerable<object[]> Keys() => CampaignConditionProblems.Formats.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(Keys))]
    public void TheEnglishResource_SaysWhatTheCheckSays(string key)
    {
        var english = Localizer.For("en");
        Assert.Equal(CampaignConditionProblems.English(key, Args), english.Get(key, Args));
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void EveryProblemKey_IsTranslated_InRussianAndHebrew(string key)
    {
        var english = Localizer.For("en").Get(key, Args);
        foreach (var culture in new[] { "ru", "he" })
        {
            var said = Localizer.For(culture).Get(key, Args);
            Assert.NotEqual(key, said);
            Assert.False(string.IsNullOrWhiteSpace(said));
            // Not left in English (the loader's own text is the one key that passes its argument through).
            if (key != CampaignConditionProblems.Loader) Assert.NotEqual(english, said);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    [InlineData("he")]
    public void TheRefusalForRetiredHolders_NamesBothLists_InEveryLanguage(string culture)
    {
        var said = Localizer.For(culture).Get(Codex.Web.Services.CampaignConditionsService.HeldRetiredKey, "ZQX0", "ZQX1");

        Assert.NotEqual(Codex.Web.Services.CampaignConditionsService.HeldRetiredKey, said);
        Assert.Contains("ZQX0", said);
        Assert.Contains("ZQX1", said);
    }

    [Fact]
    public void TheEndingNoteOfAChip_IsStyledLikeItsReason()
    {
        var css = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "src/Codex.Web/wwwroot/app.css"));

        Assert.Matches(@"\.cond-reason,\s*\.cond-ending\s*\{", css);
    }

    // ---- Every key the campaign-condition code uses ----

    /// <summary>The files CC1 to CC9 wrote or changed that say things to a reader, with the services the world builder says its checks through.</summary>
    private static readonly string[] Files =
    {
        "src/Codex.Web/Components/Shared/TableCommandPanel.razor",
        "src/Codex.Web/Components/Shared/ConditionCard.razor",
        "src/Codex.Web/Components/Shared/ConditionWords.cs",
        "src/Codex.Web/Components/Shared/ConditionLines.cs",
        "src/Codex.Web/Components/Shared/ConditionStepForm.razor",
        "src/Codex.Web/Components/Shared/GrantModifierCells.razor",
        "src/Codex.Web/Components/Shared/HomebrewWizard.razor",
        "src/Codex.Web/Components/Shared/EntryDetail.razor",
        "src/Codex.Web/Components/Shared/LibraryBrowser.razor",
        "src/Codex.Web/Components/Shared/ConditionListField.razor",
        "src/Codex.Web/Components/Shared/CombatConsole.razor",
        "src/Codex.Web/Components/Shared/SheetConditionList.razor",
        "src/Codex.Web/Components/Shared/TableCard.razor",
        "src/Codex.Web/Components/Shared/InitiativeRow.razor",
        "src/Codex.Web/Components/Campaign/WorldProposalPanel.razor",
        "src/Codex.Web/Components/Campaign/WorldSection.razor",
        "src/Codex.Web/Components/Campaign/EncounterEditor.razor",
        "src/Codex.Web/Components/Pages/ActorSheet.razor",
        "src/Codex.Web/Components/Pages/ActorSheet.Conditions.cs",
        "src/Codex.Web/Components/Pages/ActorSheet.LevelUp.cs",
        "src/Codex.Web/Components/Pages/ActorSheet.Moments.cs",
        "src/Codex.Web/Components/Pages/ActorSheet.Rolls.cs",
        "src/Codex.Web/Components/Pages/ActorSheet.Storage.cs",
        "src/Codex.Web/Services/CampaignConditionsService.cs",
        "src/Codex.Web/Services/WorldBuilderService.cs",
        "src/Codex.Web/Services/WorldBuilderService.Checking.cs",
        "src/Codex.Web/Services/WorldBuilderService.Encounters.cs",
        "src/Codex.Web/Services/WorldBuilderService.Issues.cs",
        "src/Codex.Web/Services/WorldBuilderService.Reading.cs",
        "src/Codex.Web/Services/WorldBuilderService.Saving.cs",
        "src/Codex.Web/Services/WorldChat.Proposal.cs",
        "src/Codex.Web/Services/EventTerms.cs",
        "src/Codex.Web/Services/ConditionLists.cs",
        "src/Codex.Web/Components/Campaign/LibrarySection.razor",
    };

    /// <summary>The quoted starts of keys the files above hold on purpose (a <c>StartsWith</c> test, a prefix a key is built from): each is the front of keys that exist. Any other quoted text that
    /// reads as a key and is not one is a key missing from the resources, and the test below fails on it.</summary>
    private static readonly HashSet<string> KnownPrefixes = new(StringComparer.Ordinal)
    {
        "Actor.Rule.Inc", // ActorSheet: a StartsWith test on the rule violation's key
    };

    /// <summary>The files whose log lines are <c>EventMessage.Of("Status.UntilMoment", ...)</c>: the key is the resource's without its <c>Event.</c> area.</summary>
    private static readonly string[] EventFiles =
    {
        "src/Codex.Runtime/Runtime/RuntimeCommands.cs",
        "src/Codex.Runtime/Runtime/TableRules.cs",
        "src/Codex.Runtime/Runtime/CampaignRuntimeManager.cs",
    };

    /// <summary>A quoted resource key anywhere in the file, not only the first one in <c>L[...]</c>: a ternary's second key, a key passed to a helper, a constant. A string that ends
    /// at a dot is a prefix a key is built from, and is left to the code that builds it.</summary>
    private static IEnumerable<(string File, string Key)> UsedKeys()
    {
        var keys = Localizer.Keys("en");
        var areas = keys.Select(k => k[..k.IndexOf('.')]).ToHashSet(StringComparer.Ordinal);
        // Only a listed start of keys (KnownPrefixes) is left out; a missing key never is, even when it happens to be the front of another.
        var literal = new Regex("\"(?<key>[A-Z][A-Za-z0-9]*(?:\\.[A-Za-z0-9]+)+)\"");
        foreach (var file in Files)
        {
            foreach (Match m in literal.Matches(File.ReadAllText(Path.Combine(TestPaths.RepoRoot, file))))
            {
                var key = m.Groups["key"].Value;
                if (areas.Contains(key[..key.IndexOf('.')]) && !KnownPrefixes.Contains(key)) yield return (file, key);
            }
        }

        // The key of a log line is the first argument: every quoted key in it, so a ternary's two branches are both read.
        var events = new Regex("EventMessage\\.Of\\((?<first>[^,;]+),");
        // A key has its area and a name ("Damage.Resisted"); a quoted word with no dot is a comparison ("resisted"), not a key.
        var quoted = new Regex("\"(?<key>[A-Z][A-Za-z0-9]*(?:\\.[A-Za-z0-9]+)+)\"");
        foreach (var file in EventFiles)
        {
            foreach (Match m in events.Matches(File.ReadAllText(Path.Combine(TestPaths.RepoRoot, file))))
            {
                foreach (Match q in quoted.Matches(m.Groups["first"].Value)) yield return (file, "Event." + q.Groups["key"].Value);
            }
        }
    }

    [Fact]
    public void EveryKeyTheCampaignConditionCodeUses_IsInEveryLanguage()
    {
        var used = UsedKeys().Distinct().ToList();
        Assert.True(used.Count > 300, $"only {used.Count} keys found: the scan is not reading the files");

        var missing = new List<string>();
        foreach (var language in SupportedCultures.Tags)
        {
            var defined = Localizer.Keys(language).ToHashSet(StringComparer.Ordinal);
            missing.AddRange(used.Where(u => !defined.Contains(u.Key)).Select(u => $"{language}: {u.Key} ({u.File})"));
        }

        Assert.True(missing.Count == 0, string.Join("; ", missing));
    }

    [Fact]
    public void EveryKeyTheCampaignConditionCodeUses_IsSaidInRussianAndHebrew_NotLeftInEnglish()
    {
        var english = Localizer.For("en");
        var left = new List<string>();
        foreach (var key in UsedKeys().Select(u => u.Key).Distinct())
        {
            var source = english.Get(key);
            // A message with no word of its own (a number, a placeholder, a unit symbol) reads the same in every language.
            if (!Regex.IsMatch(Regex.Replace(source, "\\{[^{}]*(\\{[^{}]*\\}[^{}]*)*\\}", " "), "[A-Za-z]{3,}")) continue;
            foreach (var culture in new[] { "ru", "he" })
            {
                if (Localizer.For(culture).Get(key) == source) left.Add($"{culture}: {key}");
            }
        }

        Assert.True(left.Count == 0, string.Join("; ", left));
    }
}
