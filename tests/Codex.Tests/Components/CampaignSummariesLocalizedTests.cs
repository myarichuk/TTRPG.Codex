using System.Reflection;
using Bunit;
using Codex.Core;
using Codex.Core.AI;
using Codex.Core.Rules;
using Codex.Core.Systems;
using Codex.Localization;
using Codex.Persistence;
using Codex.Persistence.Runtime;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Campaign;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>The Cast list, the Bestiary and the vault's request summary read a level and hit points as the table's card does: a number with the reader's
/// decimal sign and no trailing zero, and the resource's short form.</summary>
public class CampaignSummariesLocalizedTests : ComponentTestBase
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly ContentRegistry _registry = new();
    private bool _localized;

    public CampaignSummariesLocalizedTests()
    {
        var components = new ComponentRegistry();
        var runtimes = new CampaignRuntimeManager(Substitute.For<IActorRepository>(), Substitute.For<ISessionRepository>(), Substitute.For<ICampaignRepository>(),
            Substitute.For<IEncounterRepository>(), components, new PluginLoader(NullLogger<PluginLoader>.Instance, components, Substitute.For<IContentPackLoader>()), NullLoggerFactory.Instance);
        var library = new CampaignLibrary(_registry, null!, null!);
        var cast = new CastService(runtimes, _registry, components, Substitute.For<ISystemCatalog>(), Substitute.For<IActorRepository>(), Substitute.For<IWikiRepository>());
        var vault = Substitute.For<IVaultRepository>();
        vault.GetRequestsAsync(Arg.Any<CampaignAccess>()).Returns(Array.Empty<CharacterRequestDocument>());

        Services.AddSingleton<IContentRegistry>(_registry);
        Services.AddSingleton(components);
        Services.AddSingleton(runtimes);
        Services.AddSingleton(library);
        Services.AddSingleton(cast);
        Services.AddSingleton(vault);
        Services.AddSingleton(new VaultService(vault, Substitute.For<IActorRepository>(), Substitute.For<ISystemCatalog>(), library, null!, runtimes, components, cast));
        Services.AddSingleton(Substitute.For<IActorRepository>());
        Services.AddSingleton(Substitute.For<IUserRepository>());
        Services.AddSingleton(Substitute.For<ICampaignRepository>());
        Services.AddSingleton(new AiFeatures(null!, _registry, null!));
        Services.AddSingleton(new MentionSources(null!, library, null!, null!, null!, null!, Localizer.For("en")));
        Services.AddSingleton<ILogger<CastSection>>(NullLogger<CastSection>.Instance);
    }

    private void Read(string culture)
    {
        if (_localized) return;
        _localized = true;
        Services.AddSingleton(Localizer.For(culture));
    }

    private static SystemDefinition Srd(string culture)
    {
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        return culture == "en" ? system : system.Localize(culture);
    }

    private static CampaignContext Context(SystemDefinition system, params ActorDocument[] actors)
    {
        var campaign = new CampaignDocument { Id = "camp-1", SystemId = "srd5e" };
        return new CampaignContext
        {
            Campaign = campaign, Access = new CampaignAccess(campaign.Id, "dm", CampaignRole.DM), UserId = "dm", System = system,
            Actors = actors, AllActors = actors, ReloadAsync = () => Task.CompletedTask, Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
    }

    private static ActorDocument Hero(object level) => new()
    {
        Id = "ash", Name = "Ash", Kind = ActorKind.PlayerCharacter, OwnerUserId = "dm",
        Sheet = new Dictionary<string, object> { ["level"] = level, ["HP"] = 12L, ["HP_Max"] = 15L }
    };

    private static decimal Decimal(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("ru", "3.0", "Уровень 3", "12/15 ОЗ")]
    [InlineData("ru", "2.5", "Уровень 2,5", "12/15 ОЗ")]
    [InlineData("en", "3.0", "Level 3", "12/15 HP")]
    [InlineData("he", "3.0", "דרגה 3", "12/15 נ״ח")]
    public void TheCastList_ReadsALevelAsANumber_AndHitPointsByTheirShortForm(string culture, string level, string levelText, string hitPoints)
    {
        Read(culture);
        var ctx = Context(Srd(culture), Hero(Decimal(level)));
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<CastSection>());
        var line = cut.WaitForElement("[data-testid='pc-list'] .row-sub", Wait).TextContent.Trim();
        Assert.StartsWith(levelText, line);
        Assert.Contains(hitPoints, line);
    }

    [Fact]
    public void TheVaultRequestSummary_ReadsALevelAsANumber_InRussian()
    {
        Read("ru");
        var ctx = Context(Srd("ru"));
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<VaultRequests>());
        var panel = cut.FindComponent<VaultRequests>();
        var summary = typeof(VaultRequests).GetMethod("SummaryOf", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var request = new CharacterRequestDocument { Sheet = new Dictionary<string, object> { ["level"] = Decimal("3.0") } };
        Assert.Equal("Уровень 3", summary.Invoke(panel.Instance, new object[] { request }));
        request.Sheet["level"] = 2.5;
        Assert.Equal("Уровень 2,5", summary.Invoke(panel.Instance, new object[] { request }));
    }
}
