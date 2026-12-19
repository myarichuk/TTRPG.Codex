using Codex.Core.Consistency;
using Codex.Plugin.Abstractions;

namespace Codex.Tests.Consistency;

/// <summary>A reference field of a homebrew entry holds one id, a list of ids (a background's skill feats) or, as older entries have it, ids joined by a bar; each id is looked up, and none is read as the name of a type.</summary>
public class HomebrewReferenceListTests
{
    private static readonly SystemDefinition System = Codex.Rules.Systems.SystemDefinitionLoader.Parse("""
        id: demo
        name: Demo
        entityTypes:
          - { type: feat, label: Feat }
          - type: background
            label: Background
            fields:
              - { key: skillFeat, label: Skill feat, type: EntityReference, targetEntityType: feat }
        """);

    private static List<Issue> Run(object value) =>
        Fx.Run(new HomebrewChecks(), Fx.Snap(system: System, library: new Fx.Entries(Fx.Entry("feat", "a", "A"), Fx.Entry("feat", "b", "B")),
            homebrew: new[] { Fx.Brew("hb/1", "background", "trade", "Trade", null, ("skillFeat", value)) })).Where(i => i.Check == CheckNames.HomebrewReference).ToList();

    [Fact]
    public void AListOfExistingIds_ASingleId_AndIdsJoinedByABar_AreNotWarnedAbout()
    {
        Assert.Empty(Run(new List<object> { "a", "b" }));
        Assert.Empty(Run(new[] { "a", "b" }));
        Assert.Empty(Run("a"));
        Assert.Empty(Run("a|b"));
    }

    [Fact]
    public void OnlyTheIdThatIsMissing_IsWarnedAbout_AndNeverATypeName()
    {
        var list = Assert.Single(Run(new List<object> { "a", "gone" }));
        Assert.Contains("\"gone\"", list.Message);
        Assert.DoesNotContain("System.Collections", list.Message);

        var text = Assert.Single(Run("a|gone"));
        Assert.Contains("\"gone\"", text.Message);
    }
}
