using Codex.Runtime;
using Codex.Web;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>The app's one tooltip (app-startup.js): a mouse, a keyboard and a finger each open it, and the browser's own never shows beside it.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class TooltipE2ETests(AppFixture app) : IClassFixture<AppFixture>
{
    [Fact]
    public async Task ANumberSaysHowItWasWorkedOut_ByMouse_Keyboard_AndTouch_Async()
    {
        const string password = "Correct-Horse-1";
        var run = Guid.NewGuid().ToString("N")[..12];
        await app.SeedUserAsync("gm-" + run, "gm_" + run, password, "Player");
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "gm_" + run, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Tooltips", "srd5e");
        await app.SeedActorsAsync(
        [
            new TestSeedActor
            {
                Id = "aria-" + run, CampaignId = campaignId, Name = "Aria Stonehelm", Kind = ActorKind.PlayerCharacter, Hp = 10, HpMax = 10,
                Sheet = new Dictionary<string, object> { ["dex"] = 14, ["level"] = 5 }
            }
        ]);
        var address = $"/campaigns/{campaignId}/actors/aria-{run}";
        await E2EHelpers.GotoInteractiveAsync(page, address);
        var number = page.Locator(".stat-strip .number-tip").Filter(new LocatorFilterOptions { HasText = "Proficiency Bonus" });
        var tip = page.Locator(".tip");

        await E2EHelpers.HoverWhenStillAsync(number);
        await Assertions.Expect(tip).ToContainTextAsync("2 + (5 - 1) / 4");
        // The title is put away while the tooltip shows, so there are never two, and comes back after.
        await Assertions.Expect(number).ToHaveAttributeAsync("title", string.Empty);
        await page.Mouse.MoveAsync(2, 2);
        await Assertions.Expect(tip).ToHaveCountAsync(0);
        await Assertions.Expect(number).ToHaveAttributeAsync("title", new System.Text.RegularExpressions.Regex("trained in"));

        await number.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(number).ToBeFocusedAsync();
        await Assertions.Expect(tip).ToContainTextAsync("2 + (5 - 1) / 4");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(tip).ToHaveCountAsync(0);

        await using var phone = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseUrl, StorageState = await context.StorageStateAsync(), HasTouch = true, ViewportSize = new ViewportSize { Width = 390, Height = 844 }
        });
        var small = await phone.NewPageAsync();
        await E2EHelpers.GotoInteractiveAsync(small, address);
        await small.Locator(".stat-strip .number-tip").Filter(new LocatorFilterOptions { HasText = "Proficiency Bonus" }).TapAsync();
        await Assertions.Expect(small.Locator(".tip")).ToContainTextAsync("2 + (5 - 1) / 4");
    }
}
