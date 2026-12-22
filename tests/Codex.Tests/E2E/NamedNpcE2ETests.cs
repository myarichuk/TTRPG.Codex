using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// A Library creature becomes a named NPC: the GM names it in the dialog with the keyboard, lands on its sheet with the printed
/// stat block and proficiency bonus, renames an action there, and reads that action on the creature's card at the table.
/// </summary>
[Collection("RavenDb")]
public class NamedNpcE2ETests(AppFixture app) : IClassFixture<AppFixture>
{
    [Fact]
    public async Task ACreature_BecomesANamedNpc_WithItsOwnActionsAtTheTable_Async()
    {
        const string password = "Correct-Horse-1";
        var gmId = "npc-gm-" + Guid.NewGuid();
        await app.SeedUserAsync(gmId, "gm_" + gmId, password, "Player");
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = app.BaseUrl });
        var gm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(gm, "gm_" + gmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(gm, "Named NPC", "srd5e");

        await E2EHelpers.GotoInteractiveAsync(gm, $"/campaigns/{campaignId}/library/monster/ancient-bronze-dragon");
        await gm.GetByTestId("add-named").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("add-named-name")).ToBeFocusedAsync();
        await gm.Keyboard.TypeAsync("Vyrathis");
        await gm.Keyboard.PressAsync("Enter");
        await Assertions.Expect(gm).ToHaveURLAsync(new Regex("/actors/"));
        var actorId = new Uri(gm.Url).AbsolutePath.Split("/actors/")[1];

        var block = gm.GetByTestId("sheet-stat-block");
        await Assertions.Expect(block).ToContainTextAsync("Lightning Breath");
        await gm.GetByTestId("stat-block-edit").ClickAsync();
        var actions = block.Locator(".collection-row-head input[type=text]");
        await actions.First.WaitForAsync();
        var names = await actions.EvaluateAllAsync<string[]>("rows => rows.map(r => r.value)");
        await actions.Nth(Array.IndexOf(names, "Lightning Breath (Recharge 5–6)")).CommitAsync("Tidal Lightning (Recharge 5–6)");
        await E2EHelpers.SaveSheetAsync(gm);

        await E2EHelpers.GoToSectionAsync(gm, campaignId, "table");
        await gm.GetByTestId("start-table").ClickAsync();
        await gm.GetByTestId("start-encounter").ClickAsync();
        await gm.GetByTestId("add-to-initiative-select").SelectOptionAsync(actorId);
        await gm.GetByTestId("manual-initiative-input").FillAsync("20");
        await gm.GetByTestId("set-initiative-btn").ClickAsync();
        await gm.GetByTestId("table-card-toggle").ClickAsync();
        var card = gm.GetByTestId("table-cards");
        await Assertions.Expect(card).ToContainTextAsync("Vyrathis");
        await Assertions.Expect(card).ToContainTextAsync("Tidal Lightning");
        await Assertions.Expect(card).ToContainTextAsync("+7");

        // An action rolls what its text prints, and the table's log says what it was.
        await card.GetByRole(AriaRole.Button, new() { Name = "Rend: Attack +16" }).ClickAsync();
        await Assertions.Expect(gm.GetByText("Rend: attack")).ToBeVisibleAsync();
        await card.GetByRole(AriaRole.Button, new() { Name = "Tidal Lightning: 15d10 lightning" }).ClickAsync();
        await Assertions.Expect(gm.GetByText("Tidal Lightning: lightning damage")).ToBeVisibleAsync();
    }
}
