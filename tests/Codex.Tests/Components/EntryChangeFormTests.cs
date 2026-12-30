using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>The homebrew form on a book's entry (docs/ENTRY_CHANGES_DESIGN.md): it says when the change counts, shows what was changed, and stores that and nothing else.</summary>
public class EntryChangeFormTests : ComponentTestBase
{
    private readonly IHomebrewRepository homebrew = Substitute.For<IHomebrewRepository>();
    private IReadOnlyList<EntryChange> stored = [];
    private bool someoneElseSaved;

    private static ContentEntry Spell() => new()
    {
        Id = "chill", Type = "spell", SystemId = "srd5e", PackId = "base", Name = "Chill", Description = "Range 60 feet. It is cold.",
        Properties = new() { ["level"] = 1L, ["range"] = "60 feet" }
    };

    private IRenderedComponent<HomebrewWizard> Open(bool fightRunning = false)
    {
        var definition = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("srd5e").Returns(definition);
        var registry = new ContentRegistry();
        registry.RegisterEntry(Spell(), 0);
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(Task.FromResult<IEnumerable<HomebrewEntryDocument>>([]));
        homebrew.TryChangeEntryAsync(Arg.Any<CampaignAccess>(), "", "", "", null!).ReturnsForAnyArgs(call =>
        {
            var next = call.ArgAt<Func<IReadOnlyList<EntryChange>, IReadOnlyList<EntryChange>?>>(4)(someoneElseSaved ? [new EntryChange { Field = "range", Was = "\"60 feet\"", Now = "\"1 mile\"" }] : []);
            if (next == null) return false;
            stored = next;
            return true;
        });
        Services.AddSingleton(Localizer.For("en"));
        Services.AddSingleton(homebrew);
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(catalog);
        Services.AddLogging();
        var library = new CampaignLibrary(registry, homebrew, catalog);
        Services.AddSingleton(library);
        var access = new CampaignAccess("c1", "dm", CampaignRole.DM);
        Services.AddSingleton(new CampaignConditionsService(catalog, homebrew, NullLogger<CampaignConditionsService>.Instance, Substitute.For<IActorRepository>(), (_, _) => Task.FromResult<CampaignAccess?>(access), new ComponentRegistry()));
        Services.AddSingleton(new AiFeatures(null!, registry, catalog));
        Services.AddSingleton(new ArtService(null!, homebrew, null!, null!, null!, null!));
        var context = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c1", SystemId = "srd5e", Name = "Salt", OwnerId = "dm" }, Access = access, UserId = "dm", System = definition,
            Actors = [], AllActors = [], ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<HomebrewWizard>(p => p.AddCascadingValue(context));
        cut.InvokeAsync(async () => await cut.Instance.OpenChangeAsync((await library.GetAsync(context.Campaign, access, "spell", "chill"))!, fightRunning)).GetAwaiter().GetResult();
        return cut;
    }

    private static void Review(IRenderedComponent<HomebrewWizard> cut) => cut.Find("[data-testid=wizard-step-review]").Click();

    private static void SetRange(IRenderedComponent<HomebrewWizard> cut, string value)
    {
        foreach (var step in cut.FindAll("[data-testid^=wizard-step-]").Select(s => s.GetAttribute("data-testid")).ToList())
        {
            cut.Find($"[data-testid='{step}']").Click();
            if (cut.FindAll("[id$=-range]") is not { Count: > 0 } field) continue;
            field[0].Change(value);
            return;
        }

        Assert.Fail("No field for the range.");
    }

    [Fact]
    public void WhatWasChanged_IsShownAndStored_AndTheTextThatStillSaysTheOldValueIsPointedOut()
    {
        var cut = Open(fightRunning: true);
        Assert.Contains("fight", cut.Find("[data-testid=change-note]").TextContent);
        Assert.Empty(cut.FindAll("[data-testid=wizard-step-basics], [data-testid=wizard-step-art]"));
        Review(cut);
        Assert.NotNull(cut.Find("[data-testid=nothing-changed]"));

        SetRange(cut, "120 feet");
        Review(cut);

        var change = Assert.Single(cut.FindAll("[data-testid=entry-change]"));
        Assert.Contains("60 feet", change.TextContent);
        Assert.Contains("120 feet", change.TextContent);
        Assert.Empty(cut.FindAll("[data-testid=undo-change]"));
        Assert.Contains("60 feet", cut.Find("[data-testid=text-still-says]").TextContent);

        cut.Find("form.wizard").Submit();
        cut.WaitForAssertion(() => Assert.Equal(("range", "\"60 feet\"", "\"120 feet\""), Assert.Single(stored.Select(c => (c.Field, c.Was!, c.Now!)))));
        homebrew.DidNotReceiveWithAnyArgs().TrySaveAsync(null!, null!);
    }

    [Fact]
    public void OfWhatASpellRolls_OnlyThePartThatChangedIsShown_InTheFormsWords()
    {
        Services.AddSingleton(Localizer.For("en"));
        var change = new EntryChange { Field = "use", Was = "{\"save\":\"dex\",\"damage\":\"8d6\"}", Now = "{\"save\":\"dex\",\"damage\":\"10d6\"}" };
        var text = Render<EntryChangeList>(p => p.Add(x => x.Changes, [new EntryChangeView(change, change.Old(), change.Old(), false)])).Find("[data-testid=entry-change]").TextContent;

        Assert.Contains("What it rolls", text);
        Assert.Contains("Damage or healing dice: 8d6", text);
        Assert.Contains("Damage or healing dice: 10d6", text);
        Assert.DoesNotContain("dex", text);
    }

    [Fact]
    public void WhenSomeoneElseSavedFirst_TheFormStaysOpenAndSaysSo()
    {
        someoneElseSaved = true;
        var cut = Open();
        SetRange(cut, "120 feet");
        cut.Find("form.wizard").Submit();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[role=alert]")));
        Assert.Empty(stored);
        Assert.NotNull(cut.Find("form.wizard"));
    }

    [Fact]
    public void AChangeTheBookMovedUnder_OffersToKeepItOrToTakeTheBooks()
    {
        Services.AddSingleton(Localizer.For("en"));
        Services.AddSingleton(ViewerClock.ForZone("UTC"));
        var change = new EntryChange { Field = "range", Was = "\"60 feet\"", Now = "\"120 feet\"", By = "gone" };
        EntryChangeView? kept = null, undone = null;
        var cut = Render<EntryChangeList>(p => p.Add(x => x.Changes, [new EntryChangeView(change, "90 feet", "90 feet", true)]).Add(x => x.Members, new Dictionary<string, string>())
            .Add(x => x.OnKeep, v => { kept = v; }).Add(x => x.OnUndo, v => { undone = v; }));

        var moved = cut.Find("[data-testid=book-moved]");
        Assert.Contains("60 feet", moved.TextContent);
        Assert.Contains("90 feet", moved.TextContent);
        cut.Find("[data-testid=keep-change]").Click();
        cut.Find("[data-testid=take-book]").Click();
        Assert.NotNull(kept);
        Assert.NotNull(undone);
    }
}
