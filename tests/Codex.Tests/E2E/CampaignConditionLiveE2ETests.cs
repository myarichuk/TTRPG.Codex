using System.Net.Http.Json;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// CC4 of docs/CAMPAIGN_CONDITIONS_DESIGN.md (3.7), as a page draws it: a campaign condition's entry changes while the GM's sheet page is open, and the number on the page follows
/// with no reload. The change is made through the repository (the test seed), which is what the homebrew form and the world builder do underneath.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CampaignConditionLiveE2ETests : IClassFixture<AppFixture>
{
    private const string Password = "Correct-Horse-1";
    private const string Chill = "Otherworldly chill";

    private readonly AppFixture _app;

    public CampaignConditionLiveE2ETests(AppFixture app) => _app = app;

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

    private async Task SeedConditionAsync(string campaignId, int armorClass)
    {
        var response = await _app.Http.PostAsJsonAsync("/test/seed/homebrew", new[]
        {
            new TestSeedHomebrew
            {
                CampaignId = campaignId, EntryId = "otherworldly-chill", Type = "condition", Name = Chill, IsPublished = false, Description = "A wight's touch.",
                Properties = new Dictionary<string, object> { ["modifiers"] = new[] { new Dictionary<string, object> { ["target"] = "armorClass", ["amount"] = armorClass } } }
            }
        });
        response.EnsureSuccessStatusCode();
    }

    // Dexterity 14 is +2: an unarmored armor class of 12.
    [Fact]
    public async Task AnOpenSheetPage_TakesAChangedEntry_WithNoReload_AndSoDoesARunningTable()
    {
        var dmId = "cc4-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, Password, "Player");
        var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        await using var _ = context;
        var gm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(gm, "dm_" + dmId, Password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(gm, "Live chill", "srd5e");
        await SeedConditionAsync(campaignId, -3);

        var heroId = "cc4-hero-" + Guid.NewGuid();
        await _app.SeedActorsAsync(new[]
        {
            new TestSeedActor { Id = heroId, CampaignId = campaignId, Name = "Vex", Kind = ActorKind.PlayerCharacter, OwnerUserId = dmId, Hp = 30, HpMax = 30, Sheet = await HeroAsync(Chill) }
        });

        // The sheet page, opened with no table: 12 less 3.
        await E2EHelpers.GotoInteractiveAsync(gm, $"/campaigns/{campaignId}/actors/{heroId}");
        await Assertions.Expect(gm.GetByTestId("plate-ac")).ToHaveTextAsync("9");

        // The entry changes under the open page: the number follows, and the page was not reloaded.
        await gm.EvaluateAsync("window.__stillHere = true");
        await SeedConditionAsync(campaignId, -5);
        await Assertions.Expect(gm.GetByTestId("plate-ac")).ToHaveTextAsync("7");
        Assert.True(await gm.EvaluateAsync<bool>("window.__stillHere === true"));

        // With a table running, the table takes the next change too: its card and the sheet page agree.
        await E2EHelpers.GoToSectionAsync(gm, campaignId, "table");
        await gm.GetByTestId("start-table").ClickAsync();
        await gm.GetByTestId("initiative-header").WaitForAsync();
        var card = gm.Locator($"[data-testid='table-card'][data-actor-id='{heroId}'] [data-testid='table-card-stats'] dt", new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^\\s*AC\\s*$") })
            .Locator("xpath=following-sibling::dd");
        await Assertions.Expect(card).ToContainTextAsync(new System.Text.RegularExpressions.Regex("^\\s*7"));
        await SeedConditionAsync(campaignId, -1);
        await Assertions.Expect(card).ToContainTextAsync(new System.Text.RegularExpressions.Regex("^\\s*11"));

        // A sheet page opened while the table runs follows a change too, with no reload.
        await E2EHelpers.GotoInteractiveAsync(gm, $"/campaigns/{campaignId}/actors/{heroId}");
        await Assertions.Expect(gm.GetByTestId("plate-ac")).ToHaveTextAsync("11");
        await gm.EvaluateAsync("window.__stillHere = true");
        await SeedConditionAsync(campaignId, -2);
        await Assertions.Expect(gm.GetByTestId("plate-ac")).ToHaveTextAsync("10");
        Assert.True(await gm.EvaluateAsync<bool>("window.__stillHere === true"));

        // Closing the pages lets go of the change notice: the campaign page and the sheet page each listened, and neither does once the circuit has left them.
        var open = await ListenersAsync();
        await gm.EvaluateAsync("window.__stillHere = true");
        await gm.Locator("a.brand").First.ClickAsync(); // an in-app move: the circuit stays, the pages are disposed
        try
        {
            // The sheet page asks before it leaves a sheet it worked out something new on; leaving is what this test does.
            await gm.GetByTestId("confirm-accept").ClickAsync(new() { Timeout = 3000 });
        }
        catch (TimeoutException)
        {
        }
        var after = open;
        for (var attempt = 0; attempt < 50 && after > open - 2; attempt++)
        {
            await Task.Delay(200);
            after = await ListenersAsync();
        }

        Assert.True(after <= open - 2, $"{open} listeners with the pages open, {after} after they closed (page at {gm.Url})");
        Assert.True(await gm.EvaluateAsync<bool>("window.__stillHere === true")); // it was an in-app move, so the circuit (and its disposed components) is what was measured
    }

    private async Task<int> ListenersAsync() => (await _app.Http.GetFromJsonAsync<System.Text.Json.JsonElement>("/test/diagnostics/rules-listeners")).GetProperty("count").GetInt32();
}
