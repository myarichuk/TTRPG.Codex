using System.Runtime.CompilerServices;
using Bunit;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>What the settings page injects, with doubles for the stores: the campaign repository, the actors and a library over the given registry.</summary>
public abstract class SettingsTestBase : ComponentTestBase
{
    protected static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>What the page told the GM.</summary>
    protected readonly List<Flash> Flashes = new();
    protected readonly ICampaignRepository Campaigns = Substitute.For<ICampaignRepository>();
    protected readonly IActorRepository Actors = Substitute.For<IActorRepository>();
    protected readonly ContentRegistry Registry = new();
    protected readonly ISystemCatalog Catalog = Substitute.For<ISystemCatalog>();
    protected readonly PluginLoader Loader;

    protected SettingsTestBase()
    {
        Loader = new PluginLoader(Microsoft.Extensions.Logging.Abstractions.NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(Registry));
        Services.AddSingleton(Campaigns);
        Services.AddSingleton(Actors);
        Services.AddSingleton(Substitute.For<IUserRepository>());
        Services.AddSingleton(Catalog);
        Services.AddSingleton<IContentRegistry>(Registry);
        Services.AddSingleton(Substitute.For<IServerSettingsStore>());
        Services.AddSingleton(Substitute.For<IMediaStore>());
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        // The export service is only injected, never used by these tests.
        Services.AddSingleton((CampaignExportService)RuntimeHelpers.GetUninitializedObject(typeof(CampaignExportService)));
        Services.AddSingleton(new CampaignLibrary(Registry, Substitute.For<IHomebrewRepository>(), Catalog));
        Services.AddSingleton(new CampaignRuntimeManager(Actors, Substitute.For<ISessionRepository>(), Campaigns, Substitute.For<IEncounterRepository>(), new ComponentRegistry(),
            Loader, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));
    }

    protected IRenderedComponent<CascadingValue<CampaignContext>> Draw(SystemDefinition? system, CampaignDocument campaign)
    {
        var ctx = new CampaignContext
        {
            Campaign = campaign, Access = new CampaignAccess(campaign.Id, "gm", CampaignRole.DM), UserId = "gm", System = system,
            Actors = Array.Empty<ActorDocument>(), AllActors = Array.Empty<ActorDocument>(),
            ReloadAsync = () => Task.CompletedTask, Notify = flash => { lock (Flashes) Flashes.Add(flash); }, AccessChangedAsync = () => Task.CompletedTask
        };
        return Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<SettingsSection>());
    }
}

/// <summary>The house-rules switches of the campaign settings: whether carried weight is tracked at the table, and whether coins weigh anything.</summary>
public class SettingsHouseRulesTests : SettingsTestBase
{
    private readonly ICampaignRepository _campaigns;

    public SettingsHouseRulesTests() => _campaigns = Campaigns;

    private static SystemDefinition System(bool weight, bool coins) => new()
    {
        Id = "x",
        Name = "X",
        SheetRules = new SheetRules
        {
            Inventory = new InventoryRules
            {
                Weight = weight ? new InventoryWeightRules() : null,
                Coins = coins ? new InventoryCoins { Fields = new List<string> { "gp" } } : null
            }
        }
    };

    private static CampaignDocument Campaign(params string[] off) => new() { Id = "c1", Name = "Table", SystemId = "x", RulesOff = off.ToList(), OwnerId = "gm" };

    [Fact]
    public void ASystemWithNoCarriedWeightAndNoCoins_OffersNeitherSwitch()
    {
        var cut = Draw(System(weight: false, coins: false), Campaign());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#cs-name")), Patience);
        Assert.Empty(cut.FindAll(Id("settings-carried-weight")));
        Assert.Empty(cut.FindAll(Id("settings-coin-bulk")));
    }

    [Fact]
    public void ASystemWithWeightAndCoins_OffersBothSwitches_OnByDefault_EachWithALabel()
    {
        var cut = Draw(System(weight: true, coins: true), Campaign());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-carried-weight"))), Patience);
        Assert.True(cut.Find(Id("settings-carried-weight")).HasAttribute("checked"));
        Assert.True(cut.Find(Id("settings-coin-bulk")).HasAttribute("checked"));
        Assert.False(cut.Find(Id("settings-coin-bulk")).HasAttribute("disabled"));
        Assert.NotEmpty(cut.Find("label[for='cs-carried']").TextContent);
        Assert.NotEmpty(cut.Find("label[for='cs-coin-bulk']").TextContent);
    }

    [Fact]
    public void ASystemWithWeightButNoCoins_OffersOnlyTheWeightSwitch()
    {
        var cut = Draw(System(weight: true, coins: false), Campaign());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-carried-weight"))), Patience);
        Assert.Empty(cut.FindAll(Id("settings-coin-bulk")));
    }

