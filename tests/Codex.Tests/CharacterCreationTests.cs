using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>The guided creation (<see cref="CharacterCreation"/>): what each step still asks for, read from the sheet's evaluation, and what the
/// loader says about a malformed step.</summary>
public class CharacterCreationTests
{
    private static SystemDefinition System(string creation) => SystemDefinitionLoader.Parse($$"""
        id: creation-test
        name: Creation test
        attributes: [{ key: str, label: Strength, default: 8 }, { key: dex, label: Dexterity, default: 8 }]
        actorFields:
          - { key: level, label: Level, type: Number, defaultValue: 1 }
          - { key: class, label: Class, type: EntityReference, targetEntityType: class }
          - { key: tongues, label: Tongues, type: EntityReference, targetEntityType: language, multiple: true }
        entityTypes:
          - { type: class, label: Class }
          - { type: spell, label: Spell }
          - { type: language, label: Language }
        sheetRules:
          attributes: { methods: [point-buy], default: point-buy, pointBuy: { budget: 5, min: 8, max: 15 } }
          lists:
            - { key: cantrips, label: Cantrips, targetEntityType: spell, maxCount: { lookup: { field: class, table: casting, byField: level, column: cantrips } } }
          features: [{ field: class, property: features, byField: level }]
          derived: [{ key: pb, label: Bonus, formula: "2" }]
          skills: { bonusKey: pb, list: [{ key: stealth, label: Stealth, attribute: dex }, { key: arcana, label: Arcana, attribute: str }] }
        creation: {{creation}}
        """);

    private const string Steps = "[{ section: Class, widgets: [{ widget: entry, key: class }, { widget: choices, keys: [class] }] }, { section: Scores, widgets: [{ widget: attributes }] }, { section: Magic, widgets: [{ widget: picks }, { widget: choices }] }]";

    private sealed class Entries(params ContentEntry[] entries) : IEntryResolver
    {
        public ContentEntry? Resolve(string entityType, string id) => entries.FirstOrDefault(e => e.Type == entityType && e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string entityType) => entries.Where(e => e.Type == entityType).ToList();
    }

    private static readonly Entries Library = new(
        new ContentEntry
        {
            Id = "mage", Type = "class", Name = "Mage",
            Properties =
            {
                ["casting"] = new List<object> { new Dictionary<string, object> { ["level"] = 1, ["cantrips"] = 2 } },
                ["features"] = new List<object>
                {
                    new Dictionary<string, object>
                    {
                        ["name"] = "Training", ["level"] = 1, ["description"] = "",
                        ["adds"] = new List<object> { new Dictionary<string, object> { ["to"] = "skills", ["choose"] = new Dictionary<string, object> { ["count"] = 1, ["from"] = new List<object> { "stealth", "arcana" } } } }
                    }
                }
            }
        },
        new ContentEntry { Id = "brute", Type = "class", Name = "Brute" },
        new ContentEntry { Id = "spark", Type = "spell", Name = "Spark" });

    private static (SystemDefinition System, Dictionary<string, object> Sheet, SheetEvaluation Evaluation) Character(string? cls)
    {
        var system = System(Steps);
        var engine = new SheetRuleEngine(system, Library);
        var sheet = new Dictionary<string, object> { ["level"] = 1L };
        engine.InitializeSheet(sheet);
        if (cls != null) sheet["class"] = cls;
        return (system, sheet, engine.Recompute(sheet));
    }

    [Fact]
    public void ANewSheet_AsksForItsClass_AndItsPoints()
    {
        var (system, sheet, evaluation) = Character(null);
        var steps = CharacterCreation.StepsFor(system, sheet);

        var entry = Assert.Single(CharacterCreation.Gaps(system, steps[0], sheet, evaluation));
        Assert.Equal((CreationGapKind.Entry, "Class", "class"), (entry.Kind, entry.Label, entry.Key));
        var points = Assert.Single(CharacterCreation.Gaps(system, steps[1], sheet, evaluation));
        Assert.Equal((CreationGapKind.Points, 5), (points.Kind, points.Count));
    }

    [Fact]
    public void APickedClass_AsksForItsOwnChoices_InItsStep_AndItsPicks_InTheirs()
    {
        var (system, sheet, evaluation) = Character("mage");
        var steps = CharacterCreation.StepsFor(system, sheet);

        var choice = Assert.Single(CharacterCreation.Gaps(system, steps[0], sheet, evaluation));
        Assert.Equal((CreationGapKind.More, 1), (choice.Kind, choice.Count));
        // The step with the unnamed choices does not ask for the class's again.
        var picks = Assert.Single(CharacterCreation.Gaps(system, steps[2], sheet, evaluation));
        Assert.Equal((CreationGapKind.More, "Cantrips", 2), (picks.Kind, picks.Label, picks.Count));
    }

