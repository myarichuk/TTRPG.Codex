using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>The guided creation of the Four Degrees system, over its real packs: what each step asks a new character for, and that a character can be finished in it.</summary>
public class FourDegreesCreationTests : IAsyncLifetime
{
    private const string SystemId = "four-degrees";

    private readonly ContentRegistry _registry = new();
    private SystemDefinition _system = null!;
    private SheetRuleEngine _engine = null!;

    public async Task InitializeAsync()
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(_registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = loader.GetDefinition(SystemId)!;
        _engine = new SheetRuleEngine(_system, new Pack(_registry));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed class Pack(ContentRegistry registry) : IEntryResolver
    {
        private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };
        public ContentEntry? Resolve(string type, string id) => Candidates(type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    private Dictionary<string, object> New(params (string Field, string Entry)[] picks)
    {
        var sheet = new Dictionary<string, object> { ["level"] = 1L };
        _engine.InitializeSheet(sheet);
        CharacterCreation.Begin(_system, sheet);
        foreach (var (field, entry) in picks) sheet[field] = entry;
        return sheet;
    }

    private LayoutSection Step(string name) => CharacterCreation.StepsFor(_system, New()).Single(s => s.Section == name);

    private IReadOnlyList<CreationGap> Gaps(string step, Dictionary<string, object> sheet) => CharacterCreation.Gaps(_system, Step(step), sheet, _engine.Recompute(sheet));

    [Fact]
    public void TheGuide_HasNoProblems() => Assert.DoesNotContain(SheetLayout.Problems(_system), p => p.Contains("creation", StringComparison.Ordinal));

    [Fact]
    public void ANewCharacter_IsBuiltFromBoosts_ButTypedNumbersAndHigherLevelsAreLeftAlone()
    {
        Assert.Equal(SheetRuleEngine.BoostsMethod, New()[SheetRuleEngine.MethodKey]);

        var typed = new Dictionary<string, object> { ["level"] = 1L };
        _engine.InitializeSheet(typed);
        typed[SheetRuleEngine.BasePrefix + "str"] = 3L;
        Assert.False(CharacterCreation.Begin(_system, typed));

        var veteran = new Dictionary<string, object> { ["level"] = 2L };
        _engine.InitializeSheet(veteran);
        Assert.False(CharacterCreation.Begin(_system, veteran));
        Assert.Equal(SheetRuleEngine.ManualMethod, veteran[SheetRuleEngine.MethodKey]);
    }

    [Fact]
    public void ASubclass_IsAskedForOnlyWhereTheClassHasOne()
    {
        Assert.Equal(new[] { "class" }, Gaps("Class", New()).Select(g => g.Key));
        Assert.Contains(Gaps("Class", New(("class", "wizard-class"))), g => g.Key == "subclass");
        Assert.DoesNotContain(Gaps("Class", New(("class", "fighter-class"))), g => g.Key == "subclass");
    }

    [Fact]
    public void TheSkillsStep_AsksForWhatTheClassLeavesToThePlayer()
    {
        // The wizard trains two skills and the Intelligence modifier's worth: +1 from the class's boost.
        var sheet = New(("class", "wizard-class"));
        Assert.Equal(("skills", 3), (Assert.Single(Gaps("Skills", sheet)) is var gap ? (gap.Key, gap.Count) : default));

        sheet[_system.SheetRules!.Skills!.SkillRanks()[0].SheetKey] = new List<object> { "nature", "religion" };
        Assert.Equal(1, Assert.Single(Gaps("Skills", sheet)).Count);
        Assert.Empty(Gaps("Skills", New()));
    }

    [Fact]
    public void TheFeatsStep_ShowsOnlyListsWithASlot_AndFeatsOfTheCharactersLevel()
    {
        var sheet = New(("ancestry", "elf-ancestry"), ("background", "acrobat"), ("class", "fighter-class"));
        var evaluation = _engine.Recompute(sheet);
        var picks = Step("Feats and spells").Widgets.Single(w => w.Widget == "picks");

        // The background's skill feat is on the sheet and takes no slot: there is no skill feat to choose.
        Assert.NotEmpty(evaluation.ListPicks["skillFeats"]);
        var lists = CharacterCreation.ListsOf(_system, picks, evaluation).ToList();
        Assert.Equal(new[] { "ancestryFeats", "classFeats" }, lists.Select(l => l.Key));

        var classFeats = lists.Single(l => l.Key == "classFeats");
        var offered = CharacterCreation.OptionsFor(_system, classFeats, evaluation, 1);
        Assert.NotEmpty(offered);
        Assert.True(offered.Count < evaluation.ListOptions["classFeats"].Count);
        Assert.All(offered, f => Assert.Equal("1", f.Properties["level"].ToString()));
    }

    [Fact]
    public void TheStoryStep_CountsTheLanguagesToChoose()
    {
        var sheet = New(("class", "wizard-class"));
        Assert.Equal(("chosenLanguages", 1), (Assert.Single(Gaps("Story", sheet)) is var gap ? (gap.Key, gap.Count) : default));
        sheet["chosenLanguages"] = new List<object> { _registry.GetEntries(SystemId, "language").First().Id };
        Assert.Empty(Gaps("Story", sheet));
    }

    [Fact]
    public void AFighter_CanBeFinishedInTheGuide()
    {
        var sheet = New(("ancestry", "elf-ancestry"), ("heritage", "ancient-elf"), ("background", "acrobat"), ("class", "fighter-class"));
        for (var turn = 0; turn < 20 && _engine.Recompute(sheet).Attributes!.Boosts!.Sources.SelectMany(s => s.Slots.Select(slot => (Source: s, Slot: slot))).FirstOrDefault(s => s.Slot is { Key: not null, Picked: null }) is { Slot: not null } open; turn++)
        {
            var taken = open.Source.Slots.Select(s => s.Picked).Concat(open.Source.Flaws).ToList();
            SheetRuleEngine.SetChoice(sheet, open.Slot.Key!, new[] { open.Slot.Options.First(o => !taken.Contains(o)) });
        }

        var evaluation = _engine.Recompute(sheet);
        var ranks = _system.SheetRules!.Skills!.SkillRanks()[0].SheetKey;
        var own = evaluation.Skills.Where(s => s.Rank == 0).Take(evaluation.FirstLevelSkills!.Left).Select(s => (object)s.Key);
        sheet[ranks] = YamlValues.GetStrings(sheet, ranks).Cast<object>().Concat(own).ToList();
        foreach (var list in new[] { "ancestryFeats", "classFeats" })
        {
            evaluation = _engine.Recompute(sheet);
            sheet[list] = new List<object> { CharacterCreation.OptionsFor(_system, _system.SheetRules.Lists.Single(l => l.Key == list), evaluation, 1)[0].Id };
        }

        var tongues = CharacterCreation.CountOf(_system.ActorFields.Single(f => f.Key == "chosenLanguages"), _engine.Recompute(sheet))!.Value;
        sheet["chosenLanguages"] = _registry.GetEntries(SystemId, "language").Select(l => l.Id).Distinct().Take(tongues).Cast<object>().ToList();

        evaluation = _engine.Recompute(sheet);
        Assert.Empty(CharacterCreation.StepsFor(_system, sheet).SelectMany(s => CharacterCreation.Gaps(_system, s, sheet, evaluation)));
        Assert.Empty(evaluation.Violations);
    }
}
