using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// CC3b of docs/CAMPAIGN_CONDITIONS_DESIGN.md (3.3, 3.5, 3.7), as the pages draw it: a creature holds a campaign's own condition, which its GM never published.
/// The sheet page and the table's card show the lowered number (with and without a table running, and the same number in both places); the player of that
/// creature sees the same number and the condition, never a GM secret in its text, and the player's Library does not list the entry.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignConditionRenderE2ETests : IClassFixture<AppFixture>
{
    private const string Password = "Correct-Horse-1";
    private const string Chill = "Otherworldly chill";

    // Dexterity 14 is +2: an unarmored armor class of 12 and a speed of 30; the condition takes 3 and 10 off them.
    private const string PlainAc = "12";
    private const string LoweredAc = "9";
    private const string PlainSpeed = "30 ft";
    private const string LoweredSpeed = "20 ft";

    private readonly AppFixture _app;

    public CampaignConditionRenderE2ETests(AppFixture app) => _app = app;

    private sealed record Table(IBrowserContext DmContext, IPage Dm, IBrowserContext PlayerContext, IPage Player, string CampaignId, string HeldId, string FreeId) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await DmContext.DisposeAsync();
            await PlayerContext.DisposeAsync();
        }

        public string SheetPath(string actorId) => $"/campaigns/{CampaignId}/actors/{actorId}";
    }

    private static readonly ContentRegistry Registry = new();

    private static readonly Lazy<Task<SystemDefinition>> Srd = new(async () =>
    {
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(Registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        return loader.GetDefinition("srd5e")!;
    });

    private sealed class Pack : IEntryResolver
    {
        public ContentEntry? Resolve(string type, string id) => Registry.GetEntries("srd5e", type).FirstOrDefault(e => e.Id == id);
        public IEnumerable<ContentEntry> Candidates(string type) => Registry.GetEntries("srd5e", type);
    }

    /// <summary>A wizard sheet as the app stores one (worked out by the rules, so its derived keys are there as they are after a save), holding the named conditions.</summary>
    private static async Task<Dictionary<string, object>> HeroAsync(params string[] held)
    {
        var engine = new SheetRuleEngine(await Srd.Value, new Pack());
        var sheet = new Dictionary<string, object>();
        engine.InitializeSheet(sheet);
        sheet[SheetRuleEngine.MethodKey] = SheetRuleEngine.ManualMethod;
        foreach (var attribute in new[] { "str", "con", "wis", "cha" }) sheet[SheetRuleEngine.BasePrefix + attribute] = 10L;
        sheet[SheetRuleEngine.BasePrefix + "dex"] = 14L;
        sheet[SheetRuleEngine.BasePrefix + "int"] = 16L;
        sheet["class"] = "wizard";
        sheet["species"] = "human";
        sheet["level"] = 5L;
        engine.Recompute(sheet);
        if (held.Length > 0) sheet[SheetModel.ConditionsKey] = held.Cast<object>().ToList();
        return sheet;
    }

    /// <summary>A srd5e campaign with a GM and a player; an unpublished campaign condition (with a GM secret in its text); the player's character that holds it, and one that does not.</summary>
    private async Task<Table> SetUpAsync()
    {
        var dmId = "cc-dm-" + Guid.NewGuid();
        var playerId = "cc-p-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, Password, "Player");
        await _app.SeedUserAsync(playerId, "p_" + playerId, Password, "Player");

        var options = new BrowserNewContextOptions { BaseURL = _app.BaseUrl };
        var dmContext = await _app.Browser.NewContextAsync(options);
        var playerContext = await _app.Browser.NewContextAsync(options);
        var dm = await dmContext.NewPageAsync();
        var player = await playerContext.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, Password);
        await E2EHelpers.LoginAsync(player, "p_" + playerId, Password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Chill campaign", "srd5e");
        await E2EHelpers.JoinAsync(player, await E2EHelpers.ReadInviteLinkAsync(dm, campaignId));

        var response = await _app.Http.PostAsJsonAsync("/test/seed/homebrew", new[]
        {
            new TestSeedHomebrew
            {
                CampaignId = campaignId, EntryId = "otherworldly-chill", Type = "condition", Name = Chill, IsPublished = false,
                Description = "A wight's touch leaves the cold of the grave in your bones.\n\n:::dm\nCANARY_GM_SECRET the wight is the mayor.\n:::",
                Properties = new Dictionary<string, object>
                {
                    ["modifiers"] = new[]
                    {
                        new Dictionary<string, object> { ["target"] = "armorClass", ["amount"] = -3 },
                        new Dictionary<string, object> { ["target"] = "speed", ["amount"] = -10 }
                    }
                }
            }
        });
        response.EnsureSuccessStatusCode();

        var heldId = "cc-held-" + Guid.NewGuid();
        var freeId = "cc-free-" + Guid.NewGuid();
        await _app.SeedActorsAsync(new[]
        {
            new TestSeedActor { Id = heldId, CampaignId = campaignId, Name = "Vex", Kind = ActorKind.PlayerCharacter, OwnerUserId = playerId, Hp = 30, HpMax = 30, Sheet = await HeroAsync(Chill) },
            new TestSeedActor { Id = freeId, CampaignId = campaignId, Name = "Bram", Kind = ActorKind.PlayerCharacter, OwnerUserId = playerId, Hp = 30, HpMax = 30, Sheet = await HeroAsync() }
        });
        return new Table(dmContext, dm, playerContext, player, campaignId, heldId, freeId);
    }

    private static async Task OpenSheetAsync(IPage page, Table table, string actorId)
    {
        await E2EHelpers.GotoInteractiveAsync(page, table.SheetPath(actorId));
        await Assertions.Expect(page.GetByTestId("sheet-plate")).ToBeVisibleAsync();
    }

    private static ILocator CardStat(IPage page, string actorId, string label) =>
        page.Locator($"[data-testid='table-card'][data-actor-id='{actorId}'] [data-testid='table-card-stats'] dt", new() { HasTextRegex = new Regex($"^\\s*{label}\\s*$") }).Locator("xpath=following-sibling::dd");

    private static async Task StartTableAsync(Table table)
    {
        await E2EHelpers.GoToSectionAsync(table.Dm, table.CampaignId, "table");
        await table.Dm.GetByTestId("start-table").ClickAsync();
        await table.Dm.GetByTestId("initiative-header").WaitForAsync();
    }

    /// <summary>The sheet page's plate: armor class and speed, as the page's header says them.</summary>
    private static async Task ExpectPlateAsync(IPage page, string armorClass, string speed)
    {
        await Assertions.Expect(page.GetByTestId("plate-ac")).ToHaveTextAsync(armorClass);
        await Assertions.Expect(page.GetByTestId("sheet-plate").Locator(".stat-cell", new() { HasText = "Speed" }).Locator(".stat-value")).ToHaveTextAsync(speed);
    }

    /// <summary>A table card's armor class and speed, as the card says them.</summary>
    private static async Task ExpectCardAsync(IPage page, string actorId, string armorClass, string speed)
    {
        await Assertions.Expect(CardStat(page, actorId, "AC")).ToContainTextAsync(new Regex("^\\s*" + armorClass));
        await Assertions.Expect(CardStat(page, actorId, "Speed")).ToContainTextAsync(speed);
    }

    private static ILocator CardChip(IPage page, string actorId) =>
        page.Locator($"[data-testid='table-card'][data-actor-id='{actorId}']").GetByTestId("table-card-condition").Filter(new() { HasText = Chill });

    [Fact]
    public async Task TheGmsSheetPage_ShowsTheLoweredNumber_WithNoTableRunning()
    {
        await using var table = await SetUpAsync();

        await OpenSheetAsync(table.Dm, table, table.HeldId);
        await ExpectPlateAsync(table.Dm, LoweredAc, LoweredSpeed);
        await Assertions.Expect(table.Dm.GetByTestId("sheet-condition").Filter(new() { HasText = Chill })).ToBeVisibleAsync();

        // The same sheet without the condition keeps the plain numbers: it is the condition that lowers them.
        await OpenSheetAsync(table.Dm, table, table.FreeId);
        await ExpectPlateAsync(table.Dm, PlainAc, PlainSpeed);
    }

    [Fact]
    public async Task WithATableRunning_TheSheetPagesNumber_IsTheTableCardsNumber()
    {
        await using var table = await SetUpAsync();
        await StartTableAsync(table);

        // The table's card on the campaign page.
        await ExpectCardAsync(table.Dm, table.HeldId, LoweredAc, LoweredSpeed);
        await ExpectCardAsync(table.Dm, table.FreeId, PlainAc, PlainSpeed);
        await Assertions.Expect(CardChip(table.Dm, table.HeldId)).ToBeVisibleAsync();
        await Assertions.Expect(CardChip(table.Dm, table.FreeId)).ToHaveCountAsync(0);

        // The sheet page, opened while the table runs: the same numbers.
        await OpenSheetAsync(table.Dm, table, table.HeldId);
        await ExpectPlateAsync(table.Dm, LoweredAc, LoweredSpeed);
    }

    [Fact]
    public async Task APlayerSeesTheSameNumberAndTheCondition_NotASecret_AndTheirLibraryDoesNotListTheEntry()
    {
        await using var table = await SetUpAsync();
        await StartTableAsync(table);

        // Their sheet page: the lowered number and the condition.
        await OpenSheetAsync(table.Player, table, table.HeldId);
        await ExpectPlateAsync(table.Player, LoweredAc, LoweredSpeed);
        await Assertions.Expect(table.Player.GetByTestId("sheet-condition").Filter(new() { HasText = Chill })).ToBeVisibleAsync();
        Assert.DoesNotContain("CANARY_GM_SECRET", await table.Player.ContentAsync());

        // Their table card: the same number and chip.
        await E2EHelpers.GoToSectionAsync(table.Player, table.CampaignId, "table");
        await ExpectCardAsync(table.Player, table.HeldId, LoweredAc, LoweredSpeed);
        await Assertions.Expect(CardChip(table.Player, table.HeldId)).ToBeVisibleAsync();
        Assert.DoesNotContain("CANARY_GM_SECRET", await table.Player.ContentAsync());

        // The Library follows publication: the GM lists the unpublished entry, the player does not (the book's conditions are there for both).
        await E2EHelpers.GotoInteractiveAsync(table.Dm, $"/campaigns/{table.CampaignId}/library/condition");
        await Assertions.Expect(table.Dm.GetByTestId("library-item").Filter(new() { HasText = "Poisoned" })).ToBeVisibleAsync();
        await Assertions.Expect(table.Dm.GetByTestId("library-item").Filter(new() { HasText = Chill })).ToBeVisibleAsync();

        await E2EHelpers.GotoInteractiveAsync(table.Player, $"/campaigns/{table.CampaignId}/library/condition");
        await Assertions.Expect(table.Player.GetByTestId("library-item").Filter(new() { HasText = "Poisoned" })).ToBeVisibleAsync();
        await Assertions.Expect(table.Player.GetByTestId("library-item").Filter(new() { HasText = Chill })).ToHaveCountAsync(0);
    }
}
