using Codex.Localization;
using Codex.Persistence;
using Codex.Persistence.Runtime;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>A class feature's counter adjusted at the table is logged under the feature's own (English) name, as a word of the system. The log is read by every viewer, so each reader
/// sees the pack's translation of that name; the stored line is unchanged, and a line stored before the term was a term at all still reads as it was stored. Only names of what a
/// feature can come from are translated, and only when the whole name matches one feature, or several that are named alike in the reader's language.</summary>
public class FeatureCounterLogTests
{
    private readonly ContentRegistry _registry = new();

    // Feats are features (one entry each); a class carries feature rows; spells and items are not features.
    private static SystemDefinition System() => new()
    {
        Id = "t",
        ActorFields = { new FieldDefinition { Key = "class", TargetEntityType = "class" } },
        SheetRules = new SheetRules
        {
            Lists = { new ListRule { Key = "feats", TargetEntityType = "feat" } },
            Features = { new FeatureSource { Field = "class", Property = "features" }, new FeatureSource { List = "feats" } }
        }
    };

    private static Dictionary<string, object> Row(string name) => new() { ["name"] = name };

    private void Entry(string type, string id, string name, string? russian = null, Dictionary<string, object>? properties = null, Dictionary<string, object>? translation = null)
    {
        _registry.RegisterEntry(new ContentEntry { Id = id, Type = type, Name = name, SystemId = "t", PackId = "p", Properties = properties ?? new Dictionary<string, object>() }, 0);
        if (russian != null || translation != null)
        {
            _registry.RegisterTranslation("t", type, id, "ru", "p-ru", translation ?? new Dictionary<string, object> { ["name"] = russian! });
        }
    }

    public FeatureCounterLogTests()
    {
        Entry("feat", "second-wind", "Second Wind", "Второе дыхание");
        Entry("class", "warden", "Warden", properties: new Dictionary<string, object> { ["features"] = new List<object> { Row("Rage") } },
            translation: new Dictionary<string, object> { ["name"] = "Страж", ["features"] = new List<object> { Row("Ярость") } });
        // "Lucky" is a feat and a class row, named differently in Russian: ambiguous.
        Entry("feat", "lucky", "Lucky", "Везучий");
        Entry("class", "rogue", "Rogue", properties: new Dictionary<string, object> { ["features"] = new List<object> { Row("Lucky") } },
            translation: new Dictionary<string, object> { ["name"] = "Плут", ["features"] = new List<object> { Row("Удачливый") } });
        // Not features: a spell and an item that share a name with a counter, and a feat named like a part of a check's label.
        Entry("spell", "guidance", "Guidance", "Наставление");
        Entry("item", "rope", "Rope", "Верёвка");
        Entry("feat", "strength", "Strength", "Сила");
    }

    private static string Render(EventMessage message, SystemDefinition system, IContentRegistry registry)
    {
        var ru = Localizer.For("ru");
        return message.Render(ru, EventTerms.For(system, ru, new Dictionary<string, string>(), registry));
    }

    // What the table writes when a counter is adjusted (TableEvents): the track's changed line, naming the counter by its label as a system word.
    private static EventMessage Adjusted(SystemDefinition system, string label) =>
        EventMessage.Of("Sheet.TrackChanged", "Aria", new EventTerm(EventTerm.SystemKind, label, system.DisplayValue(label)), 1, 0);

    // The real path: a counter spent through the table's own code, the label the way UsesLabel makes it (the recorded _Label, else the key made readable).
    private static IReadOnlyList<EventMessage> Spent(SystemDefinition system, Dictionary<string, object> counters, string key)
    {
        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<AttributesComponent>();
        components.Register<ActiveEffectsComponent>();
        var sheet = new Dictionary<string, object> { ["HP"] = 10L, ["HP_Max"] = 10L };
        foreach (var (k, v) in counters) sheet[k] = v;
        var hero = new ActorDocument { Id = "hero", Name = "Aria", Kind = ActorKind.PlayerCharacter, Sheet = sheet };
        ActorSheetSync.ApplySheetToState(hero, system, components);
        var session = new SessionDocument { Id = "s1", CampaignId = "c", Status = SessionStatus.Live };
        var runtime = new CampaignRuntime("c", Substitute.For<IActorRepository>(), components, NullLogger.Instance, Substitute.For<ISessionRepository>(), session, system: system);
        runtime.Hydrate(new[] { hero });
        return TableEvents.Spend(runtime, "hero", key, 1).Messages;
    }

    [Fact]
    public void ARussianReader_SeesTheFeaturesRussianName_AndTheStoredLineKeepsTheEnglishOne()
    {
        var system = System();
        var stored = Adjusted(system, "Second Wind");

        var line = Render(stored, system, _registry);

        Assert.Contains("Второе дыхание", line);
        Assert.DoesNotContain("Second Wind", line);
        Assert.Equal("Second Wind", stored.Args[1]);
        Assert.Equal($"{EventTerm.SystemKind}:Second Wind", stored.Kinds[1]);
    }

    [Fact]
    public void ARowOfAClassesFeatures_IsTranslatedByItsPlaceInThatList()
    {
        var system = System();

        Assert.Contains("Ярость", Render(Adjusted(system, "Rage"), system, _registry));
    }

    [Fact]
    public void ACounterSpentThroughTheTable_NamesItsFeatureInTheReadersLanguage_ByItsRecordedLabel()
    {
        var system = System();
        var messages = Spent(system, new Dictionary<string, object>
        {
            ["uses_wind"] = 2L, ["uses_wind_Max"] = 2L, ["uses_wind_Label"] = "Second Wind"
        }, "uses_wind");

        var said = Assert.Single(messages, m => m.Key == "Sheet.TrackChanged");

        Assert.Equal("Second Wind", said.Args[1]);
        Assert.Contains("Второе дыхание", Render(said, system, _registry));
    }

