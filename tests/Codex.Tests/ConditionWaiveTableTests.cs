using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// The table's commands for a derived condition the GM waives (<see cref="WaiveConditionCommand"/>, <see cref="LiftWaiveCommand"/>) and for the reason a condition was set
/// for (docs/CONDITION_WAIVE_DESIGN.md): GM only, logged, undoable key by key, stored as a new map, and visible to the pages through the runtime's snapshot. Four Degrees' Encumbered
/// (Speed -10, Clumsy 1) is the real derived condition; its Speed is a stored Number field the conditions grant, so a waive has to settle it too.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class ConditionWaiveTableTests : IClassFixture<RavenDbFixture>, IAsyncLifetime, IDisposable
{
    private const string SystemId = "four-degrees";
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private readonly RavenDbService _dbService;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly ComponentRegistry _components;
    private readonly ContentRegistry _content = new();
    private readonly PluginLoader _loader;
    private SystemDefinition _system = null!;
    private CampaignRuntime _runtime = null!;
    private ActorDocument _brin = null!;
    private SessionDocument _session = null!;
    private string _campaignId = null!;

    public ConditionWaiveTableTests(RavenDbFixture fixture)
    {
        _dbService = fixture.Open("ConditionWaive_" + Guid.NewGuid());
        _actors = new ActorRepository(_dbService);
        _sessions = new RavenSessionRepository(_dbService);
        _components = new ComponentRegistry();
        _components.Register<ResourcePoolComponent>();
        _components.Register<AttributesComponent>();
        _components.Register<ActiveEffectsComponent>();
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_content));
    }

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries(SystemId, type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries(SystemId, type, Packs);
    }

    public async Task InitializeAsync()
    {
        await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = _loader.GetDefinition(SystemId)!;
        var resolver = new PackResolver(_content);
        var engine = new SheetRuleEngine(_system, resolver);
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "marshkin";
        sheet["background"] = "ferry-hand";
        sheet["class"] = "warden";
        sheet["level"] = 3L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 2L;
        sheet["inventory"] = new List<object> { "chest|qty:3", "chain-10-feet", "climbing-kit" }; // 8 Bulk: over the limit of 7
        sheet["HP"] = 20L;
        sheet["HP_Max"] = 20L;
        engine.Recompute(sheet);

        _campaignId = Guid.NewGuid().ToString();
        _brin = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = _campaignId, Name = "Brin", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player-1", Sheet = sheet };
        ActorSheetSync.ApplySheetToState(_brin, _system, _components);
        await _actors.SaveAsync(_brin);
        _session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = _campaignId, Status = SessionStatus.Live };
        await _sessions.SaveAsync(_session);
        _runtime = new CampaignRuntime(_campaignId, _actors, _components, NullLogger.Instance, _sessions, _session, system: _system) { Resolver = resolver };
        _runtime.Hydrate(new[] { _brin });
    }

    public async Task DisposeAsync() => await _runtime.DisposeAsync();

    public void Dispose() => _dbService.Dispose();

    private ActorDocument Doc => _runtime.GetActorDocument(_brin.Id)!;

    private async Task<List<string>> LogAsync() => (await _sessions.GetAsync(_session.Id))!.Events.Select(e => e.Description).ToList();

    private async Task<ActorDocument> StoredAsync() => (await _actors.GetVisibleAsync(_brin.Id, new CampaignAccess(_campaignId, "dm", CampaignRole.DM)))!;

    // Speed is a value the sheet works out (the conditions' -10 is in the evaluation, not stored on the sheet).
    private double Speed(IReadOnlyDictionary<string, object> sheet) =>
        Convert.ToDouble(new SheetRuleEngine(_system, new PackResolver(_content)).Evaluate(new Dictionary<string, object>(sheet)).Model!.Values["speed"], System.Globalization.CultureInfo.InvariantCulture);

    private Task Send(IRuntimeCommand command) => _runtime.EnqueueAsync(command);

    private Task Waive(string? reason = "carried by the mule", bool asGm = true, string condition = "Encumbered") =>
        Send(new WaiveConditionCommand(_brin.Id, condition, reason, "dm", asGm));

    private Task Lift(bool asGm = true) => Send(new LiftWaiveCommand(_brin.Id, "Encumbered", "dm", asGm));

    private Task Undo() => Send(new UndoLastChangeCommand(_brin.Id));

    private string? Undoable => _runtime.Snapshot.Actor(_brin.Id)!.UndoKind;

    // ---- GM only ----

    [Fact]
    public async Task TheGm_WaivesEncumbered_WithAReason_StoredAsAMap_LoggedWithTheirNameAndTheReason()
    {
        var encumberedSpeed = Speed(Doc.Sheet);

        await Waive("  carried by\nthe mule ");

        var waived = Assert.IsAssignableFrom<IDictionary<string, object>>(Doc.Sheet[SheetModel.WaivedConditionsKey]);
        Assert.Equal("carried by the mule", waived["Encumbered"]);
        Assert.Contains("dm waived Encumbered on Brin: carried by the mule.", await LogAsync());
        Assert.Equal("ConditionWaive", Undoable);
        // The sheet works Speed out without Encumbered's -10 now, in the table's copy and in the stored one.
        Assert.Equal(encumberedSpeed + 10, Speed(Doc.Sheet));
        var stored = await StoredAsync();
        Assert.Equal("carried by the mule", Assert.IsAssignableFrom<IDictionary<string, object>>(stored.Sheet[SheetModel.WaivedConditionsKey])["Encumbered"]);
        Assert.Equal(encumberedSpeed + 10, Speed(stored.Sheet));
    }

    [Fact]
    public async Task AWaiveWithNoReason_IsLoggedWithout_AndLiftingIsLogged()
    {
        await Waive(null);
        await Lift();

        var log = await LogAsync();
        Assert.Contains("dm waived Encumbered on Brin.", log);
        Assert.Contains("dm lifted the waiver of Encumbered on Brin.", log);
        Assert.False(Doc.Sheet.ContainsKey(SheetModel.WaivedConditionsKey));
    }

    [Fact]
    public async Task ANonGm_IsRefused_NothingChanges_TheRefusalIsLogged_AndThereIsNothingToUndo()
    {
        var before = new Dictionary<string, object>(Doc.Sheet);

        await Waive(asGm: false);
        await Lift(asGm: false);

        Assert.False(Doc.Sheet.ContainsKey(SheetModel.WaivedConditionsKey));
        Assert.True(before.Keys.All(k => YamlValues.SameValue(before[k], Doc.Sheet.GetValueOrDefault(k))));
        var log = await LogAsync();
        Assert.Equal(2, log.Count(l => l == "Only the GM can waive or lift Encumbered on Brin."));
        Assert.Null(Undoable);
    }

    [Fact]
    public async Task ANonGm_CannotLiftAWaive_TheGmMade()
    {
        await Waive();

        await Lift(asGm: false);

        Assert.Equal("carried by the mule", Assert.IsAssignableFrom<IDictionary<string, object>>(Doc.Sheet[SheetModel.WaivedConditionsKey])["Encumbered"]);
    }

    [Fact]
    public async Task AConditionTheSheetDoesNotDeriveByItself_CannotBeWaived()
    {
        await Waive(condition: "Prone");

        Assert.False(Doc.Sheet.ContainsKey(SheetModel.WaivedConditionsKey));
        Assert.Contains("Prone cannot be waived on Brin: the sheet does not work it out by itself.", await LogAsync());
        Assert.Null(Undoable);
    }

    // ---- What a waive does at the table ----

    [Fact]
    public async Task Lifting_MakesTheConditionApplyAgain_AndSettlesTheSpeedBack()
    {
        var encumberedSpeed = Speed(Doc.Sheet);
        await Waive();
        Assert.Equal(encumberedSpeed + 10, Speed(Doc.Sheet));

        await Lift();

        Assert.Equal(encumberedSpeed, Speed(Doc.Sheet));
        Assert.Contains(SheetConditions.Holding(_system, Doc.Sheet), h => h.Name == "Clumsy");
    }

    [Fact]
    public async Task ThePagesSnapshot_CarriesTheWaive_EvenOverAStaleCopyOfTheSheet()
    {
        var stale = new Dictionary<string, object>(_brin.Sheet); // the page's copy, from before the waive
        Assert.False(stale.ContainsKey(SheetModel.WaivedConditionsKey));

        await Waive("carried by the mule");

        var state = _runtime.Snapshot.Actor(_brin.Id)!;
        var lines = ConditionLines.Holding(_system, state.LiveView(_system, stale));
        var encumbered = Assert.Single(lines, l => l.Name == "Encumbered");
        Assert.True(encumbered is { Waived: true, Reason: "carried by the mule" });
        Assert.DoesNotContain(lines, l => l.Name == "Clumsy");

        await Lift();
        var after = ConditionLines.Holding(_system, _runtime.Snapshot.Actor(_brin.Id)!.LiveView(_system, stale));
        Assert.Single(after, l => l is { Name: "Encumbered", Waived: false });
    }

    // ---- Undo ----

    [Fact]
    public async Task Undo_RestoresExactlyThePreviousWaive_AndOnlyThatKeyAndWhatItSettled()
    {
        await Waive("mule");
        var afterFirst = new Dictionary<string, object>(Doc.Sheet);
        await Waive("cart"); // a new reason replaces the first

        await Undo();

        Assert.Equal("mule", SheetConditions.Waived(Doc.Sheet)["Encumbered"]);
        Assert.Null(Undoable); // only the last change is held
        // Only that key moved: every other key is as it was after the first waive.
        Assert.Equal(afterFirst.Keys.OrderBy(k => k), Doc.Sheet.Keys.OrderBy(k => k));
        foreach (var key in afterFirst.Keys.Where(k => k != SheetModel.WaivedConditionsKey)) Assert.True(YamlValues.SameValue(afterFirst[key], Doc.Sheet[key]), key);
    }

    // ---- A sheet page that is stale: it never brings back what the table cleared ----

    private async Task SavePage(Dictionary<string, object> loaded, Action<Dictionary<string, object>>? edit = null)
    {
        var edited = new ActorDocument { Id = _brin.Id, CampaignId = _campaignId, Name = "Brin", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player-1", Sheet = new Dictionary<string, object>(loaded) };
        edit?.Invoke(edited.Sheet);
        await Send(new ReplaceActorCommand(edited, new Dictionary<string, object>(loaded), new CampaignAccess(_campaignId, "dm", CampaignRole.DM), _system));
    }

    [Fact]
    public async Task ASheetPageLoadedWithAWaive_DoesNotBringItBack_WhenTheTableLiftedItAndThePageSavesAnotherEdit()
    {
        await Waive("mule");
        var loaded = new Dictionary<string, object>(Doc.Sheet);
        await Lift();

        await SavePage(loaded, s => s["HP"] = 15L);

        Assert.False(Doc.Sheet.ContainsKey(SheetModel.WaivedConditionsKey));
        Assert.Equal(15L, Convert.ToInt64(Doc.Sheet["HP"]));
        Assert.False((await StoredAsync()).Sheet.ContainsKey(SheetModel.WaivedConditionsKey));
        Assert.Contains(SheetConditions.Holding(_system, Doc.Sheet), h => h.Name == "Clumsy");
    }

    [Fact]
    public async Task ASheetPageLoadedWithAWaive_DoesNotBringItBack_WhenTheTableUndidIt()
    {
        await Waive("mule");
        var loaded = new Dictionary<string, object>(Doc.Sheet);
        await Undo();

        await SavePage(loaded, s => s["HP"] = 15L);

        Assert.False(Doc.Sheet.ContainsKey(SheetModel.WaivedConditionsKey));
    }

    [Fact]
    public async Task ASheetPageLoadedWithAListedConditionAndItsReason_DoesNotBringThemBack_WhenTheTableRemovedThem()
    {
        Doc.Sheet[SheetModel.ConditionsKey] = new List<object> { "Prone" };
        SheetConditions.SetReason(Doc.Sheet, "Prone", "Tripped on the root");
        var loaded = new Dictionary<string, object>(Doc.Sheet);
        await Send(new RemoveStatusEffectCommand(_brin.Id, "Prone"));

        await SavePage(loaded, s => s["HP"] = 15L);

        Assert.False(Doc.Sheet.ContainsKey(SheetModel.ConditionsKey));
        Assert.False(Doc.Sheet.ContainsKey(SheetModel.ConditionReasonsKey));
    }

    [Fact]
    public async Task ASheetPageLoadedBeforeAWaive_KeepsTheWaiveTheTableMade()
    {
        var loaded = new Dictionary<string, object>(Doc.Sheet);
        await Waive("mule");

        await SavePage(loaded, s => s["HP"] = 15L);

        Assert.Equal("mule", SheetConditions.Waived(Doc.Sheet)["Encumbered"]);
    }

    [Fact]
    public async Task AGmWhoSetsAWaiveOnThePage_SavesIt_AsTheirOwnChange()
    {
        var loaded = new Dictionary<string, object>(Doc.Sheet);

        await SavePage(loaded, s => SheetConditions.SetWaived(s, "Encumbered", "from the page"));

        Assert.Equal("from the page", SheetConditions.Waived(Doc.Sheet)["Encumbered"]);
    }

    [Fact]
    public async Task AddingAValuedConditionAlreadyHeld_WithAReason_SetsOrReplacesTheReason_AndKeepsTheLevel()
    {
        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", 1, "first"));

        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", 0, "  second "));

        Assert.Equal("second", SheetConditions.ReasonOf(Doc.Sheet, "Frightened"));
        Assert.Equal(1, _runtime.GetEntity(_brin.Id)!.Value.Get<ResourcePoolComponent>().Get("condition_frightened"));
        Assert.Contains(await LogAsync(), l => l.Contains("Reason: second."));

        await Undo();
        Assert.Equal("first", SheetConditions.ReasonOf(Doc.Sheet, "Frightened"));
    }

    [Fact]
    public async Task UndoOfAWaive_PutsTheSheetBackAsItWas_AndNoOtherKeyMoved()
    {
        var before = new Dictionary<string, object>(Doc.Sheet);

        await Waive("mule");
        await Undo();

        Assert.False(Doc.Sheet.ContainsKey(SheetModel.WaivedConditionsKey));
        Assert.Equal(before.Keys.OrderBy(k => k), Doc.Sheet.Keys.OrderBy(k => k));
        foreach (var key in before.Keys) Assert.True(YamlValues.SameValue(before[key], Doc.Sheet[key]), key);
        var stored = await StoredAsync();
        Assert.False(stored.Sheet.ContainsKey(SheetModel.WaivedConditionsKey));
        Assert.Equal(Speed(before), Speed(stored.Sheet));
    }

    [Fact]
    public async Task UndoOfALift_BringsTheWaiveBackWithItsReason()
    {
        await Waive("mule");
        await Lift();

        await Undo();

        Assert.Equal("mule", SheetConditions.Waived(Doc.Sheet)["Encumbered"]);
        Assert.Contains(SheetConditions.Holding(_system, Doc.Sheet, includeWaived: true), h => h is { Name: "Encumbered", Waived: true, WaiveReason: "mule" });
    }

    // ---- The reason of a manual condition ----

    private IReadOnlyList<EffectSnapshot> Effects => _runtime.Snapshot.Actor(_brin.Id)!.Effects;

    [Fact]
    public async Task AStatusWithAReason_KeepsItOnTheEffect_CleanedAndCut_AndSaysItInTheLog()
    {
        await Send(new AddStatusEffectCommand(_brin.Id, "Dazzled", "", 0, EffectExpiry.EndOfTurn, _brin.Id, null, "  Fairy\n curse  "));

        Assert.Equal("Fairy curse", Assert.Single(Effects, e => e.EffectId == "Dazzled").Reason);
        var log = await LogAsync();
        Assert.Contains(log, l => l.Contains("Brin gained Dazzled.") && l.Contains("Reason: Fairy curse."));

        await Send(new AddStatusEffectCommand(_brin.Id, "Sickened", "", 0, EffectExpiry.EndOfTurn, _brin.Id, null, new string('x', 120)));
        Assert.Equal(80, Assert.Single(Effects, e => e.EffectId == "Sickened").Reason!.Length);
    }

    [Fact]
    public async Task AStatusWithNoReason_SaysNothingOfOne()
    {
        await Send(new AddStatusEffectCommand(_brin.Id, "Dazzled", "", 0, EffectExpiry.EndOfTurn, _brin.Id, null, "   "));

        Assert.Null(Assert.Single(Effects, e => e.EffectId == "Dazzled").Reason);
        Assert.DoesNotContain(await LogAsync(), l => l.Contains("Reason:"));
    }

    [Fact]
    public async Task TheReasonOfAStatus_GoesWhenTheStatusIsRemoved_AndComesBackWithUndo()
    {
        await Send(new AddStatusEffectCommand(_brin.Id, "Dazzled", "", 0, EffectExpiry.EndOfTurn, _brin.Id, null, "Fairy curse"));
        await Send(new RemoveStatusEffectCommand(_brin.Id, "Dazzled"));
        Assert.DoesNotContain(Effects, e => e.EffectId == "Dazzled");

        await Undo();

        Assert.Equal("Fairy curse", Assert.Single(Effects, e => e.EffectId == "Dazzled").Reason);
    }

    [Fact]
    public async Task TheReasonOfAStatus_GoesWhenItExpires_AndUndoOfTheAddTakesItAway()
    {
        await Send(new AddStatusEffectCommand(_brin.Id, "Dazzled", "", 1, EffectExpiry.EndOfTurn, _brin.Id, null, "Fairy curse"));
        Assert.Equal("Fairy curse", Effects.Single(e => e.EffectId == "Dazzled").Reason);

        await Send(new AdvanceTurnCommand(_brin.Id));
        Assert.DoesNotContain(Effects, e => e.EffectId == "Dazzled");

        await Send(new AddStatusEffectCommand(_brin.Id, "Sickened", "", 0, EffectExpiry.EndOfTurn, _brin.Id, null, "Bad stew"));
        await Undo();
        Assert.DoesNotContain(Effects, e => e.EffectId == "Sickened");
    }

    [Fact]
    public async Task AValuedCondition_KeepsTheReasonOnTheSheet_FromTheRaiseThatStartedIt_UntilItEnds()
    {
        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", 1, "  Fairy\ncurse "));

        Assert.Equal("Fairy curse", SheetConditions.ReasonOf(Doc.Sheet, "Frightened"));
        Assert.Contains(await LogAsync(), l => l.Contains("Frightened is now 1.") && l.Contains("Reason: Fairy curse."));
        var shown = ConditionLines.Holding(_system, _runtime.Snapshot.Actor(_brin.Id)!.LiveView(_system, _brin.Sheet));
        Assert.Equal("Fairy curse", Assert.Single(shown, l => l.Name == "Frightened").Reason);

        // A later raise keeps the reason it started with, and says none again.
        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", 1, "another"));
        Assert.Equal("Fairy curse", SheetConditions.ReasonOf(Doc.Sheet, "Frightened"));

        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", -2));
        Assert.Null(SheetConditions.ReasonOf(Doc.Sheet, "Frightened"));
        Assert.False(Doc.Sheet.ContainsKey(SheetModel.ConditionReasonsKey));

        await Undo();
        Assert.Equal("Fairy curse", SheetConditions.ReasonOf(Doc.Sheet, "Frightened"));
    }

    [Fact]
    public async Task AValuedConditionThatFallsAwayAtTheEndOfTheTurn_ForgetsItsReason()
    {
        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", 1, "Fairy curse"));

        await Send(new AdvanceTurnCommand(_brin.Id)); // Frightened drops by 1 at the end of the turn: to 0

        Assert.Null(SheetConditions.ReasonOf(Doc.Sheet, "Frightened"));
        Assert.False(Doc.Sheet.ContainsKey(SheetModel.ConditionReasonsKey));
    }

    [Fact]
    public async Task ARaiseWithNoReason_LeavesNoOldReasonBehind()
    {
        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", 1, "Fairy curse"));
        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", -1));

        await Send(new AdjustConditionCommand(_brin.Id, "Frightened", 1));

        Assert.Null(SheetConditions.ReasonOf(Doc.Sheet, "Frightened"));
    }

    [Fact]
    public async Task ASheetListedCondition_LosesItsReason_WhenRemovedAtTheTable_AndUndoBringsBoth()
    {
        Doc.Sheet[SheetModel.ConditionsKey] = new List<object> { "Prone" };
        SheetConditions.SetReason(Doc.Sheet, "Prone", "Tripped on the root");

        await Send(new RemoveStatusEffectCommand(_brin.Id, "Prone"));

        Assert.Empty(SheetRuleEngine.RawList(Doc.Sheet, SheetModel.ConditionsKey));
        Assert.Null(SheetConditions.ReasonOf(Doc.Sheet, "Prone"));

        await Undo();

        Assert.Equal(new[] { "Prone" }, SheetRuleEngine.RawList(Doc.Sheet, SheetModel.ConditionsKey));
        Assert.Equal("Tripped on the root", SheetConditions.ReasonOf(Doc.Sheet, "Prone"));
    }
}
