using Codex.Localization;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// The app in Russian and Hebrew: the language switch, the right-to-left layout, that the choice follows a user to
/// their next sign-in, and that no main page overflows sideways or leaves a control without an accessible name.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class LocalizationE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public LocalizationE2ETests(AppFixture app) => _app = app;

    private static Task<string> AttributeAsync(IPage page, string name) =>
        page.EvaluateAsync<string>($"() => document.documentElement.getAttribute('{name}') ?? ''");

    private static async Task<bool> OverflowsAsync(IPage page) =>
        await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > window.innerWidth + 1");

    [Fact]
    public async Task SignInPage_FollowsTheLanguage_AndDirection()
    {
        foreach (var (tag, dir) in new[] { ("ru", "ltr"), ("he", "rtl"), ("en", "ltr") })
        {
            await using var context = await _app.Browser.NewContextAsync(new() { BaseURL = _app.BaseUrl });
            var page = await context.NewPageAsync();
            await page.GotoAsync($"/set-culture?culture={tag}&returnUrl=/login");

            Assert.Equal(tag, await AttributeAsync(page, "lang"));
            Assert.Equal(dir, await AttributeAsync(page, "dir"));
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = Localizer.For(tag)["Page.Login.Heading"] })).ToBeVisibleAsync();
            Assert.False(await OverflowsAsync(page), $"/login overflows sideways in {tag}");
            Assert.Empty(await E2EHelpers.UnlabelledControlsAsync(page));
        }
    }

    [Fact]
    public async Task MainPages_InRussianAndHebrew_HaveNoOverflowOrUnlabelledControls_AndTheChoiceIsRemembered()
    {
        const string password = "Correct-Horse-1";
        var userId = "i18n-dm-" + Guid.NewGuid();
        var username = "dm_" + userId;
        await _app.SeedUserAsync(userId, username, password, "Player");

        await using var first = await _app.Browser.NewContextAsync(new() { BaseURL = _app.BaseUrl });
        var page = await first.NewPageAsync();
        await E2EHelpers.LoginAsync(page, username, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Lokalisierung Test", "srd5e");

        foreach (var tag in new[] { "ru", "he" })
        {
            var text = Localizer.For(tag);
            await page.GotoAsync($"/set-culture?culture={tag}&returnUrl=/campaigns/{campaignId}");
            await E2EHelpers.WaitForInteractiveAsync(page);

            Assert.Equal(tag, await AttributeAsync(page, "lang"));
            Assert.Equal(tag == "he" ? "rtl" : "ltr", await AttributeAsync(page, "dir"));
            var nav = page.GetByRole(AriaRole.Navigation, new() { Name = text["Layout.Nav.Main"] });
            await Assertions.Expect(nav).ToBeVisibleAsync();
            await Assertions.Expect(nav.GetByRole(AriaRole.Link, new() { Name = text["Layout.Nav.Library"] })).ToBeVisibleAsync();

            foreach (var section in new[] { "", "library", "settings" })
            {
                await E2EHelpers.GoToSectionAsync(page, campaignId, section);
                Assert.False(await OverflowsAsync(page), $"/campaigns/…/{section} overflows sideways in {tag}");
                Assert.Empty(await E2EHelpers.UnlabelledControlsAsync(page));
            }
        }

        // Hebrew was the last choice: it is remembered on the user, so a brand-new browser lands in Hebrew after signing in.
        await using var second = await _app.Browser.NewContextAsync(new() { BaseURL = _app.BaseUrl });
        var fresh = await second.NewPageAsync();
        await E2EHelpers.LoginAsync(fresh, username, password);
        Assert.Equal("he", await AttributeAsync(fresh, "lang"));
        Assert.Equal("rtl", await AttributeAsync(fresh, "dir"));
    }

    /// <summary>The words on the page itself, without the shell's language menu, which names every language in its own letters.</summary>
    private static Task<bool> HasHebrewAsync(IPage page) =>
        page.EvaluateAsync<bool>("() => /[\\u0590-\\u05FF]/.test(document.querySelector('main').innerText)");

    [Fact]
    public async Task AtOneTable_EachPageKeepsItsOwnLanguage_WhoeverMakesTheChange()
    {
        const string password = "Correct-Horse-1";
        var dmId = "lang-dm-" + Guid.NewGuid();
        var playerId = "lang-p1-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await _app.SeedUserAsync(playerId, "p_" + playerId, password, "Player");
        await using var dmContext = await _app.Browser.NewContextAsync(new() { BaseURL = _app.BaseUrl });
        await using var playerContext = await _app.Browser.NewContextAsync(new() { BaseURL = _app.BaseUrl });
        var dm = await dmContext.NewPageAsync();
        var player = await playerContext.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        await E2EHelpers.LoginAsync(player, "p_" + playerId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Two languages");
        await E2EHelpers.JoinAsync(player, await E2EHelpers.ReadInviteLinkAsync(dm, campaignId));
        await _app.SeedActorsAsync(
        [
            new Codex.Web.TestSeedActor { Id = "lang-pc-" + playerId, CampaignId = campaignId, Name = "Aria", Kind = Codex.Runtime.ActorKind.PlayerCharacter, OwnerUserId = playerId, Hp = 12, HpMax = 12 }
        ]);

        // The player waits in English while a GM who reads Hebrew starts the table, then the fight: both changes redraw the player's page.
        await E2EHelpers.GoToSectionAsync(player, campaignId, "table");
        await Assertions.Expect(player.GetByText("Waiting for the GM")).ToBeVisibleAsync();
        await dm.GotoAsync($"/set-culture?culture=he&returnUrl=/campaigns/{campaignId}/table");
        await E2EHelpers.WaitForInteractiveAsync(dm);
        await dm.GetByTestId("start-table").ClickAsync();
        await Assertions.Expect(player.GetByTestId("initiative-header")).ToBeVisibleAsync(new() { Timeout = 15_000 });
        Assert.False(await HasHebrewAsync(player), "the player's page turned Hebrew when the GM started the table: " + await player.Locator("main").InnerTextAsync());

        await dm.GetByTestId("start-encounter").ClickAsync();
        await dm.GetByTestId("add-to-initiative-select").WaitForAsync();
        await dm.GetByTestId("add-to-initiative-select").SelectOptionAsync(new SelectOptionValue { Label = "Aria" });
        await dm.GetByTestId("manual-initiative-input").FillAsync("15");
        await dm.GetByTestId("set-initiative-btn").ClickAsync();
        await Assertions.Expect(player.GetByTestId("participant-row")).ToHaveCountAsync(1);
        Assert.False(await HasHebrewAsync(player), "the player's page turned Hebrew when the GM changed the table: " + await player.Locator("main").InnerTextAsync());
        Assert.True(await HasHebrewAsync(dm));
    }

    [Fact]
    public async Task RegisteringInHebrew_IsRememberedOnTheNextSignIn()
    {
        var username = "ivrit_" + Guid.NewGuid().ToString("N")[..8];
        const string password = "Correct-Horse-1";

        await using var first = await _app.Browser.NewContextAsync(new() { BaseURL = _app.BaseUrl });
        var page = await first.NewPageAsync();
        await page.GotoAsync("/set-culture?culture=he&returnUrl=/register");
        Assert.Equal("rtl", await AttributeAsync(page, "dir"));
        await page.Locator("#username").FillAsync(username);
        await page.Locator("#password").FillAsync(password);
        await page.Locator("#confirmPassword").FillAsync(password);
        await page.Locator("form[method=post] button[type=submit], form[method=post] input[type=submit]").First.ClickAsync();
        await page.WaitForAddressAsync(url => !url.Contains("/register"));

        // A different browser, sign-in page still in English: the language saved at sign-up wins once signed in.
        await using var second = await _app.Browser.NewContextAsync(new() { BaseURL = _app.BaseUrl });
        var fresh = await second.NewPageAsync();
        await E2EHelpers.LoginAsync(fresh, username, password);

        Assert.Equal("he", await AttributeAsync(fresh, "lang"));
        Assert.Equal("rtl", await AttributeAsync(fresh, "dir"));
    }
}