    [Fact]
    public void AClassThatPicksNothing_LeavesNoGap()
    {
        var (system, sheet, evaluation) = Character("brute");
        Assert.All(new[] { 0, 2 }, i => Assert.Empty(CharacterCreation.Gaps(system, CharacterCreation.StepsFor(system, sheet)[i], sheet, evaluation)));
    }

    [Theory]
    [InlineData("{ widget: entry }", "entry needs a key")]
    [InlineData("{ widget: entry, key: tongues }", "tongues")]
    [InlineData("{ widget: entry-text, key: class }", "needs columns")]
    [InlineData("{ widget: fields, keys: [nope] }", "nope")]
    [InlineData("{ widget: picks, keys: [nope] }", "nope")]
    [InlineData("{ widget: choices, keys: [level] }", "level")]
    [InlineData("{ widget: attributes, method: boosts }", "boosts")]
    public void AStepThatNamesWhatTheSystemLacks_IsAProblem(string widget, string said) =>
        Assert.Contains(SheetLayout.Problems(System($"[{{ section: Broken, widgets: [{widget}] }}]")), p => p.StartsWith("creation.Broken", StringComparison.Ordinal) && p.Contains(said, StringComparison.Ordinal));

    [Fact]
    public void ACountTheSystemDoesNotWorkOut_IsAProblem()
    {
        var system = System(Steps);
        system.ActorFields.Single(f => f.Key == "tongues").CountFrom = "nope";
        Assert.Contains(SystemDefinitionLoader.Validate(system), p => p.Contains("countFrom 'nope'", StringComparison.Ordinal));
    }

    [Fact]
    public void AWellFormedGuide_HasNoProblems() => Assert.Empty(SheetLayout.Problems(System(Steps)));

    // A step as "name: widget(keys) widget(keys)".
    private static string[] Shape(SystemDefinition system, Dictionary<string, object> sheet) => CharacterCreation.StepsFor(system, sheet)
        .Select(s => $"{s.Section}: {string.Join(' ', s.Widgets.Select(w => w.Key is { } key ? $"{w.Widget}({key})" : w.Keys.Count > 0 ? $"{w.Widget}({string.Join(',', w.Keys)})" : w.Widget))}").ToArray();

    [Fact]
    public void ASystemThatListsNoSteps_GetsThemFromItsRules()
    {
        Assert.Equal(new[] { "class: entry(class) choices(class)", "attributes: attributes", "picks: picks(cantrips) choices", "story: fields(tongues) history" }, Shape(System("[]"), new()));
    }

    [Fact]
    public void AFieldThatWaitsForAnother_IsInItsStep_AndTheClassIsFirst()
    {
        var system = System("[]");
        system.FieldRoles.Class = "class";
        system.FieldRoles.Subclass = "path";
        system.ActorFields.Insert(0, new FieldDefinition { Key = "origin", Label = "Origin", Type = FieldType.EntityReference, TargetEntityType = "origin" });
        system.ActorFields.Add(new FieldDefinition { Key = "path", Label = "Path", Type = FieldType.EntityReference, TargetEntityType = "path" });
        system.ActorFields.Add(new FieldDefinition { Key = "gift", Label = "Gift", Type = FieldType.EntityReference, TargetEntityType = "gift" });
        system.SheetRules!.Constraints.Add(new FieldConstraint { Field = "gift", Where = { new RuleCondition { Property = "id", ContainsPropertyOfField = new FieldProperty { Field = "origin", Property = "gifts" } } } });

        Assert.Equal(new[] { "class: entry(class) entry(path) choices(class,path)", "origin: entry(origin) entry(gift) choices(origin,gift)" }, Shape(system, new()).Take(2));
    }

    [Fact]
    public void RulesThatDoNotBuildTheSheet_GiveNoSteps()
    {
        var system = System("[]");
        system.SheetRules!.Kinds.Add("hero");
        Assert.Empty(CharacterCreation.StepsFor(system, new Dictionary<string, object>()));
        system.SheetRules = null;
        Assert.Empty(CharacterCreation.StepsFor(system, new Dictionary<string, object>()));
    }
}