    [Fact]
    public void SwitchedOffRulesShowAsUnchecked_AndTheCoinBoxIsDisabledWhileAllWeightIsOff_ItsStateKept()
    {
        var cut = Draw(System(weight: true, coins: true), Campaign(HouseRules.CarriedWeight, HouseRules.CoinBulk));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-carried-weight"))), Patience);
        Assert.False(cut.Find(Id("settings-carried-weight")).HasAttribute("checked"));
        Assert.True(cut.Find(Id("settings-coin-bulk")).HasAttribute("disabled"));
        Assert.False(cut.Find(Id("settings-coin-bulk")).HasAttribute("checked")); // kept, though it has no effect now

        cut.Find(Id("settings-carried-weight")).Change(true);
        cut.WaitForAssertion(() => Assert.False(cut.Find(Id("settings-coin-bulk")).HasAttribute("disabled")), Patience);
    }

    [Fact]
    public void Saving_WritesTheSwitchedOffRulesToTheCampaign_AndOnlyThoseTheSystemOffers()
    {
        Action<CampaignDocument>? mutate = null;
        _campaigns.UpdateAsDmAsync(Arg.Any<CampaignAccess>(), Arg.Do<Action<CampaignDocument>>(m => mutate = m)).Returns(Task.FromResult<CampaignDocument?>(null));
        var cut = Draw(System(weight: true, coins: true), Campaign());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-carried-weight"))), Patience);

        cut.Find(Id("settings-coin-bulk")).Change(false);
        cut.Find(Id("settings-save")).Click();
        cut.WaitForAssertion(() => Assert.NotNull(mutate), Patience);

        var stored = Campaign("somethingElse");
        mutate!(stored);
        Assert.Equal(new[] { "somethingElse", HouseRules.CoinBulk }, stored.RulesOff);

        // The campaign's own difficulty numbers stay with their system.
        stored.DifficultyNumbers["band/low"] = 5;
        mutate(stored);
        Assert.Single(stored.DifficultyNumbers);
        stored.SystemId = "another";
        mutate(stored);
        Assert.Empty(stored.DifficultyNumbers);

        cut.Find(Id("settings-carried-weight")).Change(false);
        mutate = null;
        cut.Find(Id("settings-save")).Click();
        cut.WaitForAssertion(() => Assert.NotNull(mutate), Patience);
        var both = Campaign();
        mutate!(both);
        Assert.Equal(new[] { HouseRules.CoinBulk, HouseRules.CarriedWeight }, both.RulesOff);
    }
}

/// <summary>Saving a changed house rule settles the stored sheets: the Encumbered condition each carries follows the rules the table now plays.</summary>
public class SettingsSettleTests : SettingsTestBase, IAsyncLifetime
{
    private static readonly IReadOnlySet<string> Packs = new HashSet<string> { "four-degrees-core", "four-degrees-rules" };

    private SystemDefinition _system = null!;
    private CampaignDocument _stored = null!;
    private Dictionary<string, object> _storedSheet = null!;
    private int _saves;
    private readonly List<CarriedEntry> _carried = new();

