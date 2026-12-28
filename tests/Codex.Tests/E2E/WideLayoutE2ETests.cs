using Codex.Runtime;
using Codex.Web;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>The app on a laptop's screen: every section can be reached, the Library keeps its place and filter, and buttons fit their words.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class WideLayoutE2ETests : IClassFixture<AppFixture>
{
    private const string Password = "Correct-Horse-1";
    private readonly AppFixture _app;

    public WideLayoutE2ETests(AppFixture app) => _app = app;

    private async Task<(IBrowserContext Context, IPage Page, string CampaignId)> SignInAsDmAsync(string campaignName, int width = 1280, int height = 720)
    {
        var userId = "wide-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(userId, "dm_" + userId, Password, "Player");
        var context = await _app.Browser.NewContextAsync(new() { BaseURL = _app.BaseUrl, ViewportSize = new ViewportSize { Width = width, Height = height } });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "dm_" + userId, Password);
        return (context, page, await E2EHelpers.CreateCampaignAsync(page, campaignName, "srd5e"));
    }

    private static Task<double> ScrollAsync(IPage page) => page.EvaluateAsync<double>("() => window.scrollY");

    [Fact]
    public async Task TheLastSection_CanBeReached_OnAWindowTooShortForTheSideMenu()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Short Window", height: 520);
        await using var _ = context;
        await E2EHelpers.GoToSectionAsync(page, campaignId, "");

        var settings = page.GetByTestId("section-settings");
        await settings.ScrollIntoViewIfNeededAsync();
        var box = (await settings.BoundingBoxAsync())!;
        // The browser scrolls by whole pixels, and the rows above need not add up to one: up to a pixel of the row's edge may stay below.
        Assert.True(box.Y >= 0 && box.Y + box.Height < 521, $"Settings is at y={box.Y} on a window 520 high");
        await settings.ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/settings$"));
        Assert.True(await page.Locator(".ws-nav").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth"), "the side menu scrolls sideways");
    }

    [Fact]
    public async Task TheCampaignBook_IsInSightInTheSideMenu_OnALaptop()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("The Long Road to Saltmere", 1440, 900);
        await using var _ = context;
        await E2EHelpers.GoToSectionAsync(page, campaignId, "");
        var box = (await page.GetByTestId("section-book").BoundingBoxAsync())!;
        Assert.True(box.Y + box.Height <= 900, $"the campaign book ends at {box.Y + box.Height} on a window 900 high");
    }

    /// <summary>An entry opened from All leaves the list on All and where it was scrolled, stays in view beside it, and so does closing it.</summary>
    [Theory]
    [InlineData(1280)]
    [InlineData(1000)]
    public async Task ALibraryEntry_OpensBesideTheList_WhichKeepsItsFilterAndPlace(int width)
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Wide Library", width);
        await using var _ = context;
        await E2EHelpers.GoToSectionAsync(page, campaignId, "library");
        await Assertions.Expect(page.GetByTestId("library-item").Nth(100)).ToBeAttachedAsync();
        await page.WaitForFunctionAsync("() => document.documentElement.scrollHeight > 5000");
        var rows = await page.GetByTestId("library-item").CountAsync();

        // A click the splash still covers is tried again, and Playwright scrolls the row to another place for that.
        await E2EHelpers.WaitForSplashGoneAsync(page);
        await page.EvaluateAsync("() => window.scrollTo({ top: 3000, behavior: 'instant' })");
        var row = await page.EvaluateAsync<int>(
            "() => [...document.querySelectorAll('[data-testid=library-item]')].findIndex(a => { const r = a.getBoundingClientRect(); return r.top > 200 && r.bottom < innerHeight - 100; })");
        var item = page.GetByTestId("library-item").Nth(row);
        var name = (await item.TextContentAsync())!.Trim();
        // Where the list was when the click landed: Playwright may scroll the row before it clicks.
        await page.EvaluateAsync("() => document.addEventListener('click', () => window.clickedAt = window.scrollY, { capture: true, once: true })");
        await item.ClickAsync();
        var place = await page.EvaluateAsync<double>("() => window.clickedAt");
        Assert.True(place > 2000, $"the row was clicked with the list at {place}");

        var detail = page.GetByTestId("library-detail");
        await Assertions.Expect(detail).ToContainTextAsync(name);
        await page.WaitForTimeoutAsync(800);
        Assert.True(Math.Abs(await ScrollAsync(page) - place) < 2, $"opening an entry moved the list from {place} to {await ScrollAsync(page)}");
        Assert.True((await detail.BoundingBoxAsync())!.Y is >= 0 and < 300, "the entry is not in view beside the list");
        Assert.Equal(rows, await page.GetByTestId("library-item").CountAsync());
        var all = page.GetByRole(AriaRole.Button, new() { Name = "All", Exact = true });
        await Assertions.Expect(all).ToHaveAttributeAsync("aria-pressed", "true");

        await detail.GetByRole(AriaRole.Link, new() { Name = "Close detail" }).ClickAsync();
        await Assertions.Expect(detail).ToBeHiddenAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/library$"));
        await page.WaitForTimeoutAsync(800);
        Assert.True(Math.Abs(await ScrollAsync(page) - place) < 2, $"closing the entry moved the list from {place} to {await ScrollAsync(page)}");
        await Assertions.Expect(all).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Fact]
    public async Task ThePreviewsButtons_AreAsWideAsTheirWords_InEveryLanguage()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Preview Buttons", 1440);
        await using var _ = context;
        foreach (var language in new[] { "en", "ru", "he" })
        {
            await page.GotoAsync($"/set-culture?culture={language}&returnUrl=/campaigns/{campaignId}");
            await E2EHelpers.WaitForInteractiveAsync(page);
            await E2EHelpers.OpenBookAsync(page, campaignId, "party");
            foreach (var id in new[] { "book-zoom-fit", "book-zoom-100", "book-follow" })
            {
                var button = page.GetByTestId(id);
                await Assertions.Expect(button).ToBeVisibleAsync();
                Assert.True(await button.EvaluateAsync<bool>("""
                    el => { const box = el.getBoundingClientRect(); const range = document.createRange(); range.selectNodeContents(el); const words = range.getBoundingClientRect();
                            return words.left >= box.left && words.right <= box.right && words.height <= box.height; }
                    """), $"{id} is narrower than its words in {language}");
            }
        }
    }

    [Fact]
    public async Task AListWithoutMarkers_HasNoIndent_InHebrewEither()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Hebrew Lists");
        await using var _ = context;
        await page.GotoAsync($"/set-culture?culture=he&returnUrl=/campaigns/{campaignId}/library");
        await E2EHelpers.WaitForInteractiveAsync(page);
        var list = page.GetByTestId("library-results");
        await Assertions.Expect(list).ToBeVisibleAsync();
        Assert.Equal("0px 0px", await list.EvaluateAsync<string>("el => getComputedStyle(el).paddingLeft + ' ' + getComputedStyle(el).paddingRight"));
    }
}
