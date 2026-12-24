using Bunit;
using Codex.Rules;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>The panel of an improvised move: what each viewer sees of it, and what a line typed in it becomes.</summary>
public class StoryPanelTests : ComponentTestBase
{
    private static readonly SystemDefinition Srd = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));

    private static readonly Dictionary<string, ActorDocument> Actors = new[]
    {
        new ActorDocument { Id = "grog", Name = "Grog", Kind = ActorKind.PlayerCharacter, OwnerUserId = "player", Visibility = ActorVisibility.Known },
        new ActorDocument { Id = "snik", Name = "Snik", Kind = ActorKind.Monster, Visibility = ActorVisibility.Known }
    }.ToDictionary(a => a.Id);

    private static readonly SessionEvent Hit = SessionEvent.From("Damage", new[] { EventMessage.Of("Story.Line", "Snik took 3 damage.") }, new[] { "snik" }, new[] { EventMessage.Of("Story.Line", "Snik was hurt.") });

    private static readonly RuntimeSnapshot Playing = new(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
        Actors.Keys.ToDictionary(id => id, _ => new ActorStateSnapshot(new Dictionary<string, int> { ["HP"] = 7 }, Array.Empty<EffectSnapshot>())), Story: new StoryNow("s", null, false, new[] { Hit }));

    private readonly List<IRuntimeCommand> _sent = new();

    private IRenderedComponent<StoryPanel> Panel(string user, bool dm, RuntimeSnapshot? snapshot = null) => Render<StoryPanel>(p => p
        .Add(x => x.Snapshot, snapshot ?? Playing).Add(x => x.Access, new CampaignAccess("c", user, dm ? CampaignRole.DM : CampaignRole.Player)).Add(x => x.CurrentUserId, user).Add(x => x.ActorsById, Actors)
        .Add(x => x.Send, command => { _sent.Add(command); return Task.FromResult(true); }));

    private static void Say(IRenderedComponent<StoryPanel> cut, string text, string dice)
    {
        cut.Find(Id("story-text")).Input(text);
        cut.Find(Id("story-dice")).Input(dice);
        cut.Find(Id("story-form")).Submit();
    }

    [Fact]
    public void ALine_IsWords_DiceToRoll_OrWhatRealDiceCameTo()
    {
        var cut = Panel("player", dm: false);
        Say(cut, "Swings from the chandelier", "");
        Say(cut, "Swings from the chandelier", "17");
        Say(cut, "Swings from the chandelier", "2d6+3");

        Assert.Equal(new IRuntimeCommand[]
        {
            new TellStoryCommand("player", false, "grog", "Swings from the chandelier"),
            new TellStoryCommand("player", false, "grog", "Swings from the chandelier", 17)
        }, _sent.Take(2));
        Assert.True(_sent[2] is RollDiceCommand { Expression: "2d6+3", ActorId: "grog", Label: "Swings from the chandelier", IsSecret: false });
        Assert.Equal("", cut.Find(Id("story-text")).GetAttribute("value"));

        Say(cut, "", "17");
        Assert.Equal(3, _sent.Count);
        Assert.Single(cut.FindAll(Id("story-text-error")));
    }

    [Fact]
    public void APlayer_SeesTheMove_WithoutTheGmsControlsOrNumbers()
    {
        var player = Panel("player", dm: false);
        Assert.Contains("Snik was hurt.", player.Find(Id("story-lines")).TextContent);
        foreach (var gms in new[] { "story-done", "story-name", "story-change", "story-who" }) Assert.Empty(player.FindAll(Id(gms)));

        // Someone with no character at the table only watches.
        Assert.Empty(Panel("guest", dm: false).FindAll(Id("story-form")));

        Assert.Contains("3 damage", Panel("gm", dm: true).Find(Id("story-lines")).TextContent);
    }

    [Fact]
    public void Done_ThenOneUndo_AreTheGms()
    {
        var cut = Panel("gm", dm: true);
        cut.Find(Id("story-done")).Click();
        Assert.Equal(new FinishStoryCommand("s"), _sent.Single());

        var over = Playing with { Story = null, StoryTold = new StoryTold("s", "Chandelier", true) };
        Assert.Empty(Panel("player", dm: false, over).FindAll(Id("story-told")));
        cut = Panel("gm", dm: true, over);
        Assert.Contains("Chandelier", cut.Find(Id("story-told")).TextContent);
        cut.Find(Id("story-undo")).Click();
        Assert.Equal(new UndoStoryCommand("s"), _sent[^1]);
        cut.Find(Id("story-dismiss")).Click();
        Assert.Empty(cut.FindAll(Id("story-told")));
    }

    [Fact]
    public void SomeoneOutsideTheOrder_HasTheSameControls_WithoutATurn()
    {
        Services.AddSingleton<IContentRegistry>(new ContentRegistry());
        var snapshot = Playing with { Actors = new Dictionary<string, ActorStateSnapshot> { ["snik"] = Playing.Actors["snik"] with { Carried = new[] { "torch|qty:2" } } } };
        var cut = Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "snik").Add(x => x.Name, "Snik").Add(x => x.IsDm, true).Add(x => x.Definition, Srd).Add(x => x.Snapshot, snapshot)
            .Add(x => x.ActorsById, Actors).Add(x => x.Library, Codex.Rules.NullEntryResolver.Instance).Add(x => x.Send, command => { _sent.Add(command); return Task.CompletedTask; }));

        Assert.Empty(cut.FindAll(Id("remove-participant-btn")));
        cut.Find(Id("items-open")).Click();
        Assert.Contains("× 2", cut.Find(Id("carried-item")).TextContent);
        cut.Find(Id("item-less")).Click();
        Assert.True(Assert.Single(_sent) is ChangeItemCommand { ActorId: "snik", ItemId: "torch", Count: -1 });
    }
}
