using Bunit;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>CC8 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (5.4): how the world builder's review panel shows a campaign condition draft: the effects in words, the value and how it steps down, what it
/// brings and the ending, in the words the table and the homebrew form use (<c>ConditionWords</c>), with the draft's problems said with their names isolated.</summary>
public class WorldProposalConditionTests : ComponentTestBase
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly BookTestCatalog Catalog = new();

    private static WorldDraft Curse() => new()
    {
        Ref = "c", Kind = DraftKinds.Homebrew, Type = "condition", Name = "Fairy curse", OutlineName = "Fairy curse", Body = "The fair folk took offence. Your luck sours.",
        Properties =
        {
            ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "check", ["amount"] = "-value" }, new Dictionary<string, object> { ["target"] = "speed", ["amount"] = -10L } },
            ["value"] = new Dictionary<string, object> { ["max"] = 3L, ["decrease"] = new Dictionary<string, object> { ["on"] = "Long Rest", ["by"] = 1L } },
            ["implies"] = new List<object> { "Charmed" }
        }
    };

    private static WorldDraft Chill() => new()
    {
        Ref = "d", Kind = DraftKinds.Homebrew, Type = "condition", Name = "Otherworldly chill", OutlineName = "Otherworldly chill", Body = "The cold of the grave.",
        Properties =
        {
            ["modifiers"] = new List<object> { new Dictionary<string, object> { ["target"] = "speed", ["amount"] = -10L } },
            ["ends"] = new Dictionary<string, object> { ["moment"] = "Long Rest" }
        }
    };

    private IRenderedComponent<WorldProposalPanel> Open(string name, WorldDraft draft, string culture = "en")
    {
        Services.AddSingleton(Localizer.For(culture));
        var context = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c1", SystemId = "srd5e", Name = "Salt" },
            Access = new CampaignAccess("c1", "dm", CampaignRole.DM),
            UserId = "dm",
            System = Catalog.GetLocalizedDefinition("srd5e", culture),
            Actors = [],
            AllActors = [],
            ReloadAsync = () => Task.CompletedTask,
            Notify = _ => { },
            AccessChangedAsync = () => Task.CompletedTask
        };
        var bundle = new WorldBundle();
        bundle.Drafts.Add(draft);
        var cut = Render<WorldProposalPanel>(p =>
        {
            p.Add(x => x.Proposal, bundle);
            p.AddCascadingValue(context);
        });
        var index = cut.FindAll(Id("world-proposal-entry")).ToList().FindIndex(e => e.QuerySelector(".wb-entry-name")!.TextContent == name);
        cut.FindAll(Id("world-proposal-open"))[index].Click();
        cut.WaitForState(() => cut.FindAll(Id("world-reader")).Count == 1, Patience);
        return cut;
    }

    [Fact]
    public void TheCard_ShowsTheEffectsInWords_TheValueAndHowItStepsDown_AndWhatItBrings()
    {
        var cut = Open("Fairy curse", Curse());

        var effects = cut.Find(Id("world-condition-effects")).QuerySelectorAll("li").Select(li => li.TextContent).ToList();
        Assert.Contains(effects, e => e.Contains("for each step of its value"));
        Assert.Contains(effects, e => e.Contains("−10"));
        Assert.Contains("Its value goes up to 3", effects);
        Assert.Contains("Brings Charmed", effects);
        Assert.Contains("Steps down by 1 at", cut.Find(Id("world-condition-ends")).TextContent);
        Assert.Contains("Long Rest", cut.Find(Id("world-condition-ends")).TextContent);
        // The description is the entry's text, shown below.
        Assert.Contains("The fair folk took offence.", cut.Find(Id("world-review-body")).TextContent);
        // Not the raw JSON of a plain homebrew entry's fields.
        Assert.Empty(cut.FindAll(Id("world-reader-fields")));
    }

    [Fact]
    public void TheCard_ShowsTheEndingOfAConditionThatEndsAtAMoment()
    {
        var cut = Open("Otherworldly chill", Chill());

        Assert.Contains("Until the creature's next", cut.Find(Id("world-condition-ends")).TextContent);
        Assert.Contains("Long Rest", cut.Find(Id("world-condition-ends")).TextContent);
        Assert.Single(cut.Find(Id("world-condition-effects")).QuerySelectorAll("li"));
    }

    [Fact]
    public void ACondition_WithNoNumbers_SaysItIsOnlyText_AndEndsWhenRemoved()
    {
        var draft = Chill();
        draft.Properties.Clear();

        var cut = Open("Otherworldly chill", draft);

        Assert.Contains("No numbers", cut.Find(Id("world-condition-plain")).TextContent);
        Assert.Empty(cut.FindAll(Id("world-condition-effects")));
        Assert.Contains("Until removed", cut.Find(Id("world-condition-ends")).TextContent);
    }

    [Fact]
    public void AFieldTheTypeDeclares_IsStillListedBesideTheCard_ButTheFourKeysAreNotShownAsJson()
    {
        var draft = Chill();
        draft.Properties["note"] = "Seen at dusk.";

        var cut = Open("Otherworldly chill", draft);

        var fields = cut.Find(Id("world-reader-fields")).TextContent;
        Assert.Contains("Seen at dusk.", fields);
        Assert.DoesNotContain("modifiers", fields);
        Assert.NotEmpty(cut.FindAll(Id("world-condition-card")));
    }

    [Fact]
    public void ARussianReader_ReadsTheEffectsInTheirOwnWords()
    {
        var cut = Open("Fairy curse", Curse(), "ru");

        Assert.Contains("Влечёт за собой",string.Join(" ", cut.Find(Id("world-condition-effects")).QuerySelectorAll("li").Select(li => li.TextContent)));
    }
}
