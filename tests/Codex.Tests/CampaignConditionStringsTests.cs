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
}
