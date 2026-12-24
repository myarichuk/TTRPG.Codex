using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Plugin.Abstractions.Dice;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// A hero point spent for a companion or familiar (docs/COMPANIONS_DESIGN.md, "Hero points for a companion"): the kinds declare <c>borrows</c>, so a reroll of the
/// companion's roll is offered, and takes its point from the owner's pool at the table; undoing it gives the point back; the log names whose point it was; and only
/// the GM, or a player who can edit both actors, may spend it. A kind with a pool of its own is unchanged. On the real four-degrees system.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class FourDegreesCompanionHeroPointTests : IClassFixture<RavenDbFixture>, IAsyncLifetime, IDisposable
{
    private readonly RavenDbService _dbService;
    private readonly ActorRepository _actors;
    private readonly RavenSessionRepository _sessions;
    private readonly ComponentRegistry _registry;
    private readonly ContentRegistry _content = new();
    private readonly PluginLoader _loader;

    public FourDegreesCompanionHeroPointTests(RavenDbFixture fixture)
    {
        _dbService = fixture.Open("CompanionHeroPoint_" + Guid.NewGuid());
        _actors = new ActorRepository(_dbService);
        _sessions = new RavenSessionRepository(_dbService);
        _registry = new ComponentRegistry();
        _registry.Register<ResourcePoolComponent>();
        _registry.Register<AttributesComponent>();
        _registry.Register<ActiveEffectsComponent>();
        _loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(_content));
    }

    public async Task InitializeAsync() => await _loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _dbService.Dispose();

    private SystemDefinition System => _loader.GetDefinition("four-degrees")!;

    private sealed class ScriptedRoller(params int[] faces) : IDiceRoller
    {
        private readonly Queue<int> _faces = new(faces);

        public DiceRollResult Roll(string expression)
        {
            var bonus = int.Parse(Regex.Match(expression, @"[+-]\d+$").Value, CultureInfo.InvariantCulture);
            var face = _faces.Dequeue();
            return new DiceRollResult(expression, new List<int> { face }, Array.Empty<int>(), bonus, face + bonus) { CheckDieIndex = 0 };
        }
    }

    private sealed record Table(CampaignRuntime Runtime, ActorDocument Owner, ActorDocument Companion, ActorDocument Familiar, ActorDocument Stray);

    private async Task<ActorDocument> SeedAsync(string campaignId, string name, string kind, string player, Action<Dictionary<string, object>> sheet)
    {
        var doc = new ActorDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Name = name, Kind = ActorKind.PlayerCharacter, OwnerUserId = player };
        doc.Sheet["kind"] = kind;
        doc.Sheet["level"] = 5L;
        doc.Sheet["HP"] = 30L;
        doc.Sheet["HP_Max"] = 30L;
        sheet(doc.Sheet);
        ActorSheetSync.ApplySheetToState(doc, System, _registry);
        await _actors.SaveAsync(doc);
        return doc;
    }

    /// <summary>Brin (player-brin) with a companion and a familiar linked to her; a companion of nobody; and, when asked, a companion of Brin's that another player owns.</summary>
    private async Task<Table> TableAsync(int heroPoints, string companionPlayer = "player-brin", params int[] faces)
    {
        var campaignId = Guid.NewGuid().ToString();
        var owner = await SeedAsync(campaignId, "Brin", "character", "player-brin", s => s["heroPoints"] = (long)heroPoints);
        var companion = await SeedAsync(campaignId, "Fang", "companion", companionPlayer, s => { s["link__owner"] = owner.Id; s["type"] = new List<object> { "wolf" }; });
        var familiar = await SeedAsync(campaignId, "Wisp", "familiar", "player-brin", s => s["link__master"] = owner.Id);
        var stray = await SeedAsync(campaignId, "Stray", "companion", "player-brin", s => s["type"] = new List<object> { "wolf" });
        var session = new SessionDocument { Id = Guid.NewGuid().ToString(), CampaignId = campaignId, Status = SessionStatus.Live, Title = "Live" };
        await _sessions.SaveAsync(session);
        var runtime = new CampaignRuntime(campaignId, _actors, _registry, NullLogger.Instance, _sessions, session, new RavenEncounterRepository(_dbService), new ScriptedRoller(faces), System);
        runtime.Hydrate(new[] { owner, companion, familiar, stray });
        return new Table(runtime, owner, companion, familiar, stray);
    }

    private static int HeroPoints(Table table, ActorDocument actor) => table.Runtime.Snapshot.Actor(actor.Id)!.Pool("heroPoints") ?? 0;

    private static async Task<RollLogEntry> RollAsync(Table table, ActorDocument actor, string player = "player-brin")
    {
        await table.Runtime.EnqueueAsync(new RollDiceCommand("1d20+7", actor.Id, player, false, "Perception", Dc: 18));
        return table.Runtime.Snapshot.RollLog.Last(r => r.ActorId == actor.Id);
    }

    [Fact]
    public void TheCompanionAndFamiliarKinds_BorrowTheHeroPointsOfTheirLink_AndTheCharacterHasItsOwn()
    {
        Assert.Empty(SystemDefinitionLoader.Validate(System));
        var companion = Assert.Single(System.SheetKinds.Single(k => k.Kind == "companion").Borrows);
        var familiar = Assert.Single(System.SheetKinds.Single(k => k.Kind == "familiar").Borrows);
        Assert.Equal(("heroPoints", "owner"), (companion.Pool, companion.Link));
        Assert.Equal(("heroPoints", "master"), (familiar.Pool, familiar.Link));
        Assert.Empty(System.SheetKinds.Single(k => k.Kind == "character").Borrows);
    }

    [Fact]
    public async Task ACompanionsReroll_IsOfferedWhenItIsLinkedToAnOwner_AndNotWhenNobodyIs()
    {
        var table = await TableAsync(2, faces: new[] { 5, 5, 5, 5 });
        await using var _ = table.Runtime;
        var companionRoll = await RollAsync(table, table.Companion);
        var familiarRoll = await RollAsync(table, table.Familiar);
        var strayRoll = await RollAsync(table, table.Stray);
        var ownerRoll = await RollAsync(table, table.Owner);

        Assert.Equal(table.Owner.Id, RollSpends.LenderOf(System, table.Companion.Sheet, "heroPoints"));
        Assert.Equal(table.Owner.Id, RollSpends.LenderOf(System, table.Familiar.Sheet, "heroPoints"));
        Assert.Single(RollSpends.Offered(System, companionRoll, table.Companion.Sheet));
        Assert.Single(RollSpends.Offered(System, familiarRoll, table.Familiar.Sheet));
        Assert.Empty(RollSpends.Offered(System, strayRoll, table.Stray.Sheet));
        Assert.Null(RollSpends.LenderOf(System, table.Owner.Sheet, "heroPoints"));
        Assert.Single(RollSpends.Offered(System, ownerRoll, table.Owner.Sheet));
    }

    [Fact]
    public async Task APlayerSpendsTheirOwnersHeroPoint_ForTheirCompanionsRoll_AndTheLogSaysWhoseItWas()
    {
        var table = await TableAsync(2, faces: new[] { 5, 19 });
        await using var _ = table.Runtime;
        var first = await RollAsync(table, table.Companion);

        var command = new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "player-brin");
        await table.Runtime.EnqueueAsync(command);

        Assert.Equal(RollSpendFailure.None, command.Failed);
        Assert.Equal(("success", 26), (command.Made!.Outcome, command.Made.Total));
        Assert.Equal(1, HeroPoints(table, table.Owner));
        Assert.Equal(table.Companion.Id, command.Made.ActorId);
        Assert.Equal(command.Made.Id, first.RerolledBy);
        // The point is stored on the owner's sheet, not only in the table's pool.
        Assert.Equal(1L, YamlValues.ToNumber(table.Runtime.GetActorDocument(table.Owner.Id)!.Sheet["heroPoints"]));

        var line = command.Describe(table.Runtime);
        Assert.Equal("Roll.RerolledFrom", line.Parts[0].Key);
        var text = line.Parts[0].Render(Codex.Localization.Localizer.For("en"));
        Assert.Contains("Paid by Brin: Hero Points, 1.", text);
        Assert.Contains(table.Owner.Id, line.ActorIds);
        Assert.Contains(table.Companion.Id, line.ActorIds);
    }

    [Fact]
    public async Task ARerollInAnImprovisedMove_GivesTheOwnersPointBack_WithTheMovesOneUndo()
    {
        var table = await TableAsync(2, faces: new[] { 5, 19 });
        await using var _ = table.Runtime;
        await table.Runtime.EnqueueAsync(new StartStoryCommand());
        var first = await RollAsync(table, table.Companion);
        await table.Runtime.EnqueueAsync(new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "player-brin"));
        await table.Runtime.EnqueueAsync(new ApplyDamageCommand(table.Owner.Id, "HP", 1, "dm"));
        await table.Runtime.EnqueueAsync(new FinishStoryCommand(table.Runtime.Snapshot.Story!.Id));

        await table.Runtime.EnqueueAsync(new UndoStoryCommand(table.Runtime.Snapshot.StoryTold!.Id));

        Assert.Equal(2, HeroPoints(table, table.Owner));
        Assert.Null(first.RerolledBy);
    }

    [Fact]
    public async Task UndoingTheCompanionsReroll_GivesTheOwnersPointBack_AndTheRollItsChanceAgain()
    {
        var table = await TableAsync(2, faces: new[] { 5, 19 });
        await using var _ = table.Runtime;
        var first = await RollAsync(table, table.Companion);
        await table.Runtime.EnqueueAsync(new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "player-brin"));
        Assert.Equal(1, HeroPoints(table, table.Owner));
        Assert.Equal("DiceRoll", table.Runtime.Snapshot.Actor(table.Companion.Id)!.UndoKind);

        var undo = new UndoLastChangeCommand(table.Companion.Id);
        await table.Runtime.EnqueueAsync(undo);

        Assert.Equal(2, HeroPoints(table, table.Owner));
        Assert.Equal(2L, YamlValues.ToNumber(table.Runtime.GetActorDocument(table.Owner.Id)!.Sheet["heroPoints"]));
        Assert.Null(first.RerolledBy);
        Assert.Null(table.Runtime.Snapshot.Actor(table.Companion.Id)!.UndoKind);
        Assert.Single(RollSpends.Offered(System, first, table.Companion.Sheet));
    }

    [Fact]
    public async Task UndoingTheCompanionsReroll_KeepsWhatTheOwnersSheetGainedSince_AndSaysWhoGotTheirPointBack()
    {
        var table = await TableAsync(2, faces: new[] { 5, 19 });
        await using var _ = table.Runtime;
        var first = await RollAsync(table, table.Companion);
        await table.Runtime.EnqueueAsync(new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "player-brin"));
        // The owner's sheet is edited meanwhile (a note, which is not part of what the reroll wrote).
        var live = table.Runtime.GetActorDocument(table.Owner.Id)!;
        var baseline = new Dictionary<string, object>(live.Sheet);
        var edited = new ActorDocument { Id = live.Id, CampaignId = live.CampaignId, Name = live.Name, Kind = live.Kind, OwnerUserId = live.OwnerUserId, Sheet = new Dictionary<string, object>(live.Sheet) };
        edited.Sheet["notes_since"] = "kept";
        await table.Runtime.EnqueueAsync(new ReplaceActorCommand(edited, baseline, new CampaignAccess(live.CampaignId, "owner", CampaignRole.DM), System));
        Assert.Equal(1, HeroPoints(table, table.Owner));

        var undo = new UndoLastChangeCommand(table.Companion.Id, "player-brin", AsGm: false);
        await table.Runtime.EnqueueAsync(undo);

        var sheet = table.Runtime.GetActorDocument(table.Owner.Id)!.Sheet;
        Assert.Equal(2, HeroPoints(table, table.Owner));
        Assert.Equal(2L, YamlValues.ToNumber(sheet["heroPoints"]));
        Assert.Equal("kept", sheet["notes_since"]);
        var parts = undo.Describe(table.Runtime).Parts;
        Assert.Equal(new[] { "Undo.Done", "Undo.Returned" }, parts.Select(p => p.Key));
        Assert.Contains("Brin", parts[1].Render(Codex.Localization.Localizer.For("en")));
    }

    [Fact]
    public async Task OnlyTheGm_OrAPlayerWhoOwnsBoth_MayTakeBackAPointThatWasTheOwners()
    {
        var table = await TableAsync(2, "player-cass", 5, 19);
        await using var _ = table.Runtime;
        var first = await RollAsync(table, table.Companion, "player-cass");
        await table.Runtime.EnqueueAsync(new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "dm", AsGm: true));
        Assert.Equal(1, HeroPoints(table, table.Owner));

        foreach (var user in new[] { "player-cass", "player-brin" })
        {
            var refused = new UndoLastChangeCommand(table.Companion.Id, user, AsGm: false);
            await table.Runtime.EnqueueAsync(refused);
            Assert.Equal("Undo.NotAllowed", refused.Describe(table.Runtime).Parts[0].Key);
            Assert.Equal(1, HeroPoints(table, table.Owner));
            Assert.NotNull(first.RerolledBy);
        }

        await table.Runtime.EnqueueAsync(new UndoLastChangeCommand(table.Companion.Id, "dm", AsGm: true));
        Assert.Equal(2, HeroPoints(table, table.Owner));
    }

    [Fact]
    public async Task ALinkToAnActorOfAnotherKind_OrToItself_LendsNothing()
    {
        var table = await TableAsync(2, faces: new[] { 5 });
        await using var _ = table.Runtime;
        IReadOnlyDictionary<string, object>? SheetOf(string id) => table.Runtime.GetActorDocument(id)?.Sheet;

        Assert.Equal(table.Owner.Id, RollSpends.LenderOf(System, table.Companion.Sheet, "heroPoints", table.Companion.Id, SheetOf));
        // The companion's link points at another companion: not the character the link declares.
        var wrong = new Dictionary<string, object>(table.Companion.Sheet) { ["link__owner"] = table.Stray.Id };
        Assert.Null(RollSpends.LenderOf(System, wrong, "heroPoints", table.Companion.Id, SheetOf));
        // And at itself.
        var self = new Dictionary<string, object>(table.Companion.Sheet) { ["link__owner"] = table.Companion.Id };
        Assert.Null(RollSpends.LenderOf(System, self, "heroPoints", table.Companion.Id, SheetOf));
        Assert.Null(RollSpends.LenderOf(System, self, "heroPoints", table.Companion.Id));
    }

    [Fact]
    public async Task TheUndoIsRefused_WhenTheOwnerHasSpentThePoolSince_SoNothingIsWipedOut()
    {
        var table = await TableAsync(2, faces: new[] { 5, 5, 19, 19 });
        await using var _ = table.Runtime;
        var companionRoll = await RollAsync(table, table.Companion);
        var ownerRoll = await RollAsync(table, table.Owner);
        await table.Runtime.EnqueueAsync(new RollSpendCommand(table.Companion.Id, companionRoll.Id, "heroPoint", "player-brin"));
        await table.Runtime.EnqueueAsync(new RollSpendCommand(table.Owner.Id, ownerRoll.Id, "heroPoint", "player-brin"));
        Assert.Equal(0, HeroPoints(table, table.Owner));

        var undo = new UndoLastChangeCommand(table.Companion.Id);
        await table.Runtime.EnqueueAsync(undo);

        Assert.Equal("Undo.Nothing", undo.Describe(table.Runtime).Parts[0].Key);
        Assert.Equal(0, HeroPoints(table, table.Owner));
        Assert.NotNull(companionRoll.RerolledBy);
    }

    [Fact]
    public async Task WhenTheOwnerHoldsNone_TheCompanionsRerollIsRefused_AndNothingChanges()
    {
        var table = await TableAsync(0, faces: new[] { 5 });
        await using var _ = table.Runtime;
        var first = await RollAsync(table, table.Companion);

        var command = new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "player-brin");
        await table.Runtime.EnqueueAsync(command);

        Assert.Equal(RollSpendFailure.Short, command.Failed);
        Assert.Null(first.RerolledBy);
        Assert.Single(table.Runtime.Snapshot.RollLog);
        Assert.Equal(0, HeroPoints(table, table.Owner));
    }

    [Fact]
    public async Task ACompanionOfNobody_CannotBeRerolled_ForAnyonesPoint()
    {
        var table = await TableAsync(2, faces: new[] { 5 });
        await using var _ = table.Runtime;
        var first = await RollAsync(table, table.Stray);

        var byPlayer = new RollSpendCommand(table.Stray.Id, first.Id, "heroPoint", "player-brin");
        var byGm = new RollSpendCommand(table.Stray.Id, first.Id, "heroPoint", "dm", AsGm: true);
        await table.Runtime.EnqueueAsync(byPlayer);
        await table.Runtime.EnqueueAsync(byGm);

        Assert.Equal(RollSpendFailure.NotOffered, byPlayer.Failed);
        Assert.Equal(RollSpendFailure.NotOffered, byGm.Failed);
        Assert.Equal(2, HeroPoints(table, table.Owner));
    }

    [Fact]
    public async Task APlayerWhoCannotEditTheOwner_CannotSpendTheOwnersPoint_ButTheGmCan()
    {
        // Fang is Cass's companion in this campaign, but Brin owns Fang's owner: Cass may roll for Fang, not spend Brin's point.
        var table = await TableAsync(2, "player-cass", 5, 19);
        await using var _ = table.Runtime;
        var first = await RollAsync(table, table.Companion, "player-cass");

        var cass = new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "player-cass");
        await table.Runtime.EnqueueAsync(cass);
        Assert.Equal(RollSpendFailure.NotAllowed, cass.Failed);
        Assert.Equal(2, HeroPoints(table, table.Owner));
        Assert.Null(first.RerolledBy);

        var stranger = new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "player-other");
        await table.Runtime.EnqueueAsync(stranger);
        Assert.Equal(RollSpendFailure.NotAllowed, stranger.Failed);

        var gm = new RollSpendCommand(table.Companion.Id, first.Id, "heroPoint", "dm", AsGm: true);
        await table.Runtime.EnqueueAsync(gm);
        Assert.Equal(RollSpendFailure.None, gm.Failed);
        Assert.Equal(1, HeroPoints(table, table.Owner));
    }

    [Fact]
    public async Task TheOwnersOwnReroll_StillSpendsTheirOwnPoint_AndALinkedKindWithAPoolOfItsOwnIsLeftAlone()
    {
        var table = await TableAsync(2, faces: new[] { 5, 19 });
        await using var _ = table.Runtime;
        var first = await RollAsync(table, table.Owner);

        var command = new RollSpendCommand(table.Owner.Id, first.Id, "heroPoint", "player-brin");
        await table.Runtime.EnqueueAsync(command);

        Assert.Equal(RollSpendFailure.None, command.Failed);
        Assert.Equal(1, HeroPoints(table, table.Owner));
        Assert.Equal("Roll.Rerolled", command.Describe(table.Runtime).Parts[0].Key);
    }

    private static string[] Errors(string yaml) => SystemDefinitionLoader.ErrorsOf(Assert.Throws<InvalidDataException>(() => SystemDefinitionLoader.Parse(yaml))).ToArray();

    private const string Borrowing = """
        id: borrowing
        name: Borrowing
        rollSpends: [{ key: lucky, label: Lucky, spend: { track: luck } }]
        sheetKinds:
          - kind: hero
            tracks: [{ key: luck, max: 3 }]
          - kind: pet
            links: [{ key: boss, kind: hero, label: Boss }]
            borrows: [{ pool: luck, link: boss }]
        """;

    [Fact]
    public void TheLoader_AcceptsABorrowedPool_AndRefusesOneThatCannotBeFound()
    {
        Assert.Empty(SystemDefinitionLoader.Validate(SystemDefinitionLoader.Parse(Borrowing)));

        Assert.Contains(Errors(Borrowing.Replace("link: boss }]", "link: nobody }]", StringComparison.Ordinal)), e => e.Contains("'nobody' is not a link of pet"));
        Assert.Contains(Errors(Borrowing.Replace("pool: luck,", "pool: fame,", StringComparison.Ordinal)), e => e.Contains("has no track called 'fame'"));
        Assert.Contains(Errors(Borrowing.Replace("kind: pet\n", "kind: pet\n    tracks: [{ key: luck, max: 1 }]\n", StringComparison.Ordinal)), e => e.Contains("a track of its own by that name"));
        Assert.Contains(Errors(Borrowing.Replace("borrows: [{ pool: luck, link: boss }]", "borrows: [{ pool: luck, link: boss }, { pool: luck, link: boss }]", StringComparison.Ordinal)),
            e => e.Contains("borrowed twice"));
        Assert.Contains(Errors(Borrowing.Replace("borrows: [{ pool: luck, link: boss }]", "borrows: [{ pool: luck }]", StringComparison.Ordinal)), e => e.Contains("needs a pool and a link"));
    }
}
