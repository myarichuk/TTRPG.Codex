using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>The loader's checks of the settings of "The build sheet reads what the pack holds": a range with no minimum or maximum, and an <c>or</c>, <c>also</c> or <c>except</c> inside an <c>also</c> or a <c>keyAlso</c>, which nothing reads.</summary>
public class FieldPropertyAlsoLoaderTests
{
    private const string Yaml = """
        id: alsoloader
        name: Also loader
        attributes:
          - { key: str, label: Strength, abbreviation: STR, default: 0, modifier: value }
          - { key: dex, label: Dexterity, abbreviation: DEX, default: 0, modifier: value }
        actorFields:
          - { key: class, label: Class, type: EntityReference, targetEntityType: class }
          - { key: subclass, label: Subclass, type: EntityReference, targetEntityType: subclass }
        entityTypes:
          - { type: class, label: Class }
          - { type: subclass, label: Subclass }
          - { type: feat, label: Feat }
        sheetRules:
          enforcement: warn
        """;

    private static string With(string rules) => Yaml.Replace("  enforcement: warn", "  enforcement: warn\n" + rules, StringComparison.Ordinal);

    private static string Error(string rules) => Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(With(rules))).Message;

    [Fact]
    public void ARangeNeedsBothEnds()
    {
        const string attributes = "  attributes:\n    methods: [manual]\n    default: manual\n    range: ";

        Assert.NotNull(SystemDefinitionLoader.Parse(With(attributes + "{ level: 1, min: -1, max: 4 }")));
        Assert.Contains("range.min is required", Error(attributes + "{ level: 1, max: 4 }"));
        Assert.Contains("range.max is required", Error(attributes + "{ level: 1, min: -1 }"));
    }

    [Theory]
    [InlineData("or: { field: class, property: school }")]
    [InlineData("also: { field: class, property: school }")]
    [InlineData("except: [humanoid]")]
    public void AnAlsoOfAContainsCondition_IsAFieldAndAPropertyOnly(string inner)
    {
        string Rules(string alsoBody) => "  constraints:\n    - field: subclass\n      where: [{ property: school, containsPropertyOfField: { field: class, property: school, also: { field: subclass, property: school" + alsoBody + " } } }]";

        Assert.NotNull(SystemDefinitionLoader.Parse(With(Rules(string.Empty))));
        Assert.Contains("'also'", Error(Rules(", " + inner)));
    }

    private sealed class Entries : IEntryResolver
    {
        private readonly List<ContentEntry> _all = new()
        {
            new ContentEntry { Type = "class", Id = "mage", Name = "mage", SystemId = "alsoloader", PackId = "p", Properties = { ["traits"] = new List<object> { "humanoid", "mage" } } },
            new ContentEntry { Type = "subclass", Id = "elfin", Name = "elfin", SystemId = "alsoloader", PackId = "p", Properties = { ["grantsTraits"] = new List<object> { "elf" } } },
        };

        public ContentEntry? Resolve(string type, string id) => _all.FirstOrDefault(e => e.Type == type && e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => _all.Where(e => e.Type == type);
    }

    private static ContentEntry Feat(params string[] traits) => new() { Type = "feat", Id = "f", Name = "f", Properties = { ["traits"] = traits.Cast<object>().ToList() } };

    [Fact]
    public void TheExceptWords_DoNotCount_WhenAFeatsTraitsAreMatchedToAnAncestrysTraits()
    {
        var system = SystemDefinitionLoader.Parse(Yaml);
        var engine = new SheetRuleEngine(system, new Entries());
        var sheet = new Dictionary<string, object> { ["class"] = "mage", ["subclass"] = "elfin" };
        RuleCondition Condition(params string[] except) => new()
        {
            Property = "traits",
            ContainsPropertyOfField = new FieldProperty { Field = "class", Property = "traits", Except = except.ToList(), Also = new FieldProperty { Field = "subclass", Property = "grantsTraits" } }
        };

        // Without an exception, the creature type counts; with it, only the ancestry's own trait and the heritage's granted ones do.
        Assert.True(engine.Holds(Condition(), Feat("humanoid"), sheet));
        Assert.False(engine.Holds(Condition("humanoid"), Feat("humanoid"), sheet));
        Assert.True(engine.Holds(Condition("humanoid"), Feat("mage"), sheet));
        Assert.True(engine.Holds(Condition("HUMANOID"), Feat("elf"), sheet));
    }

    [Fact]
    public void AnExceptNothingReads_IsRejected()
    {
        const string rules = "  constraints:\n    - field: subclass\n      where: [{ property: school, equalsPropertyOfField: { field: class, property: school, except: [humanoid] } }]";

        Assert.Contains("'except'", Error(rules));
    }

    [Theory]
    [InlineData("or: { field: class, property: school }")]
    [InlineData("also: { field: class, property: school }")]
    public void AKeyAlsoAndAnAttributeFromAlso_AreAFieldAndAPropertyOnly(string inner)
    {
        var boosts = "  attributes:\n    methods: [boosts]\n    default: boosts\n    boosts:\n      property: boosts\n      sources:\n        - { key: class, label: Class, field: class, keyAlso: { field: subclass, property: keyAttribute, " + inner + " } }\n";
        var ranked = "  ranked:\n    - { key: classDc, label: Class DC, attributeFrom: { field: class, property: keyAttribute, also: { field: subclass, property: keyAttribute, " + inner + " } } }\n";

        Assert.Contains("keyAlso is a field and a property only", Error(boosts));
        Assert.Contains("attributeFrom.also is a field and a property only", Error(ranked));
    }
}