    private sealed class PackResolver(ContentRegistry registry) : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => registry.GetEntries("four-degrees", type, Packs).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => registry.GetEntries("four-degrees", type, Packs);
    }

    public async Task InitializeAsync()
    {
        await Loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        _system = Loader.GetDefinition("four-degrees")!;
        Catalog.GetDefinition(Arg.Any<string>()).Returns(_system);

        // A warden carrying 8 Bulk with a limit of 7, stored with the Encumbered condition it brought.
        var engine = new SheetRuleEngine(_system, new PackResolver(Registry));
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet["ancestry"] = "marshkin";
        sheet["background"] = "ferry-hand";
        sheet["class"] = "warden";
        sheet["level"] = 3L;
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var key in new[] { "str", "dex", "con", "int", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + key] = 2L;
        sheet["inventory"] = new List<object> { "chest|qty:4" };
        Assert.True(engine.Recompute(sheet).IsEncumbered);
        Assert.Equal(new[] { "Encumbered" }, SheetRuleEngine.RawList(sheet, SheetModel.DerivedConditionsKey));
        _storedSheet = sheet;

        _stored = new CampaignDocument { Id = "c1", Name = "Table", SystemId = "four-degrees", OwnerId = "gm" };
        Actors.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns(_ => Task.FromResult<IEnumerable<ActorDocument>>(new[] { Copy() }));
        Actors.TrySaveAsync(Arg.Any<ActorDocument>(), Arg.Any<CampaignAccess>()).Returns(call =>
        {
            _storedSheet = call.Arg<ActorDocument>().Sheet;
            _saves++;
            return Task.FromResult(true);
        });
        Campaigns.UpdateAsDmAsync(Arg.Any<CampaignAccess>(), Arg.Any<Action<CampaignDocument>>()).Returns(call =>
        {
            call.Arg<Action<CampaignDocument>>()(_stored);
            return Task.FromResult<CampaignDocument?>(_stored);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>The stored actor as a repository hands it out: a copy, so settling it changes nothing until it is saved.</summary>
    private ActorDocument Copy() => new()
    {
        Id = "a1", CampaignId = "c1", Name = "Mira", Kind = ActorKind.PlayerCharacter, Carried = _carried.ToList(),
        Sheet = _storedSheet.ToDictionary(p => p.Key, p => p.Value is List<object> list ? (object)list.ToList() : p.Value)
    };

    private CampaignDocument Fresh() => new() { Id = _stored.Id, Name = _stored.Name, SystemId = _stored.SystemId, OwnerId = "gm", RulesOff = _stored.RulesOff.ToList() };

    [Fact]
    public void SwitchingTheWeightOffClearsTheStoredEncumbered_AndSwitchingItBackOnBringsItBack()
    {
        var off = Draw(_system, Fresh());
        off.WaitForAssertion(() => Assert.NotNull(off.Find(Id("settings-carried-weight"))), Patience);
        off.Find(Id("settings-carried-weight")).Change(false);
        off.Find(Id("settings-save")).Click();

        off.WaitForAssertion(() => Assert.Empty(SheetRuleEngine.RawList(_storedSheet, SheetModel.DerivedConditionsKey)), Patience);
        Assert.Contains(HouseRules.CarriedWeight, _stored.RulesOff);
        Assert.Equal(1, _saves);

        // The page reloads with the stored campaign; the GM switches the weight back on.
        var on = Draw(_system, Fresh());
        on.WaitForAssertion(() => Assert.False(on.Find(Id("settings-carried-weight")).HasAttribute("checked")), Patience);
        on.Find(Id("settings-carried-weight")).Change(true);
        on.Find(Id("settings-save")).Click();

        on.WaitForAssertion(() => Assert.Equal(new[] { "Encumbered" }, SheetRuleEngine.RawList(_storedSheet, SheetModel.DerivedConditionsKey)), Patience);
        Assert.DoesNotContain(HouseRules.CarriedWeight, _stored.RulesOff);
        Assert.Equal(2, _saves);
    }

    [Fact]
    public async Task TheCampaignResolver_CarriesTheCampaignsSwitchedOffRules_AndAnotherLoadSeesTheNewOnes()
    {
        var library = Services.GetRequiredService<CampaignLibrary>();
        var access = new CampaignAccess("c1", "gm", CampaignRole.DM);
        var off = new CampaignDocument { Id = "c1", SystemId = "four-degrees", RulesOff = new List<string> { HouseRules.CoinBulk, "CARRIEDWEIGHT" } };

        var resolver = await CachedEntryResolver.LoadAsync(library, off, access, _system);
        var defaults = await CachedEntryResolver.LoadAsync(library, new CampaignDocument { Id = "c1", SystemId = "four-degrees" }, access, _system);

        Assert.Contains(HouseRules.CoinBulk, resolver.RulesOff);
        Assert.Contains(HouseRules.CarriedWeight, resolver.RulesOff); // the keys are compared without regard to case
        Assert.Empty(defaults.RulesOff);
        Assert.Contains(HouseRules.CoinBulk, new WithProposed(resolver).RulesOff);
    }

    [Fact]
    public void AVaultCharactersCarriedItems_AreReadWhenItsSheetIsSettled()
    {
        // Its 9-Bulk item exists only on the character: read without it the load is nothing, and the stored Encumbered would be cleared.
        _carried.Add(new CarriedEntry { Type = "gear", EntryId = "boulder", Name = "Boulder", Properties = new Dictionary<string, object> { ["bulk"] = "9" } });
        _storedSheet["inventory"] = new List<object> { "boulder" };
        var cut = Draw(_system, Fresh());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-coin-bulk"))), Patience);
        cut.Find(Id("settings-coin-bulk")).Change(false);
        cut.Find(Id("settings-save")).Click();

        cut.WaitForAssertion(() => Assert.Contains(HouseRules.CoinBulk, _stored.RulesOff), Patience);
        cut.WaitForAssertion(() => Campaigns.Received(1).UpdateAsDmAsync(Arg.Any<CampaignAccess>(), Arg.Any<Action<CampaignDocument>>()), Patience);
        Thread.Sleep(300); // the settle runs after the save is stored
        Assert.Equal(0, _saves);
        Assert.Equal(new[] { "Encumbered" }, SheetRuleEngine.RawList(_storedSheet, SheetModel.DerivedConditionsKey));
    }

    [Fact]
    public void AnActorThatCannotBeSaved_IsCounted_AndTheGmIsToldHowMany()
    {
        Actors.TrySaveAsync(Arg.Any<ActorDocument>(), Arg.Any<CampaignAccess>()).Returns<Task<bool>>(_ => throw new TimeoutException("store down"));
        var cut = Draw(_system, Fresh());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-carried-weight"))), Patience);
        cut.Find(Id("settings-carried-weight")).Change(false);
        cut.Find(Id("settings-save")).Click();

        cut.WaitForAssertion(() => Assert.Contains(HouseRules.CarriedWeight, _stored.RulesOff), Patience);
        cut.WaitForAssertion(() => { lock (Flashes) Assert.Contains(Flashes, f => f.Tone == FlashTone.Error && f.Text.Contains('1')); }, Patience);
    }

    [Fact]
    public void ASaveTheStoreRefuses_IsCountedToo()
    {
        Actors.TrySaveAsync(Arg.Any<ActorDocument>(), Arg.Any<CampaignAccess>()).Returns(false);
        var cut = Draw(_system, Fresh());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-carried-weight"))), Patience);
        cut.Find(Id("settings-carried-weight")).Change(false);
        cut.Find(Id("settings-save")).Click();

        cut.WaitForAssertion(() => { lock (Flashes) Assert.Contains(Flashes, f => f.Tone == FlashTone.Error); }, Patience);
    }

    [Fact]
    public void AStaleSettingsPage_SettlesAgainstWhatTheStoredCampaignHad()
    {
        // The stored campaign already has the weight off (another tab did it, and its sheets were settled then); this page still shows it on and saves it on again.
        _stored.RulesOff.Add(HouseRules.CarriedWeight);
        _storedSheet.Remove(SheetModel.DerivedConditionsKey);
        var cut = Draw(_system, new CampaignDocument { Id = "c1", Name = "Table", SystemId = "four-degrees", OwnerId = "gm" }); // the page's own copy has nothing off
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-carried-weight"))), Patience);
        cut.Find(Id("settings-save")).Click();

        // Saving changed nothing in what the page sent, but the stored campaign does change: weight is now on again.
        cut.WaitForAssertion(() => Assert.Equal(new[] { "Encumbered" }, SheetRuleEngine.RawList(_storedSheet, SheetModel.DerivedConditionsKey)), Patience);
        Assert.DoesNotContain(HouseRules.CarriedWeight, _stored.RulesOff);
    }

    [Fact]
    public async Task ARunningTable_TakesTheNewRulesBeforeTheSheetsAreSettled()
    {
        var library = Services.GetRequiredService<CampaignLibrary>();
        var manager = Services.GetRequiredService<CampaignRuntimeManager>();
        manager.EntryResolvers = async (campaign, access, system) => await CachedEntryResolver.LoadAsync(library, campaign, access, system);
        var dm = new CampaignAccess("c1", "gm", CampaignRole.DM);
        var runtime = await manager.GetOrStartAsync(Fresh(), dm);
        try
        {
            Assert.IsType<CachedEntryResolver>(runtime.Resolver);
            Assert.Empty(runtime.Resolver.RulesOff);
            var seen = new List<string>();
            manager.RulesChanged += (_, off) => seen.AddRange(off);

            var cut = Draw(_system, Fresh());
            cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-carried-weight"))), Patience);
            cut.Find(Id("settings-carried-weight")).Change(false);
            cut.Find(Id("settings-save")).Click();

            cut.WaitForAssertion(() => Assert.Contains(HouseRules.CarriedWeight, runtime.Resolver.RulesOff), Patience);
            Assert.Contains(HouseRules.CarriedWeight, seen);
            // The table reads its rules for each check: an evaluation now no longer brings Encumbered back.
            var live = _storedSheet.ToDictionary(p => p.Key, p => p.Value is List<object> list ? (object)list.ToList() : p.Value);
            new SheetRuleEngine(_system, runtime.Resolver).EvaluateLive(live, null);
            Assert.Empty(SheetRuleEngine.RawList(live, SheetModel.DerivedConditionsKey));
        }
        finally
        {
            await runtime.DisposeAsync();
        }
    }

    [Fact]
    public void SavingWithNoChangeToTheHouseRules_SavesNoActor()
    {
        var cut = Draw(_system, Fresh());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("settings-save"))), Patience);

        cut.Find(Id("settings-save")).Click();

        cut.WaitForAssertion(() => Campaigns.Received(1).UpdateAsDmAsync(Arg.Any<CampaignAccess>(), Arg.Any<Action<CampaignDocument>>()), Patience);
        Assert.Equal(0, _saves);
    }
}
