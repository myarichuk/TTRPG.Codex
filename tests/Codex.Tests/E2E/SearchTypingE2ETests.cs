using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>A search box keeps every letter of fast typing. The server's answer to an early letter used to put the box back to that letter
/// (value= with @oninput), which only a browser and a real connection show.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class SearchTypingE2ETests(AppFixture app) : IClassFixture<AppFixture>
{
    [Fact]
    public async Task TheLibraryAndTheBestiary_KeepEveryLetter_Async()
    {
        const string password = "Correct-Horse-1";
        const string word = "concentration";
        var run = Guid.NewGuid().ToString("N")[..12];
        await app.SeedUserAsync("gm-" + run, "gm_" + run, password, "Player");
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "gm_" + run, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Typing", "srd5e");
        foreach (var section in new[] { "library", "bestiary" })
        {
            await E2EHelpers.GotoInteractiveAsync(page, $"/campaigns/{campaignId}/{section}");
            await E2EHelpers.WaitForSplashGoneAsync(page);
            var box = page.GetByTestId(section + "-search");
            // The loss came and went with the timing, about one time in five: ten goes at three speeds.
            for (var i = 0; i < 10; i++)
            {
                await box.FillAsync(string.Empty);
                await box.PressSequentiallyAsync(word, new() { Delay = i % 3 * 15 });
                await page.WaitForTimeoutAsync(400);
                Assert.Equal(word, await box.InputValueAsync());
            }
        }
    }
}
