using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>
/// The modifier rows of the feature editor, which share their target, amount and type cells (<c>GrantModifierCells</c>) with the campaign condition form (CC7): the targets and types
/// offered, the amount's formula error under the amount and named by it, the type's words, and an edit reaching the owner.
/// </summary>
public class FeatureGrantEditorModifierRowTests : ComponentTestBase
{
    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    public FeatureGrantEditorModifierRowTests() => Services.AddSingleton(Localizer.For("en"));

    private IRenderedComponent<FeatureGrantEditor> Editor(string amount, string? type, Action<FeatureGrantData>? changed = null)
    {
        var vocabulary = FeatureGrantVocabulary.For(Srd)!;
        var modifier = new Dictionary<string, object> { ["target"] = vocabulary.Targets.First().Key, ["amount"] = amount };
        if (type != null) modifier["type"] = type;
        var feature = new Dictionary<string, object> { ["modifiers"] = new List<object> { modifier } };
        return Render<FeatureGrantEditor>(p => p
            .Add(x => x.Vocabulary, vocabulary)
            .Add(x => x.Feature, feature)
            .Add(x => x.Changed, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<FeatureGrantData>(this, d => changed?.Invoke(d))));
    }

    [Fact]
    public void ASkillIsAddedByPressingItsName_AndTakenOutTheSameWay()
    {
        FeatureGrantData? said = null;
        var feature = new Dictionary<string, object> { ["adds"] = new List<object> { new Dictionary<string, object> { ["to"] = "skills", ["entries"] = new List<object> { "arcana" } } } };
        var cut = Render<FeatureGrantEditor>(p => p.Add(x => x.Vocabulary, FeatureGrantVocabulary.For(Srd)!).Add(x => x.Feature, feature)
            .Add(x => x.Changed, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<FeatureGrantData>(this, d => said = d)));

        Assert.Equal("true", cut.Find(Id("grant-key-arcana")).GetAttribute("aria-pressed"));
        Assert.Equal("Athletics", cut.Find(Id("grant-key-athletics")).TextContent.Trim());
        cut.Find(Id("grant-key-athletics")).Click();
        Assert.Equal(new[] { "arcana", "athletics" }, said!.Adds.Single().Entries);
        cut.Find(Id("grant-key-arcana")).Click();
        Assert.Equal(new[] { "athletics" }, said!.Adds.Single().Entries);
    }

    [Fact]
    public void ARefillNamesItsRest_InTheReadersLanguage()
    {
        var russian = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        russian.ValueLabels = new Dictionary<string, string> { ["Long Rest"] = "Долгий отдых" };
        var feature = new Dictionary<string, object> { ["uses"] = new Dictionary<string, object> { ["max"] = 2L } };
        var cut = Render<FeatureGrantEditor>(p => p.Add(x => x.Vocabulary, FeatureGrantVocabulary.For(russian)!).Add(x => x.Feature, feature));

        Assert.Contains("Долгий отдых", cut.Find(Id("grant-refills")).TextContent);
    }

    [Fact]
    public void TheRowOffersTheVocabularysTargetsAndTypes_WithTheTypesWordsAndLabelledNames()
    {
        var vocabulary = FeatureGrantVocabulary.For(Srd)!;
        var cut = Editor("1", null);
        var cells = cut.Find(".grants-row");
        var selects = cells.QuerySelectorAll("select").ToList();

        Assert.Equal(vocabulary.Targets.Select(t => t.Key).OrderBy(k => k, StringComparer.Ordinal), selects[0].QuerySelectorAll("option").Select(o => o.GetAttribute("value")!).Where(v => v.Length > 0).OrderBy(k => k, StringComparer.Ordinal));
        var typeOptions = selects[1].QuerySelectorAll("option").Where(o => o.GetAttribute("value")!.Length > 0).ToList();
        Assert.Equal(vocabulary.ModifierTypes.OrderBy(k => k, StringComparer.Ordinal), typeOptions.Select(o => o.GetAttribute("value")!).OrderBy(k => k, StringComparer.Ordinal));
        // A type kept only the best of says so in words, as it did before the cells were shared.
        if (vocabulary.FloorTypes.Count > 0) Assert.Contains(typeOptions, o => o.GetAttribute("value") == vocabulary.FloorTypes[0] && o.TextContent.Trim() != vocabulary.FloorTypes[0]);

        // The visible label comes first in the accessible name.
        Assert.StartsWith("Changes", selects[0].GetAttribute("aria-label"));
        Assert.StartsWith("Amount", cells.QuerySelector("input")!.GetAttribute("aria-label"));
        Assert.StartsWith("Type", selects[1].GetAttribute("aria-label"));
    }

    [Fact]
    public void AnAmountThatCannotBeRead_IsSaidUnderTheAmount_AndNamedByIt()
    {
        var cut = Editor("(((", null);

        var amount = cut.Find(".grants-row input");
        var error = cut.Find("[data-testid=grant-amount-error]");
        Assert.Equal("true", amount.GetAttribute("aria-invalid"));
        Assert.Equal(error.GetAttribute("id"), amount.GetAttribute("aria-describedby"));
        Assert.NotEmpty(error.TextContent.Trim());
        Assert.Empty(Editor("2", null).FindAll("[data-testid=grant-amount-error]"));
    }

    [Fact]
    public void AnEditOfTheRow_ReachesTheOwner()
    {
        FeatureGrantData? seen = null;
        var vocabulary = FeatureGrantVocabulary.For(Srd)!;
        var cut = Editor("1", null, d => seen = d);
        var other = vocabulary.Targets.Last().Key;

        cut.Find(".grants-row select").Change(other);
        cut.Find(".grants-row input").Change("3");

        Assert.NotNull(seen);
        var modifier = Assert.Single(seen!.Modifiers);
        Assert.Equal(other, modifier.Target);
        Assert.Equal("3", modifier.Amount);
    }

    [Fact]
    public void ACostAndACondition_ArePickedFromWhatTheSystemHas()
    {
        FeatureGrantData? said = null;
        var feature = new Dictionary<string, object> { ["spends"] = new Dictionary<string, object> { ["key"] = "focus-points", ["amount"] = 1L } };
        var cut = Render<FeatureGrantEditor>(p => p.Add(x => x.Vocabulary, FeatureGrantVocabulary.For(Srd)!).Add(x => x.Feature, feature)
            .Add(x => x.Changed, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<FeatureGrantData>(this, d => said = d)));

        cut.Find(Id("grant-takes")).Change("Bonus Action");
        cut.Find(Id("grant-imposes-add")).Click();
        cut.Find(Id("grant-imposes-save")).Change("con");
        cut.Find(Id("grant-imposes-dc")).Change("8 + proficiencyBonus + mod(wis)");
        if (cut.FindAll(Id("imposed-name")).Count == 0) cut.Find(Id("imposed-add")).Click();
        cut.Find(Id("imposed-name")).Change("Stunned");
        cut.Find(Id("imposed-rounds")).Change("1");
        cut.Find(Id("imposed-repeat")).Change(true);

        Assert.Equal("Bonus Action", said!.Takes);
        Assert.Equal(("con", "8 + proficiencyBonus + mod(wis)"), (said.Imposes!.Save, said.Imposes.Dc));
        Assert.True(Assert.Single(ImposedCondition.Read(Srd, said.Imposes.Conditions)) is { Name: "Stunned", Rounds: 1, RepeatSave: true });
    }
}
