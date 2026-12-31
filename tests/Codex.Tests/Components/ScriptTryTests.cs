using Bunit;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>"Try it" under a script: the GM picks a character and an event, and reads what the script would do. Nothing is stored.</summary>
public class ScriptTryTests : ComponentTestBase
{
    private static readonly BookTestCatalog Catalog = new();
    private readonly IActorRepository _actors = Substitute.For<IActorRepository>();
    private readonly ActorDocument _vex = new()
    {
        Id = "vex", CampaignId = "c1", Name = "Vex", Kind = ActorKind.PlayerCharacter, OwnerUserId = "p", Sheet = new() { ["level"] = 5L, ["HP"] = 20L, ["HP_Max"] = 30L }
    };

    private ScriptSubject Subject(string culture, params ActorDocument[] actors)
    {
        var homebrew = Substitute.For<IHomebrewRepository>();
        var registry = new ContentRegistry();
        var components = new ComponentRegistry();
        components.Register<ResourcePoolComponent>();
        components.Register<AttributesComponent>();
        components.Register<ActiveEffectsComponent>();
        _actors.GetVisibleAsync("vex", Arg.Any<CampaignAccess>()).Returns(_vex);
        Services.AddSingleton(Localizer.For(culture));
        Services.AddSingleton<IContentRegistry>(registry);
        Services.AddSingleton(new CampaignLibrary(registry, homebrew, Catalog));
        Services.AddSingleton(_actors);
        Services.AddSingleton(components);
        Services.AddLogging();
        var campaign = new CampaignContext
        {
            Campaign = new CampaignDocument { Id = "c1", SystemId = "srd5e", Name = "Salt", OwnerId = "dm" }, Access = new CampaignAccess("c1", "dm", CampaignRole.DM), UserId = "dm",
            System = Catalog.GetLocalizedDefinition("srd5e", culture), Actors = actors, AllActors = actors, ReloadAsync = () => Task.CompletedTask, Notify = _ => { },
            AccessChangedAsync = () => Task.CompletedTask
        };
        return new ScriptSubject(campaign, () => new ContentEntry { Type = "feat", Id = "ward", Name = "Ward", SystemId = "srd5e" });
    }

    private IRenderedComponent<FeatureGrantEditor> Editor(string script, ScriptSubject? subject) => Render<FeatureGrantEditor>(p =>
    {
        p.Add(x => x.Vocabulary, FeatureGrantVocabulary.For(Catalog.GetLocalizedDefinition("srd5e", "en")!)!).Add(x => x.Feature, new Dictionary<string, object> { ["script"] = script });
        if (subject != null) p.AddCascadingValue(subject);
    });

