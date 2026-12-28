using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>The quick lookup from the keyboard alone: what the browser and the server do together (typing at full speed, focus, Escape).</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class QuickLookupE2ETests(AppFixture app) : IClassFixture<AppFixture>
{
    [Fact]
    public async Task ARuleIsLookedUpAndLeft_WithoutTheMouse_Async()
    {
        const string password = "Correct-Horse-1";
        var run = Guid.NewGuid().ToString("N")[..12];
        await app.SeedUserAsync("gm-" + run, "gm_" + run, password, "Player");
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "gm_" + run, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Lookups", "srd5e");
        await E2EHelpers.GotoInteractiveAsync(page, $"/campaigns/{campaignId}/wiki");
        await E2EHelpers.WaitForSplashGoneAsync(page);
        var box = page.GetByTestId("lookup");
        var input = page.GetByTestId("lookup-input");
        var entry = page.GetByTestId("lookup-entry");
        await page.GetByTestId("lookup-open").FocusAsync();

        // No pause between the keys: every letter arrives, and Enter opens what they spell.
        await page.Keyboard.PressAsync("Control+k");
        await page.Keyboard.TypeAsync("concentration");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(entry.GetByRole(AriaRole.Heading, new() { Name = "Concentration", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(entry).ToBeFocusedAsync();
        await Assertions.Expect(input).ToHaveValueAsync("concentration");

        // Back is the first stop inside the entry, and returns to the result it came from.
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.GetByTestId("lookup-result").First).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(page.GetByTestId("lookup-result").Nth(1)).ToBeFocusedAsync();

        // Escape leaves the page as it was.
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(box).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByTestId("lookup-open")).ToBeFocusedAsync();
        Assert.EndsWith("/wiki", page.Url);
    }
}
