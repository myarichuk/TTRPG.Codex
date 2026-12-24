using System.Text.Json;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// CC5 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (section 4): a condition that lasts until a rest or a moment. A status keeps <see cref="ActiveEffect.EndsAt"/>; the creature's own
/// <see cref="RestCommand"/> or <see cref="MomentCommand"/> ends it (or counts <c>times</c> down), a sheet-list campaign condition with a moment default leaves the list there,
/// and undo brings it back. The real srd5e and four-degrees definitions with campaign conditions added by <see cref="SystemDefinition.WithCampaignConditions"/>; RavenDB underneath.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignConditionEndingTests : IClassFixture<RavenDbFixture>, IDisposable
{
    private const string Chill = "Otherworldly chill";
    private const string Faint = "Fainting spell";

    private readonly RavenDbService _db;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly RavenEncounterRepository _encounters;
    private readonly ComponentRegistry _registry;

    public CampaignConditionEndingTests(RavenDbFixture fixture)
    {
        _db = fixture.Open("CampEnding_" + Guid.NewGuid());
        _actors = new ActorRepository(_db);
        _sessions = new RavenSessionRepository(_db);
        _encounters = new RavenEncounterRepository(_db);
        _registry = new ComponentRegistry();
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<AttributesComponent>();
        _registry.Register<ActiveEffectsComponent>();
    }

    public void Dispose() => _db.Dispose();

    private static (CampaignConditionDefinition Definition, ConditionEffectDefinition Effect) Entry(string name, ConditionEnding? ends, params ConditionImplication[] implies) =>
        (new CampaignConditionDefinition { EntryId = name.ToLowerInvariant().Replace(' ', '-'), Name = name, Ends = ends }, new ConditionEffectDefinition { Implies = implies.ToList() });

    /// <summary>The book's system with the campaign's: Otherworldly chill ends at <paramref name="moment"/>; Fainting spell, at the same moment, leaves Prone behind.</summary>
    private static SystemDefinition System(string systemId, string moment, int? times = null, ConditionEnding? chillEnds = null) =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", systemId, "system.yaml")).WithCampaignConditions(new[]
        {
            Entry(Chill, chillEnds ?? new ConditionEnding { Moment = moment, Times = times }),
            Entry(Faint, new ConditionEnding { Moment = moment }, new ConditionImplication { Condition = "Prone", Stays = true })
        });

    private async Task<(CampaignRuntime Runtime, ActorDocument Hero, ActorDocument Goblin, SessionDocument Session)> TableAsync(SystemDefinition system, params string[] onTheHerosSheet)
    {
        var campaignId = Guid.NewGuid().ToString();
        async Task<ActorDocument> Seed(string name, ActorKind kind)
        {
            var doc = new ActorDocument
            {
                Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = name, Kind = kind, OwnerUserId = kind == ActorKind.PlayerCharacter ? "player-1" : null,
                Sheet = new Dictionary<string, object> { ["HP"] = 20L, ["HP_Max"] = 20L, ["con"] = 14L, ["dex"] = 12L, ["level"] = 5L }
            };
            if (kind == ActorKind.PlayerCharacter && onTheHerosSheet.Length > 0)
            {
                doc.Sheet[SheetModel.ConditionsKey] = onTheHerosSheet.Cast<object>().ToList();
                // Set by hand on the sheet page, with the reason the GM gave.
                if (onTheHerosSheet.Contains(Chill)) SheetConditions.SetReason(doc.Sheet, Chill, "Touched by a wight");
            }

            ActorSheetSync.ApplySheetToState(doc, system, _registry);
            await _actors.SaveAsync(doc);
            return doc;
        }

        var hero = await Seed("Aria", ActorKind.PlayerCharacter);
        var goblin = await Seed("Goblin", ActorKind.Monster);
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live, Title = "Live" };
        await _sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, _encounters, null, system);
        runtime.Hydrate(new[] { hero, goblin });
        return (runtime, hero, goblin, session);
    }

    private static IReadOnlyList<EffectSnapshot> Effects(CampaignRuntime runtime, ActorDocument actor) => runtime.Snapshot.Actor(actor.Id)!.Effects;

    private static List<string> SheetList(CampaignRuntime runtime, ActorDocument actor) => SheetRuleEngine.RawList(runtime.GetActorDocument(actor.Id)!.Sheet, SheetModel.ConditionsKey);

    private static string Last(SessionDocument session, string type) => session.Events.Last(e => e.Type == type).Text(Localizer.For("en"));

    private static AddStatusEffectCommand Add(ActorDocument actor, string name, EffectEnd? ends = null, int rounds = 0, EffectExpiry expiry = EffectExpiry.EndOfTurn) =>
        new(actor.Id, name, string.Empty, rounds, expiry, actor.Id, EndsAt: ends);

    // ---- A status that lasts until a rest ----

    [Fact]
    public async Task UntilTheNextLongRest_SurvivesTurnsAndTheEndOfTheEncounter_AndEndsAtThatCreaturesLongRestOnly_Async()
    {
        var (runtime, hero, goblin, session) = await TableAsync(System("srd5e", "Long Rest"));
        await using var _ = runtime;
        await runtime.EnqueueAsync(new SetInitiativeCommand(hero.Id, 18));
        await runtime.EnqueueAsync(new SetInitiativeCommand(goblin.Id, 9));
        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("Long Rest")));
        await runtime.EnqueueAsync(Add(goblin, Chill, new EffectEnd("Long Rest")));
        await runtime.EnqueueAsync(Add(hero, "Poisoned", rounds: 2)); // a timed status beside it, which the end of the encounter does drop

        // The actor's snapshot carries the ending: a page reading only rounds would say "until removed".
        var snapshot = Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill);
        Assert.Equal(new EffectEnd("Long Rest", 1), snapshot.EndsAt);
        Assert.True(snapshot.IsIndefinite);

        await runtime.EnqueueAsync(new NextTurnCommand());
        await runtime.EnqueueAsync(new NextTurnCommand());
        await runtime.EnqueueAsync(new NextTurnCommand());
        await runtime.EnqueueAsync(new EndEncounterCommand());

        Assert.Contains(Effects(runtime, hero), e => e.EffectId == Chill);
        Assert.DoesNotContain(Effects(runtime, hero), e => e.EffectId == "Poisoned");
        Assert.Contains(Effects(runtime, goblin), e => e.EffectId == Chill);

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Short Rest", Array.Empty<string>()));
        Assert.Contains(Effects(runtime, hero), e => e.EffectId == Chill); // another rest

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Long Rest", Array.Empty<string>()));

        Assert.DoesNotContain(Effects(runtime, hero), e => e.EffectId == Chill);
        Assert.Contains(Effects(runtime, goblin), e => e.EffectId == Chill); // not the goblin's rest
        Assert.Contains($"{Chill} lifted", Last(session, "Rest"));
    }

    [Fact]
    public async Task APoolsOnlyRest_LeavesIt_Async()
    {
        var (runtime, hero, _, _) = await TableAsync(System("srd5e", "Long Rest"), Faint);
        await using var _ = runtime;
        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("Long Rest")));

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Long Rest", Array.Empty<string>(), PoolsOnly: true));

        Assert.Contains(Effects(runtime, hero), e => e.EffectId == Chill);
        Assert.Contains(Faint, SheetList(runtime, hero)); // and the sheet's own list is left too
    }

    [Fact]
    public async Task OnFourDegrees_TheDailyPrepMoment_EndsIt_AndDawnEndsADawnOne_Async()
    {
        var (runtime, hero, goblin, session) = await TableAsync(System("four-degrees", "dailyPrep"));
        await using var _ = runtime;
        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("dailyPrep")));
        await runtime.EnqueueAsync(Add(hero, "Dazzled", new EffectEnd("dawn")));
        await runtime.EnqueueAsync(Add(goblin, Chill, new EffectEnd("dailyPrep")));

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dawn"));
        Assert.Contains(Effects(runtime, hero), e => e.EffectId == Chill);
        Assert.DoesNotContain(Effects(runtime, hero), e => e.EffectId == "Dazzled");

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));

        Assert.DoesNotContain(Effects(runtime, hero), e => e.EffectId == Chill);
        Assert.Contains(Effects(runtime, goblin), e => e.EffectId == Chill);
        Assert.Contains($"{Chill} lifted", Last(session, "Rest"));
    }

    [Fact]
    public async Task Times_CountsDown_AndEndsAtTheThirdDailyPrep_NotTheSecond_Async()
    {
        var (runtime, hero, _, session) = await TableAsync(System("four-degrees", "dailyPrep"));
        await using var _ = runtime;
        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("dailyPrep", 3)));

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));
        Assert.Equal(new EffectEnd("dailyPrep", 2), Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill).EndsAt);
        Assert.Contains($"{Chill} (2 more to go)", Last(session, "Rest"));

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));
        Assert.Equal(new EffectEnd("dailyPrep", 1), Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill).EndsAt);

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));
        Assert.DoesNotContain(Effects(runtime, hero), e => e.EffectId == Chill);

        // Undoing the last one brings it back with one time left.
        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));
        Assert.Equal(new EffectEnd("dailyPrep", 1), Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill).EndsAt);
    }

    [Fact]
    public async Task UndoingTheRest_BringsTheStatusBack_AndAMomentOfAnotherNameDoesNotEndIt_Async()
    {
        var (runtime, hero, _, _) = await TableAsync(System("srd5e", "Long Rest"));
        await using var _ = runtime;
        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("Long Rest"), rounds: 5)); // an ending beats rounds: it is indefinite
        Assert.True(Assert.Single(Effects(runtime, hero)).IsIndefinite);

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dawn"));
        Assert.Single(Effects(runtime, hero));

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "long rest", Array.Empty<string>())); // any case
        Assert.Empty(Effects(runtime, hero));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));
        Assert.Equal(new EffectEnd("Long Rest"), Assert.Single(Effects(runtime, hero)).EndsAt);
    }

    [Fact]
    public async Task WhenItEnds_ACondition_ItImpliesAndLeaves_IsWrittenAsAStatus_Async()
    {
        var (runtime, hero, _, session) = await TableAsync(System("srd5e", "Long Rest"));
        await using var _ = runtime;
        await runtime.EnqueueAsync(Add(hero, Faint, new EffectEnd("Long Rest")));

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Long Rest", Array.Empty<string>()));

        Assert.DoesNotContain(Effects(runtime, hero), e => e.EffectId == Faint);
        Assert.Contains(Effects(runtime, hero), e => e.EffectId == "Prone");
        var line = Last(session, "Rest");
        Assert.Contains($"{Faint} lifted", line);
        Assert.Contains("Aria gained Prone", line);

        // One undo takes back the ending and what it wrote: the condition is back, the Prone it left is gone.
        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));
        Assert.Contains(Effects(runtime, hero), e => e.EffectId == Faint);
        Assert.DoesNotContain(Effects(runtime, hero), e => e.EffectId == "Prone");
    }

    [Fact]
    public async Task AnEndingStatusSurvivesASheetSavedAtTheTable_AndStillEndsAfterIt_Async()
    {
        var (runtime, hero, _, _) = await TableAsync(System("four-degrees", "dailyPrep"));
        await using var _ = runtime;
        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("dailyPrep", 2)));
        var loaded = new Dictionary<string, object>(runtime.GetActorDocument(hero.Id)!.Sheet);
        var edited = new ActorDocument { Id = hero.Id, CampaignId = hero.CampaignId, Name = "Aria", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player-1", Sheet = new Dictionary<string, object>(loaded) };
        edited.Sheet["level"] = 6L;

        await runtime.EnqueueAsync(new ReplaceActorCommand(edited, loaded, new CampaignAccess(hero.CampaignId, "dm", CampaignRole.DM), System("four-degrees", "dailyPrep")));

        var kept = Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill);
        Assert.Equal(new EffectEnd("dailyPrep", 2), kept.EndsAt);
        Assert.True(kept.IsIndefinite);
        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));
        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));
        Assert.Empty(Effects(runtime, hero));
    }

    [Fact]
    public async Task ASheetListEntryAndAStatusOfTheSameName_AreEndedWithoutDoubleSayingOrWritingWhatIsStillHeld_Async()
    {
        var (runtime, hero, _, session) = await TableAsync(System("srd5e", "Long Rest"), Faint, "fainting SPELL");
        await using var _ = runtime;
        await runtime.EnqueueAsync(Add(hero, Faint, new EffectEnd("Short Rest"))); // held by a status too, which a Long Rest does not end

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Long Rest", Array.Empty<string>()));

        Assert.Empty(SheetList(runtime, hero)); // both spellings leave the list
        Assert.Single(Effects(runtime, hero), e => e.EffectId == Faint);
        Assert.DoesNotContain(Effects(runtime, hero), e => e.EffectId == "Prone"); // still under it: nothing left behind
        Assert.DoesNotContain($"{Faint} lifted", Last(session, "Rest"));
    }

    [Fact]
    public async Task ASheetListEntryWithSeveralTimes_KeepsTheStatusOwnCount_WhenOneIsHeldToo_AndMakesOneWhenNot_Async()
    {
        var (runtime, hero, goblin, session) = await TableAsync(System("four-degrees", "dailyPrep", times: 3), Chill, "otherworldly CHILL");
        await using var _ = runtime;
        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("dailyPrep", 5)));

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));

        Assert.Empty(SheetList(runtime, hero));
        Assert.Equal(new EffectEnd("dailyPrep", 4), Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill).EndsAt); // its own count, counted once
        var line = Last(session, "Rest");
        Assert.Contains("(4 more to go)", line);
        Assert.DoesNotContain("(2 more to go)", line);
    }

    [Fact]
    public async Task ASheetListEntryTwice_BecomesOneStatus_Async()
    {
        var (runtime, hero, _, _) = await TableAsync(System("four-degrees", "dailyPrep", times: 3), Chill, "otherworldly CHILL");
        await using var _ = runtime;

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));

        Assert.Equal(new EffectEnd("dailyPrep", 2), Assert.Single(Effects(runtime, hero)).EndsAt);
    }

    // ---- A campaign condition set on the sheet page, with no table ----

    [Fact]
    public async Task ASheetListCondition_WithAMomentDefault_EndsAtThatMomentAtTheTable_AndLeavesTheList_Async()
    {
        var (runtime, hero, _, session) = await TableAsync(System("srd5e", "Long Rest"), Chill, "Prone");
        await using var _ = runtime;

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Short Rest", Array.Empty<string>()));
        Assert.Equal(new[] { Chill, "Prone" }, SheetList(runtime, hero));
        Assert.Equal("Touched by a wight", SheetConditions.ReasonOf(runtime.GetActorDocument(hero.Id)!.Sheet, Chill));

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Long Rest", Array.Empty<string>()));

        Assert.Equal(new[] { "Prone" }, SheetList(runtime, hero)); // a book condition has no ending and stays
        Assert.Null(SheetConditions.ReasonOf(runtime.GetActorDocument(hero.Id)!.Sheet, Chill));
        Assert.Contains($"{Chill} lifted", Last(session, "Rest"));

        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));

        Assert.Equal(new[] { Chill, "Prone" }, SheetList(runtime, hero));
        Assert.Equal("Touched by a wight", SheetConditions.ReasonOf(runtime.GetActorDocument(hero.Id)!.Sheet, Chill));
    }

    [Fact]
    public async Task ASheetListCondition_ThatNeedsSeveralTimes_IsCarriedIntoTheTableAsAStatusWithTheTimesLeft_Async()
    {
        var (runtime, hero, _, _) = await TableAsync(System("four-degrees", "dailyPrep", times: 3), Chill);
        await using var _ = runtime;

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));

        Assert.Empty(SheetList(runtime, hero));
        Assert.Equal(new EffectEnd("dailyPrep", 2), Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill).EndsAt);

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));
        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));
        Assert.Empty(Effects(runtime, hero));
    }

    [Fact]
    public async Task ASheetListConditionWhoseDefaultIsRounds_IsNotEndedByARest_Async()
    {
        var system = System("srd5e", "Long Rest", chillEnds: new ConditionEnding { Rounds = 3, Turn = "end" });
        var (runtime, hero, _, _) = await TableAsync(system, Chill);
        await using var _ = runtime;

        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Long Rest", Array.Empty<string>()));

        Assert.Equal(new[] { Chill }, SheetList(runtime, hero));
    }

    // ---- What a new status takes ----

    [Fact]
    public async Task ANewCampaignStatus_TakesExactlyTheEndingTheCallerPasses_NeverTheEntrysDefault_Async()
    {
        var (runtime, hero, goblin, session) = await TableAsync(System("srd5e", "Long Rest", times: 2));
        await using var _ = runtime;

        // The entry's default is a moment, but with no ending passed the status is what was sent: until removed.
        await runtime.EnqueueAsync(Add(hero, Chill));
        Assert.Null(Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill).EndsAt);
        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));

        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("Long Rest", 2)));
        Assert.Equal(new EffectEnd("Long Rest", 2), Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill).EndsAt);
        Assert.Contains("Aria gained Otherworldly chill.", Last(session, "StatusEffect"));
        Assert.Contains("lasts until Aria's Long Rest, which must come 2 more times.", Last(session, "StatusEffect"));

        // Undoing the add takes the status, ending and all, away.
        await runtime.EnqueueAsync(new UndoLastChangeCommand(hero.Id));
        Assert.Empty(Effects(runtime, hero));

        await runtime.EnqueueAsync(Add(goblin, Chill, new EffectEnd("Short Rest"))); // the caller's ending, not the entry's
        Assert.Equal(new EffectEnd("Short Rest", 1), Assert.Single(Effects(runtime, goblin), e => e.EffectId == Chill).EndsAt);
        Assert.Contains("It lasts until Goblin's next Short Rest.", Last(session, "StatusEffect"));

        // Rounds the caller chose are theirs.
        await runtime.EnqueueAsync(Add(goblin, Chill, rounds: 4));
        Assert.Contains(Effects(runtime, goblin), e => e.EffectId == Chill && e.EndsAt == null && e.RoundsRemaining == 4);
    }

    [Fact]
    public async Task NoRounds_WithoutTheFlag_StillMeansUntilRemoved_EvenForAConditionWithADefault_Async()
    {
        var (runtime, hero, _, session) = await TableAsync(System("srd5e", "Long Rest", times: 2));
        await using var _ = runtime;

        await runtime.EnqueueAsync(Add(hero, Chill)); // what the table panel's "∞" sends

        var effect = Assert.Single(Effects(runtime, hero));
        Assert.Null(effect.EndsAt);
        Assert.True(effect.IsIndefinite);
        Assert.Contains("It lasts until removed.", Last(session, "StatusEffect"));
        await runtime.EnqueueAsync(new RestCommand(hero.Id, "Long Rest", Array.Empty<string>()));
        Assert.Single(Effects(runtime, hero));
    }

    [Fact]
    public async Task AnEnding_IsStoredAsTheSystemWritesIt_CutToThirtyTimes_AndDroppedWhenItIsNoTimeOfTheTable_Async()
    {
        var (runtime, hero, goblin, _) = await TableAsync(System("srd5e", "Long Rest"));
        await using var _ = runtime;

        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("  long rest ", 99)));
        Assert.Equal(new EffectEnd("Long Rest", CampaignConditions.MaxTimes), Assert.Single(Effects(runtime, hero), e => e.EffectId == Chill).EndsAt);

        // Unknown, the initiative roll, and a turn word are no times of the table: the ending is dropped and the rounds given are the effect's.
        foreach (var bad in new[] { "Elevenses", "initiative", "turnEnd" })
        {
            await runtime.EnqueueAsync(Add(goblin, bad, new EffectEnd(bad), rounds: 3));
        }

        Assert.All(Effects(runtime, goblin), e => Assert.True(e.EndsAt == null && e.RoundsRemaining == 3, e.EffectId));
        Assert.Equal(3, Effects(runtime, goblin).Count);
    }

    [Fact]
    public async Task AMomentOnlyAScriptOffers_IsNoEnding_OnFourDegrees_Async()
    {
        var (runtime, hero, _, _) = await TableAsync(System("four-degrees", "dailyPrep"));
        await using var _ = runtime;

        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("avoidDeath")));
        await runtime.EnqueueAsync(Add(hero, "Dazzled", new EffectEnd("heroicRecovery")));

        Assert.All(Effects(runtime, hero), e => Assert.Null(e.EndsAt));
    }

    [Fact]
    public async Task ARoundsDefault_IsSentByThePanelAsRoundsAndTheTurnBoundary_NotLookedUpByTheTable_Async()
    {
        var system = System("srd5e", "Long Rest", chillEnds: new ConditionEnding { Rounds = 3, Turn = "start" });
        var (runtime, hero, _, _) = await TableAsync(system);
        await using var _ = runtime;

        await runtime.EnqueueAsync(Add(hero, Chill, rounds: 3, expiry: EffectExpiry.StartOfTurn));

        var effect = Assert.Single(Effects(runtime, hero));
        Assert.Equal((3, EffectExpiry.StartOfTurn, null), (effect.RoundsRemaining, effect.Expiry, effect.EndsAt));
    }

    // ---- Stored states, and the words ----

    [Fact]
    public void AnOldStoredEffect_WithNoEndsAt_ReadsBack_AndOneWithItRoundTrips()
    {
        var registry = new ComponentRegistry();
        registry.Register<ActiveEffectsComponent>();
        var key = registry.Snapshot(new object[] { new ActiveEffectsComponent() }).Keys.Single();
        var old = new Dictionary<string, object>
        {
            [key] = "{\"Effects\":[{\"EffectId\":\"Poisoned\",\"SourceId\":\"\",\"RoundsRemaining\":-1,\"Expiry\":1,\"AnchorId\":\"a1\"}]}"
        };

        var effect = registry.Hydrate(old).OfType<ActiveEffectsComponent>().Single().Effects.Single();

        Assert.Equal("Poisoned", effect.EffectId);
        Assert.Null(effect.EndsAt);
        Assert.Null(effect.Reason);

        var stored = registry.Snapshot(new object[] { new ActiveEffectsComponent { Effects = { effect with { EndsAt = new EffectEnd("dailyPrep", 7) } } } });
        var back = registry.Hydrate(stored).OfType<ActiveEffectsComponent>().Single().Effects.Single();
        Assert.Equal(new EffectEnd("dailyPrep", 7), back.EndsAt);
        Assert.Contains("dailyPrep", JsonDocument.Parse((string)stored[key]).RootElement.ToString());
    }

    [Fact]
    public async Task TheLogLines_AreSaidInEnglishRussianAndHebrew_Async()
    {
        var (runtime, hero, _, session) = await TableAsync(System("four-degrees", "dailyPrep"));
        await using var _ = runtime;
        string Say(string type, string language) => session.Events.Last(e => e.Type == type).Text(Localizer.For(language));

        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("dailyPrep")));
        Assert.Contains("It lasts until Aria's next Daily preparations.", Say("StatusEffect", "en"));
        // The moment's label is the system's own word, said as it is written (the existing moment lines do the same): only the words round it are the language's.
        Assert.Contains("ближайшего момента", Say("StatusEffect", "ru"));
        Assert.EndsWith("существо: Aria.", Say("StatusEffect", "ru"));
        Assert.Contains("עד האירוע הבא:", Say("StatusEffect", "he"));
        Assert.EndsWith("עבור Aria.", Say("StatusEffect", "he"));

        await runtime.EnqueueAsync(Add(hero, "Dazzled", new EffectEnd("dailyPrep", 7)));
        Assert.Contains("It lasts until Aria's Daily preparations, which must come 7 more times.", Say("StatusEffect", "en"));
        Assert.EndsWith("существо: Aria, раз осталось: 7.", Say("StatusEffect", "ru"));
        Assert.EndsWith("עבור Aria. מספר הפעמים שנותרו: 7.", Say("StatusEffect", "he"));

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));
        Assert.Contains($"{Chill} lifted", Say("Rest", "en"));
        Assert.Contains("Dazzled (6 more to go)", Say("Rest", "en"));
        Assert.Contains($"снято: {Chill}", Say("Rest", "ru"));
        Assert.Contains("Dazzled — раз осталось: 6", Say("Rest", "ru")); // no quotes, as the "lifted" line has none
        Assert.Contains($"הסרה: {Chill}", Say("Rest", "he"));
        Assert.Contains("Dazzled — מספר הפעמים שנותרו: 6", Say("Rest", "he"));
    }

    [Fact]
    public async Task ADeclaredMomentInTheLog_IsNamedAsTheReadersTranslationNamesIt_Async()
    {
        var system = System("four-degrees", "dailyPrep");
        var (runtime, hero, _, session) = await TableAsync(system);
        await using var _ = runtime;

        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("dailyPrep")));

        var logged = session.Events.Last(e => e.Type == "StatusEffect");
        Assert.Contains(logged.Parts.SelectMany(m => m.Kinds), kind => kind == $"{EventTerm.MomentKind}:dailyPrep");
        string Say(string language) => logged.Text(Localizer.For(language), Codex.Web.Services.EventTerms.For(system, Localizer.For(language), new Dictionary<string, string>()));
        Assert.Contains("until Aria's next Daily preparations", Say("en"));
        Assert.Contains("«Ежедневная подготовка»", Say("ru"));
        Assert.DoesNotContain("Daily preparations", Say("ru"));
        Assert.Contains(system.Localize("he").Moments.Single(m => m.Key == "dailyPrep").Label, Say("he"));
        Assert.DoesNotContain("Daily preparations", Say("he"));
    }

    [Fact]
    public async Task TheMomentLineOfAMomentButton_NamesTheMomentAsATerm_SoARussianOrHebrewLogIsNotMixed_Async()
    {
        var system = System("four-degrees", "dailyPrep");
        var (runtime, hero, _, session) = await TableAsync(system);
        await using var _ = runtime;

        await runtime.EnqueueAsync(new MomentCommand(hero.Id, "dailyPrep"));

        var logged = session.Events.Last(e => e.Type == "Rest");
        Assert.Contains(logged.Parts.SelectMany(m => m.Kinds), kind => kind == $"{EventTerm.MomentKind}:dailyPrep");
        string Say(string language) => logged.Text(Localizer.For(language), Codex.Web.Services.EventTerms.For(system, Localizer.For(language), new Dictionary<string, string>()));
        Assert.Contains("Daily preparations", Say("en"));
        Assert.Contains("Ежедневная подготовка", Say("ru"));
        Assert.DoesNotContain("Daily preparations", Say("ru"));
        Assert.Contains(system.Localize("he").Moments.Single(m => m.Key == "dailyPrep").Label, Say("he"));
        Assert.DoesNotContain("Daily preparations", Say("he"));
    }

    [Fact]
    public async Task ARestIsNamedAsARestTerm_AndTheRussianLineSaysIt_Async()
    {
        var (runtime, hero, _, session) = await TableAsync(System("srd5e", "Long Rest"));
        await using var _ = runtime;

        await runtime.EnqueueAsync(Add(hero, Chill, new EffectEnd("Long Rest")));

        var logged = session.Events.Last(e => e.Type == "StatusEffect");
        Assert.Equal("Длится до ближайшего момента «Long Rest», существо: Aria.", logged.Text(Localizer.For("ru")).Split(". ").Last());
        Assert.Contains(logged.Parts.SelectMany(m => m.Kinds), kind => kind == $"{EventTerm.RestKind}:Long Rest");
    }
}