    private static string Run(IRenderedComponent<FeatureGrantEditor> cut)
    {
        cut.Find(Id("script-try-run")).Click();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.Find(Id("script-try-result")).Children), TimeSpan.FromSeconds(10));
        return cut.Find(Id("script-try-result")).TextContent;
    }

    [Theory]
    [InlineData("en", "Vex took 7 fire damage", "Nothing was saved")]
    [InlineData("he", "Vex", "דבר לא נשמר")]
    [InlineData("ru", "Vex", "Ничего не сохранено")]
    public void ACharacterTakesDamage_AndTheLogSaysWhatTheScriptDid(string culture, string says, string unsaved)
    {
        var cut = Editor("export const onDamaged = ev => [{ heal: { amount: 2 } }, { log: `felt ${ev.damageType}` }];", Subject(culture, _vex));
        Assert.Equal("vex", cut.Find(Id("script-try-actor")).QuerySelector("option")!.GetAttribute("value"));
        cut.Find(Id("script-try-amount")).Change("7");
        cut.Find(Id("script-try-type")).Change("fire");

        var said = Run(cut);
        Assert.Contains(says, said);
        Assert.Contains("felt fire", said);
        Assert.Contains(unsaved, said);
        Assert.Equal("""[{"heal":{"amount":2}},{"log":"felt fire"}]""", cut.Find(Id("script-try-returned")).TextContent);
        Assert.DoesNotContain(_actors.ReceivedCalls(), c => c.GetMethodInfo().Name != nameof(IActorRepository.GetVisibleAsync));

        cut.Find(Id("script-try-amount")).Change("8"); // what is shown was for the old amount
        cut.WaitForAssertion(() => Assert.Empty(cut.Find(Id("script-try-result")).Children));
    }

    [Fact]
    public void AMissingReturn_AnEmptyList_AndAnErrorAreEachSaid_OnASampleCharacter()
    {
        var subject = Subject("en");
        var cut = Editor("export function onUsed() { [{ heal: { amount: 5 } }]; }", subject);
        Assert.Contains("must return a list", Run(cut));
        Assert.NotNull(cut.Find(Id("script-try-nothing")));

        cut = Editor("export const onUsed = () => [];", subject);
        Assert.Contains("empty list", Run(cut));

        cut = Editor("export function onUsed(ev, sheet) {\n  return sheet.nothing.here;\n}", subject);
        Assert.Contains("line 2", Run(cut));
        Assert.Contains("field-error", cut.Find(Id("script-try-problem")).ClassName);
    }

    [Fact]
    public void OnlyWhatTheScriptListensTo_IsOffered_AndAMistakeIsFixedFirst()
    {
        var subject = Subject("en");
        var cut = Editor("export const onMoment = () => []; export const onTurnEnd = () => [];", subject);
        Assert.Equal(["onTurnEnd", "onMoment"], cut.Find(Id("script-try-event")).Children.Select(o => o.GetAttribute("value")));
        Assert.Empty(cut.FindAll(Id("script-try-fight")));
        cut.Find(Id("script-try-event")).Change("onMoment");
        Assert.NotNull(cut.Find(Id("script-try-moment")));
        // Enter in a field of it must not save the entry around it.
        Assert.All(cut.FindAll("[data-testid=script-try] select, [data-testid=script-try] input"), f => Assert.Equal("none", f.GetAttribute("form")));

        Assert.Contains("Fix the mistake", Run(Editor("export function onUsed( {", subject)));
    }

    [Fact]
    public void AScriptTheWorldBuilderProposes_IsTriedInItsReview_WithTheEntryItWouldMake()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var campaign = Subject("en", _vex).Campaign;
        var draft = new WorldDraft
        {
            Ref = "e1", Kind = DraftKinds.Edit, Target = WorldBundle.ExistingPrefix + WorldBundle.HomebrewPrefix + "class/emberguard", Type = "class", Name = "Emberguard",
            BeforeProperties = new() { ["features"] = new List<object> { new Dictionary<string, object> { ["name"] = "Step", ["level"] = 1L } } },
            Scripts = { new DraftScript { Ability = "Step", Script = "export const onUsed = () => [{ log: 'stepped' }];" } }
        };
        Assert.Equal("emberguard", WorldBuilderService.EntryOf(draft).Id);
        var cut = Render<ProposedScripts>(p => p.Add(x => x.Draft, draft).Add(x => x.System, campaign.System!).AddCascadingValue(campaign));

        cut.Find(Id("world-script-review")).Click();
        cut.WaitForElement(Id("script-compare-text")).Change("export const onUsed = () => [{ log: 'edited' }];");
        cut.Find(Id("script-try-run")).Click();

        cut.WaitForAssertion(() => Assert.Contains("Vex, Step: edited", cut.Find(Id("script-try-result")).TextContent), TimeSpan.FromSeconds(10));
        Assert.Null(draft.Scripts[0].Accepted);
    }

    [Fact]
    public void WithoutACampaign_ThereIsNothingToTryItIn()
    {
        Services.AddSingleton(Localizer.For("en"));
        Assert.Empty(Editor("export const onUsed = () => [];", null).FindAll(Id("script-try")));
    }
}