    [Fact]
    public void ACounterWithNoRecordedLabel_IsNamedByItsKeyMadeReadable_AndThatStaysAsItIs()
    {
        var system = System();
        var messages = Spent(system, new Dictionary<string, object> { ["uses_second_wind"] = 2L, ["uses_second_wind_Max"] = 2L }, "uses_second_wind");

        var said = Assert.Single(messages, m => m.Key == "Sheet.TrackChanged");

        // "second wind" is not the feature's name as the pack writes it, so no translation is guessed.
        Assert.Equal("second wind", said.Args[1]);
        var line = Render(said, system, _registry);
        Assert.Contains("second wind", line);
        Assert.DoesNotContain("Второе дыхание", line);
    }

    [Fact]
    public void AnEnglishReader_OrAFeatureWithNoTranslation_ReadsTheStoredName()
    {
        var system = System();
        var en = Localizer.For("en");

        Assert.Contains("Second Wind", Adjusted(system, "Second Wind").Render(en, EventTerms.For(system, en, new Dictionary<string, string>(), _registry)));
        Assert.Contains("Cunning", Render(Adjusted(system, "Cunning"), system, _registry));
    }

    [Fact]
    public void TheSystemsOwnWordWins_OverAFeatureWithTheSameName()
    {
        var system = System();
        system.Translations["ru"] = new SystemTranslation { Values = { ["Second Wind"] = "Переведено системой" } };

        Assert.Contains("Переведено системой", Render(Adjusted(system, "Second Wind"), system, _registry));
    }

    [Fact]
    public void AnEnglishNameSharedByTwoFeaturesNamedDifferently_StaysEnglish()
    {
        var system = System();

        var line = Render(Adjusted(system, "Lucky"), system, _registry);

        Assert.Contains("Lucky", line);
        Assert.DoesNotContain("Везучий", line);
        Assert.DoesNotContain("Удачливый", line);
    }

    [Fact]
    public void ASpellOrItemWithTheSameName_DoesNotTranslateAWord_AndALabelIsNeverSplitIntoParts()
    {
        var system = System();

        Assert.Contains("Guidance", Render(Adjusted(system, "Guidance"), system, _registry));
        Assert.Contains("Rope", Render(Adjusted(system, "Rope"), system, _registry));
        // A check's label as it was before: whole or not at all, though "Strength" is a feat's name.
        var line = Render(Adjusted(system, "Strength (Athletics)"), system, _registry);
        Assert.Contains("Strength (Athletics)", line);
        Assert.DoesNotContain("Сила", line);
        Assert.Contains("Aria: Strength (Athletics) 1 → 0.", line);
    }

    // The real path: a long rest refilling a counter through the table's own code.
    private static IReadOnlyList<EventMessage> Refilled(SystemDefinition system, string label)
    {
        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<AttributesComponent>();
        components.Register<ActiveEffectsComponent>();
        var sheet = new Dictionary<string, object>
        {
            ["HP"] = 10L, ["HP_Max"] = 10L, ["uses_wind"] = 0L, ["uses_wind_Max"] = 2L, ["uses_wind_Rest"] = "Long Rest", ["uses_wind_Label"] = label
        };
        var hero = new ActorDocument { Id = "hero", Name = "Aria", Kind = ActorKind.PlayerCharacter, Sheet = sheet };
        ActorSheetSync.ApplySheetToState(hero, system, components);
        var session = new SessionDocument { Id = "s1", CampaignId = "c", Status = SessionStatus.Live };
        var runtime = new CampaignRuntime("c", Substitute.For<IActorRepository>(), components, NullLogger.Instance, Substitute.For<ISessionRepository>(), session, system: system);
        runtime.Hydrate(new[] { hero });
        return TableRules.RefillCounters(runtime, "hero", runtime.GetEntity("hero")!.Value, "Long Rest");
    }

    [Fact]
    public void ARestRefillingACounter_NamesItsFeatureInTheReadersLanguage_AndAnEnglishReaderSeesTheEnglishName()
    {
        var system = System();
        var said = Assert.Single(Refilled(system, "Second Wind"));

        Assert.Equal("Rest.Refilled", said.Key);
        // What is stored: the feature's name as a word of the system (not a slot term keyed by the counter's id).
        Assert.Equal("Second Wind", said.Args[0]);
        Assert.Equal($"{EventTerm.SystemKind}:Second Wind", said.Kinds[0]);
        Assert.Equal("Второе дыхание +2", Render(said, system, _registry));
        var en = Localizer.For("en");
        Assert.Equal("Second Wind +2", said.Render(en, EventTerms.For(system, en, new Dictionary<string, string>(), _registry)));
    }

    [Fact]
    public void ARefillLineStoredBeforeItsNameWasATerm_StillRendersAsStored()
    {
        var system = System();
        // The older shape: a slot term keyed by the counter's id, with the name as its text.
        var old = EventMessage.Of("Rest.Refilled", EventTerm.Slot("uses_wind", "Second Wind"), 2);

        Assert.Equal("Second Wind +2", Render(old, system, _registry));
    }

    [Fact]
    public void ALineStoredBeforeItsNameWasATerm_StillRendersAsStored()
    {
        var old = EventMessage.Of("Sheet.TrackChanged", "Aria", "Second Wind", 1, 0);

        Assert.Equal("Aria: Second Wind 1 → 0.", Render(old, System(), _registry));
    }
}
