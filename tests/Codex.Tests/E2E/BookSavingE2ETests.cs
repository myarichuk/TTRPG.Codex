using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>What the GM typed in the book is not lost (docs/BOOK_EXPORT.md 68): through a dropped connection, a page that loads again before the
/// save, and a second tab. And the editor on a phone, the More menu by keyboard, and the dock's remembered tab.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BookSavingE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public BookSavingE2ETests(AppFixture app) => _app = app;

    private async Task<(IBrowserContext Context, IPage Page, string CampaignId)> StartAsync(string name, BrowserNewContextOptions? options = null)
    {
        const string password = "Correct-Horse-1";
        var dmId = "bsav-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        options ??= new BrowserNewContextOptions();
        options.BaseURL = _app.BaseUrl;
        var context = await _app.Browser.NewContextAsync(options);
        var dm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, name);
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor { Id = "bsav-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Biography = "Keeps the lighthouse.", Visibility = Codex.Runtime.ActorVisibility.Known }]);
        return (context, dm, campaignId);
    }

    private static async Task OpenCastAsync(IPage page, string campaignId)
    {
        await E2EHelpers.OpenBookAsync(page, campaignId, "party", "cast");
        await Assertions.Expect(page.Locator(".cm-content")).ToContainTextAsync("Keeps the lighthouse", new() { Timeout = 30_000 });
    }

    private static async Task TypeAtEndAsync(IPage page, string text)
    {
        await page.Locator(".cm-content").ClickAsync();
        await page.Keyboard.PressAsync("ControlOrMeta+End");
        await page.Keyboard.TypeAsync(text);
    }

    private static async Task<string> StoredAsync(IPage page, string campaignId) =>
        await (await page.APIRequest.GetAsync($"/campaigns/{campaignId}/book-file/party/draft/en/md")).TextAsync();

    [Fact]
    public async Task TextTypedWhileTheConnectionIsDown_IsMarkedUnsaved_AndIsSavedOnceItIsBack()
    {
        var (context, dm, campaignId) = await StartAsync("Dropped");
        await using var _ = context;
        await OpenCastAsync(dm, campaignId);

        await context.SetOfflineAsync(true);
        await TypeAtEndAsync(dm, "\nTYPED_OFFLINE");
        await Assertions.Expect(dm.GetByTestId("book-draft-unsaved")).ToBeVisibleAsync();
        await dm.WaitForTimeoutAsync(3000); // past the first try to save, which goes nowhere
        await Assertions.Expect(dm.GetByTestId("book-draft-unsaved")).ToBeVisibleAsync();

        await context.SetOfflineAsync(false);
        await Assertions.Expect(dm.GetByTestId("book-draft-unsaved")).ToBeHiddenAsync(new() { Timeout = 90_000 });
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        Assert.Contains("TYPED_OFFLINE", await StoredAsync(dm, campaignId));
    }

    [Fact]
    public async Task APageThatLoadsAgainBeforeTheSave_AsksFirst_AndOffersTheTextBack()
    {
        var (context, dm, campaignId) = await StartAsync("Quick close");
        await using var _ = context;
        await OpenCastAsync(dm, campaignId);

        await TypeAtEndAsync(dm, "\nTYPED_AND_GONE");
        var asked = false;
        dm.Dialog += async (_, dialog) => { asked = dialog.Type == "beforeunload"; await dialog.AcceptAsync(); };
        await dm.ReloadAsync();
        Assert.True(asked);

        // Whether the save got through as the page left is a race; the text is there either way.
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("Keeps the lighthouse", new() { Timeout = 30_000 });
        var kept = dm.GetByTestId("book-kept");
        await Assertions.Expect(kept.Or(dm.Locator(".cm-content", new() { HasText = "TYPED_AND_GONE" })).First).ToBeVisibleAsync();
        if (await kept.IsVisibleAsync())
        {
            await Assertions.Expect(kept).ToContainTextAsync("Cast");
            await dm.GetByTestId("book-kept-back").ClickAsync();
        }

        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("TYPED_AND_GONE");
        await Assertions.Expect(dm.GetByTestId("book-draft-unsaved")).ToBeHiddenAsync(new() { Timeout = 15_000 });
        Assert.Contains("TYPED_AND_GONE", await StoredAsync(dm, campaignId));
    }

    [Fact]
    public async Task ASecondTabThatLostTheSave_SaysSoAloud_TakesNoMoreTyping_AndReloadOffersItsTextBack()
    {
        var (context, a, campaignId) = await StartAsync("Two tabs");
        await using var _ = context;
        await OpenCastAsync(a, campaignId);
        var b = await context.NewPageAsync();
        await OpenCastAsync(b, campaignId);

        await TypeAtEndAsync(a, "\nFROM_TAB_A");
        await Assertions.Expect(a.GetByTestId("book-draft-unsaved")).ToBeHiddenAsync(new() { Timeout = 15_000 });
        await TypeAtEndAsync(b, "\nFROM_TAB_B");

        var state = b.GetByTestId("book-draft-save-state");
        await Assertions.Expect(state).ToHaveAttributeAsync("role", "alert", new() { Timeout = 15_000 });
        await Assertions.Expect(state).ToContainTextAsync("another tab");
        await Assertions.Expect(b.Locator(".cm-content")).ToHaveAttributeAsync("contenteditable", "false");

        // Reload neither asks whether to leave nor loses the line: the page that loads has A's text and offers B's.
        await b.GetByTestId("book-draft-reload").ClickAsync();
        await Assertions.Expect(b.GetByTestId("book-kept")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(b.Locator(".cm-content")).ToContainTextAsync("FROM_TAB_A");
        await b.GetByTestId("book-kept-drop").ClickAsync();
        await Assertions.Expect(b.GetByTestId("book-kept")).ToHaveCountAsync(0);
        Assert.DoesNotContain("FROM_TAB_B", await StoredAsync(b, campaignId));
    }

    [Fact]
    public async Task OnAPhone_TheFinishedPagesFillTheScreen_AndTheTextHasRoomToWrite()
    {
        var (context, dm, campaignId) = await StartAsync("Phone", new BrowserNewContextOptions { ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true });
        await using var _ = context;
        await dm.GotoAsync($"/campaigns/{campaignId}/book/party");
        await E2EHelpers.WaitForInteractiveAsync(dm);
        var pages = dm.GetByTestId("book-draft-preview");
        await Assertions.Expect(pages).ToBeVisibleAsync(new() { Timeout = 30_000 });
        Assert.True((await pages.BoundingBoxAsync())!.Height > 500);

        await dm.GetByTestId("book-edit").ClickAsync();
        var code = dm.GetByTestId("book-draft-code");
        await Assertions.Expect(code).ToBeVisibleAsync(new() { Timeout = 30_000 });
        Assert.True((await code.BoundingBoxAsync())!.Height > 250);
        Assert.Equal(0, await dm.EvaluateAsync<int>("document.documentElement.scrollWidth - document.documentElement.clientWidth"));
    }

    [Fact]
    public async Task TheMoreMenuTakesArrowKeysAndEscape_AndTheCheatSheetTabIsRemembered()
    {
        var (context, dm, campaignId) = await StartAsync("Keys");
        await using var _ = context;
        await OpenCastAsync(dm, campaignId);

        var more = dm.GetByTestId("book-draft-more");
        await more.FocusAsync();
        await dm.Keyboard.PressAsync("Enter");
        var items = dm.Locator(".book-draft-menu [role^=menuitem]");
        await Assertions.Expect(items.First).ToBeFocusedAsync();
        await dm.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(items.Nth(1)).ToBeFocusedAsync();
        await dm.Keyboard.PressAsync("End");
        await Assertions.Expect(items.Last).ToBeFocusedAsync();
        await dm.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(items.First).ToBeFocusedAsync();
        await dm.Keyboard.PressAsync("Escape");
        await Assertions.Expect(dm.Locator(".book-draft-menu")).ToHaveCountAsync(0);
        await Assertions.Expect(more).ToBeFocusedAsync();

        // A click elsewhere closes it too.
        await more.ClickAsync();
        await Assertions.Expect(items.First).ToBeVisibleAsync();
        await dm.GetByTestId("book-draft-save-state").ClickAsync();
        await Assertions.Expect(dm.Locator(".book-draft-menu")).ToHaveCountAsync(0);

        var cheats = dm.GetByTestId("book-draft-tab-cheats");
        await cheats.ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-cheats")).ToBeVisibleAsync();
        await dm.WaitForTimeoutAsync(500);
        await dm.ReloadAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-cheats")).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 30_000 });
    }
}
