using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;

namespace Codex.Tests.Components;

/// <summary>
/// CC9 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (6.1, 6.2, 7.1): the GM's "Suggested here" row on a creature's panel, and the one list editor the place form and the encounter editor share.
/// A press adds exactly what the Lasts control would send left at its default; a valued condition is raised by one; the row is the GM's alone and says which source it comes from.
/// </summary>
public class SceneSuggestionTests : ComponentTestBase
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private const string Chill = "Otherworldly chill";   // ends at the next Long Rest
    private const string Burning = "Burning cold";       // two rounds, end of turn
    private const string Homesick = "Homesick";          // no ending
    private const string Curse = "Fairy curse";          // valued

    private static SystemDefinition System() =>
        SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml")).WithCampaignConditions(new[]
        {
            (new CampaignConditionDefinition { EntryId = "chill", Name = Chill, Ends = new ConditionEnding { Moment = "Long Rest" } }, new ConditionEffectDefinition()),
            (new CampaignConditionDefinition { EntryId = "burning", Name = Burning, Ends = new ConditionEnding { Rounds = 2, Turn = "end" } }, new ConditionEffectDefinition()),
            (new CampaignConditionDefinition { EntryId = "homesick", Name = Homesick }, new ConditionEffectDefinition()),
            (new CampaignConditionDefinition { EntryId = "fairy-curse", Name = Curse },
                new ConditionEffectDefinition { Value = new ConditionValueDefinition { Key = CampaignConditions.KeyOf("fairy-curse"), Max = "3" } })
        });

    private static SceneSource Scene(params string[] items) => new("Cellar ambush", items);

    private IRenderedComponent<TableCommandPanel> Panel(List<IRuntimeCommand> sent, List<Flash> flashes, SceneSource? scene, bool dm = true)
    {
        var actor = new ActorDocument { Id = "a1", Name = "Goblin", Kind = ActorKind.Monster, Sheet = new Dictionary<string, object> { ["HP"] = 7L, ["armorClass"] = 13L, ["speed"] = 30L } };
        var snapshot = new RuntimeSnapshot(null, Array.Empty<RollLogEntry>(), Array.Empty<SessionNote>(),
            new Dictionary<string, ActorStateSnapshot> { ["a1"] = new(new Dictionary<string, int>(), Array.Empty<EffectSnapshot>()) });
        return Render<TableCommandPanel>(p => p.Add(x => x.ActorId, "a1").Add(x => x.Name, "Goblin")
            .Add(x => x.Participant, new ParticipantSnapshot("a1", 10, 0, TurnState.Normal, false)).Add(x => x.IsDm, dm)
            .Add(x => x.Definition, System()).Add(x => x.Snapshot, snapshot).Add(x => x.Scene, scene)
            .Add(x => x.ActorsById, new Dictionary<string, ActorDocument> { ["a1"] = actor })
            .Add(x => x.Send, command => { sent.Add(command); return Task.CompletedTask; })
            .Add(x => x.OnMessage, EventCallback.Factory.Create<Flash>(this, flash => flashes.Add(flash))));
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<TableCommandPanel> cut, string condition) =>
        cut.FindAll(Id("scene-suggestion")).Single(b => b.GetAttribute("aria-label")!.Contains(condition));

    /// <summary>What the field's own Add sends for a name typed and left at its default Lasts: the yardstick a press must match.</summary>
    private static async Task<AddStatusEffectCommand> TypedAsync(IRenderedComponent<TableCommandPanel> cut, List<IRuntimeCommand> sent, string name)
    {
        sent.Clear();
        cut.Find(Id("condition-input")).Input(name);
        await cut.Find(Id("condition-add-btn")).ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Single(sent), Patience);
        return Assert.IsType<AddStatusEffectCommand>(sent[0]);
    }

    [Fact]
    public void TheRow_IsAGroup_LabelledWithTheSource_AboveTheConditionField_WithOneButtonEachNamedForTheCreature()
    {
        var cut = Panel(new List<IRuntimeCommand>(), new List<Flash>(), Scene("homebrew:chill", "Prone"));

        var row = cut.Find(Id("scene-suggestions"));
        Assert.Equal("group", row.GetAttribute("role"));
        var label = cut.Find("#" + row.GetAttribute("aria-labelledby"));
        Assert.Contains("Suggested here", label.TextContent);
        Assert.Contains("Cellar ambush", label.TextContent);
        Assert.Equal(label.TextContent.Trim(), cut.Find(Id("scene-label")).TextContent.Trim());
        Assert.Equal(new[] { "⁨Otherworldly chill⁩", "⁨Prone⁩" }.Select(n => $"Add {n} to ⁨Goblin⁩"), cut.FindAll(Id("scene-suggestion")).Select(b => b.GetAttribute("aria-label")));
        Assert.Equal(new[] { Chill, "Prone" }, cut.FindAll(Id("scene-suggestion")).Select(b => b.TextContent.Trim()));
        // Above the field the GM types into.
        var html = cut.Markup;
        Assert.True(html.IndexOf("scene-suggestions", StringComparison.Ordinal) < html.IndexOf("condition-input", StringComparison.Ordinal));
    }

    [Fact]
    public void NoRow_ForAPlayer_ForNoScene_OrWhenEveryEntryIsStale()
    {
        Assert.Empty(Panel(new List<IRuntimeCommand>(), new List<Flash>(), Scene("Prone"), dm: false).FindAll(Id("scene-suggestions")));
        Assert.Empty(Panel(new List<IRuntimeCommand>(), new List<Flash>(), null).FindAll(Id("scene-suggestions")));
        Assert.Empty(Panel(new List<IRuntimeCommand>(), new List<Flash>(), Scene("homebrew:deleted", "Not a condition")).FindAll(Id("scene-suggestions")));
    }

    [Fact]
    public void AStaleEntry_IsSkipped_WhileTheOthersStay()
    {
        var cut = Panel(new List<IRuntimeCommand>(), new List<Flash>(), Scene("homebrew:deleted", "Prone"));

        Assert.Equal("Prone", Assert.Single(cut.FindAll(Id("scene-suggestion"))).TextContent.Trim());
    }

    [Fact]
    public async Task APressOnACampaignConditionWithAMoment_SendsWhatTheLastsControlWouldAtItsDefault()
    {
        var sent = new List<IRuntimeCommand>();
        var flashes = new List<Flash>();
        var cut = Panel(sent, flashes, Scene("homebrew:chill"));

        await Button(cut, Chill).ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Single(sent), Patience);
        var pressed = Assert.IsType<AddStatusEffectCommand>(sent[0]);
        var typed = await TypedAsync(cut, sent, Chill);
        Assert.Equal((typed.EffectId, typed.Rounds, typed.Expiry, typed.EndsAt, typed.UseDefaultEnding, typed.Reason, typed.HeldBy),
            (pressed.EffectId, pressed.Rounds, pressed.Expiry, pressed.EndsAt, pressed.UseDefaultEnding, pressed.Reason, pressed.HeldBy));
        Assert.Equal(new EffectEnd("Long Rest", 1), pressed.EndsAt);
        Assert.Equal(("a1", "a1", string.Empty), (pressed.ActorId, pressed.AnchorActorId, pressed.SourceId));
        var flash = Assert.Single(flashes);
        Assert.Contains(Chill, flash.Text);
        Assert.Contains("Goblin", flash.Text);
        Assert.Contains("added", flash.Text);
    }

    [Fact]
    public async Task APressOnABookCondition_AndOnOneThatCountsRounds_AndOnOneWithNoEnding_AllMatchTheTypedDefault()
    {
        foreach (var (item, name) in new[] { ("Prone", "Prone"), ("homebrew:burning", Burning), ("homebrew:homesick", Homesick) })
        {
            var sent = new List<IRuntimeCommand>();
            var cut = Panel(sent, new List<Flash>(), Scene(item));

            await Button(cut, name).ClickAsync(new());

            cut.WaitForAssertion(() => Assert.Single(sent), Patience);
            var pressed = Assert.IsType<AddStatusEffectCommand>(sent[0]);
            var typed = await TypedAsync(cut, sent, name);
            Assert.Equal((typed.EffectId, typed.Rounds, typed.Expiry, typed.EndsAt, typed.UseDefaultEnding), (pressed.EffectId, pressed.Rounds, pressed.Expiry, pressed.EndsAt, pressed.UseDefaultEnding));
        }
    }

    [Fact]
    public async Task APressOnAValuedCondition_RaisesItByOne_AndTheFlashSaysSo()
    {
        var sent = new List<IRuntimeCommand>();
        var flashes = new List<Flash>();
        var cut = Panel(sent, flashes, Scene("homebrew:fairy-curse"));

        await Button(cut, Curse).ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Single(sent), Patience);
        var adjust = Assert.IsType<AdjustConditionCommand>(sent[0]);
        Assert.Equal(("a1", Curse, 1), (adjust.ActorId, adjust.Condition, adjust.Delta));
        var flash = Assert.Single(flashes);
        Assert.Contains("raised by 1", flash.Text);
        Assert.Contains(Curse, flash.Text);
    }

    // ---- The list editor the place form and the encounter editor share ----

    private IRenderedComponent<ConditionListField> Field(List<string> items, int[]? changes = null) =>
        Render<ConditionListField>(p => p.Add(x => x.Definition, System()).Add(x => x.Items, items).Add(x => x.Label, "Conditions").Add(x => x.Hint, "Hint")
            .Add(x => x.OnChanged, EventCallback.Factory.Create(this, () => { if (changes != null) changes[0]++; })));

    [Fact]
    public void ThePicker_ListsTheBookFirst_ThenTheCampaignsLabelledAsInTheTablesPicker_AndLeavesOutWhatIsListed()
    {
        var cut = Field(new List<string> { "Prone", "homebrew:chill" });

        var options = cut.FindAll(Id("condition-list-pick") + " option").Skip(1).Select(o => (o.GetAttribute("value"), o.TextContent)).ToList();

        Assert.DoesNotContain(options, o => o.Item1 == "Prone" || o.Item1 == Chill);
        var first = options.FindIndex(o => o.Item2.EndsWith("(Campaign condition)"));
        Assert.True(first > 0);
        Assert.All(options.Skip(first), o => Assert.EndsWith("(Campaign condition)", o.Item2));
        Assert.Contains(options, o => o.Item1 == Homesick);
        Assert.Contains(options.Take(first), o => o.Item1 == "Blinded");
    }

    [Fact]
    public void Adding_StoresTheRulesNameOrTheEntryId_AndRemovingTakesItOffByAnAccessibleName()
    {
        var items = new List<string>();
        var changes = new[] { 0 };
        var cut = Field(items, changes);

        cut.Find(Id("condition-list-pick")).Change("Prone");
        cut.Find(Id("condition-list-add")).Click();
        cut.Find(Id("condition-list-pick")).Change(Homesick);
        cut.Find(Id("condition-list-add")).Click();

        Assert.Equal(new[] { "Prone", "homebrew:homesick" }, items);
        Assert.Equal(2, changes[0]);
        // A campaign condition is shown by its name, never its id.
        var shown = cut.FindAll(Id("condition-list-item")).Select(i => i.TextContent).ToList();
        Assert.Contains(shown, t => t.Contains(Homesick) && !t.Contains("homebrew:"));

        var remove = cut.FindAll(Id("condition-list-remove")).Single(b => b.GetAttribute("aria-label")!.Contains(Homesick));
        Assert.Equal($"Remove ⁨{Homesick}⁩", remove.GetAttribute("aria-label"));
        remove.Click();

        Assert.Equal(new[] { "Prone" }, items);
        Assert.Equal(3, changes[0]);
    }

    [Fact]
    public void AnItemThatNamesNothingAnyMore_SaysSo_AndCanStillBeRemoved()
    {
        var items = new List<string> { "homebrew:deleted-long-ago", "Prone" };
        var cut = Field(items);

        Assert.Contains("no longer in the rules", Assert.Single(cut.FindAll(Id("condition-list-gone"))).TextContent);
        var stale = cut.FindAll(Id("condition-list-item")).First();
        Assert.Contains("deleted-long-ago", stale.TextContent);
        stale.QuerySelector("button")!.Click();

        Assert.Equal(new[] { "Prone" }, items);
        Assert.Empty(cut.FindAll(Id("condition-list-gone")));
    }

    [Fact]
    public void ARenamedCampaignCondition_IsShownByItsNewName_WhileTheListKeepsTheEntryId()
    {
        var items = new List<string> { "homebrew:chill" };
        var renamed = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"))
            .WithCampaignConditions(new[] { (new CampaignConditionDefinition { EntryId = "chill", Name = "Winter's breath" }, new ConditionEffectDefinition()) });

        var cut = Render<ConditionListField>(p => p.Add(x => x.Definition, renamed).Add(x => x.Items, items).Add(x => x.Label, "Conditions"));

        Assert.Contains("Winter's breath", cut.Find(Id("condition-list-item")).TextContent);
        Assert.Equal(new[] { "homebrew:chill" }, items);
    }
}
