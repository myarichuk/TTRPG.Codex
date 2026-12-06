using Codex.Plugin.Abstractions;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>A resource's short form (<c>abbreviation</c>) loads from system.yaml, a translation file's own short form replaces it, and a translated label
/// with none of its own is shown whole rather than with the English one.</summary>
public class ResourceAbbreviationTests
{
    private static SystemDefinition Fixture() => SystemDefinitionLoader.Parse("""
        id: abbr
        name: Abbr
        resources:
          - { key: HP, label: Hit Points, abbreviation: HP, maxKey: HP_Max, default: 10, isPrimary: true }
          - { key: Mana, label: Mana, default: 0 }
        """);

    private static SystemDefinition Translated(Action<SystemTranslation> shape)
    {
        var system = Fixture();
        var translation = new SystemTranslation();
        shape(translation);
        system.Translations["ru"] = translation;
        return system.Localize("ru");
    }

    [Fact]
    public void AResourcesAbbreviation_Loads()
    {
        var system = Fixture();
        Assert.Equal("HP", system.Resources.Single(r => r.Key == "HP").Abbreviation);
        Assert.Null(system.Resources.Single(r => r.Key == "Mana").Abbreviation);
    }

    [Fact]
    public void ATranslationsAbbreviation_Applies()
    {
        var shown = Translated(t => t.Resources["HP"] = new LabelTranslation { Label = "Очки здоровья", Abbreviation = "ОЗ" });
        var hp = shown.Resources.Single(r => r.Key == "HP");
        Assert.Equal("Очки здоровья", hp.Label);
        Assert.Equal("ОЗ", hp.Abbreviation);
    }

    [Fact]
    public void ATranslatedLabelWithoutAShortForm_IsShownWhole_NotWithTheEnglishOne()
    {
        var shown = Translated(t => t.Resources["HP"] = new LabelTranslation { Label = "Очки здоровья" });
        Assert.Null(shown.Resources.Single(r => r.Key == "HP").Abbreviation);
        Assert.Equal("Очки здоровья", SystemDefinition.PrimaryShortNameOf(shown));
    }

    [Fact]
    public void AResourceTheTranslationDoesNotMention_KeepsItsAbbreviation()
    {
        var shown = Translated(t => t.Resources["Mana"] = new LabelTranslation { Label = "Мана" });
        Assert.Equal("HP", shown.Resources.Single(r => r.Key == "HP").Abbreviation);
    }

    [Fact]
    public void ThePrimaryPoolsShortName_IsItsAbbreviation_ThenItsLabel_ThenItsKey()
    {
        Assert.Equal("HP", SystemDefinition.PrimaryShortNameOf(Fixture()));
        var noAbbreviation = SystemDefinitionLoader.Parse("""
            id: plain
            name: Plain
            resources:
              - { key: HP, label: Grit, default: 6, isPrimary: true }
            """);
        Assert.Equal("Grit", SystemDefinition.PrimaryShortNameOf(noAbbreviation));
        noAbbreviation.Resources[0].Label = "";
        Assert.Equal("HP", SystemDefinition.PrimaryShortNameOf(noAbbreviation));
        Assert.Equal("HP", SystemDefinition.PrimaryShortNameOf(null));
    }

    [Theory]
    [InlineData("en", "HP")]
    [InlineData("ru", "ОЗ")]
    [InlineData("he", "נ״ח")] // gershayim, not a straight double quote
    public void TheShippedSrdSystem_ShortensHitPointsInEachLanguage(string culture, string expected)
    {
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        var shown = culture == "en" ? system : system.Localize(culture);
        Assert.Equal(expected, SystemDefinition.PrimaryShortNameOf(shown));
    }
}
