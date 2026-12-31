using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>The ritual circle behind the campaign list (RitualCircle.razor, lib/ritual/ritual.js): hidden from assistive technology,
/// put away for good with its button, gone from the pages it does not belong to, and still for a reader who asked for less motion.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class RitualCircleE2ETests(AppFixture app) : IClassFixture<AppFixture>
{
    [Fact]
    public async Task TheCircle_CanBePutAway_StaysAway_AndKeepsStillForReducedMotion_Async()
    {
        const string password = "Correct-Horse-1";
        var run = Guid.NewGuid().ToString("N")[..12];
        await app.SeedUserAsync("gm-" + run, "gm_" + run, password, "Player");
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "gm_" + run, password);
        await E2EHelpers.GotoInteractiveAsync(page, "/");
        var circle = page.Locator("ritual-circle");
        var button = page.GetByTestId("ritual-switch");

        await Assertions.Expect(circle).ToHaveAttributeAsync("aria-hidden", "true");
        // Lightning leaves nothing behind: its pieces and the two glyphs it lights are gone once they have burnt out.
        await circle.EvaluateAsync("c => { clearTimeout(c.timer); c.strike(); }");
        await Assertions.Expect(circle.Locator(".ritual-bolt")).ToHaveCountAsync(0);
        await Assertions.Expect(circle.Locator(".ritual-sign")).ToHaveCountAsync(40);

        await button.PressAsync("Enter");
        await Assertions.Expect(circle).ToHaveCountAsync(0);
        await Assertions.Expect(button).ToHaveAccessibleNameAsync("Show the glowing circle");
        await E2EHelpers.GotoInteractiveAsync(page, "/");
        await Assertions.Expect(button).ToHaveAccessibleNameAsync("Show the glowing circle");
        await Assertions.Expect(circle).ToHaveCountAsync(0);

        await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
        await button.ClickAsync();
        await Assertions.Expect(circle).ToHaveCountAsync(1);
        await Assertions.Expect(circle.Locator(".ritual-light")).ToBeHiddenAsync();
        Assert.Equal(0, await circle.EvaluateAsync<int>("c => { c.strike(); return c.querySelectorAll('.ritual-bolt').length; }"));

        await E2EHelpers.CreateCampaignAsync(page, "No circle here", "srd5e");
        await Assertions.Expect(circle).ToHaveCountAsync(0);
    }
}
