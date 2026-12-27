using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>The Source pane's tabs and snippet bar, the outline tree and the GM's own chapters (docs/BOOK_EXPORT.md 52).</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BookSourceE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public BookSourceE2ETests(AppFixture app) => _app = app;

    private async Task<(IPage Page, string CampaignId, List<string> Errors)> StartAsync(string name, string edition)
    {
        const string password = "Correct-Horse-1";
        var dmId = "bsrc-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var errors = new List<string>();
        dm.PageError += (_, e) => errors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, name);
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor { Id = "bsrc-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Biography = "Keeps the lighthouse.", Visibility = Codex.Runtime.ActorVisibility.Known }]);
        await E2EHelpers.OpenBookAsync(dm, campaignId, edition);
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".page").First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        return (dm, campaignId, errors);
    }

    /// <summary>A brew typed into a chapter (docs/BOOK_EXPORT.md 63): a stain gets its shape in the preview, and a picture's web address goes to the server,
    /// which refuses one that is not public and says so among the problems.</summary>
    [Fact]
    public async Task APastedStain_IsDrawn_AndAPicturesAddressTheServerWillNotFetch_IsAProblem()
    {
        var (dm, _, errors) = await StartAsync("Paste", "party");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.InsertTextAsync("\n\n{{watercolor3,top:100px,left:90px,width:200px}}\n\n![A lost map](https://127.0.0.1/map.png){width:80px}\n");

        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(preview.Locator(".watercolor3")).ToHaveCSSAsync("mask-image", new Regex("^url\\(\"data:image/webp"), new() { Timeout = 30_000 });
        await Assertions.Expect(preview.Locator(".art-missing", new() { HasText = "A lost map" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-web-failed")).ToContainTextAsync("https://127.0.0.1/map.png", new() { Timeout = 30_000 });
        Assert.Empty(errors);
    }

    [Fact]
    public async Task TheSourceHasTextStyleAndTheme_TheThemeIsReadOnly_AndCopiesToStyle_AndTheSecretSnippetIsTheGmEditionsOnly()
    {
        var (dm, campaignId, errors) = await StartAsync("Tabs", "party");
        Assert.Equal(0, await dm.GetByTestId("book-snippet-secret").CountAsync());
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await Assertions.Expect(dm.GetByTestId("book-snippet-secret")).ToBeVisibleAsync();

        // A snippet writes its block around nothing at the cursor, as an edit that is saved.
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.GetByTestId("book-snippet-note").ClickAsync();
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("{{note");
        await dm.GetByTestId("book-snippet-page").ClickAsync();
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("\\page");
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved", new() { Timeout = 15_000 });
        // The page the break starts is numbered in the gutter.
        await Assertions.Expect(dm.Locator(".cm-book-pageno").First).ToContainTextAsync(new Regex(@"p\. \d+"), new() { Timeout = 15_000 });

        // The tabs: Theme shows the theme's sheet and takes no typing; Copy to Style adds it to the GM's own sheet.
        await dm.GetByTestId("book-source-tab-theme").ClickAsync();
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync(".page");
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.TypeAsync("ZZZNOTTYPED");
        Assert.DoesNotContain("ZZZNOTTYPED", await dm.Locator(".cm-content").InnerTextAsync());
        await dm.GetByTestId("book-theme-copy").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-css")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("Copied from the theme");
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved", new() { Timeout = 15_000 });
        // The chapter's text was not touched by the theme's tab.
        await dm.GetByTestId("book-source-tab-text").ClickAsync();
        // Waits for the editor to leave the Style sheet: a snapshot taken at once still reads the tab that was showing (Chromium 153).
        await Assertions.Expect(dm.Locator(".cm-content")).Not.ToContainTextAsync("Copied from the theme");
        Assert.DoesNotContain("ZZZNOTTYPED", await dm.Locator(".cm-content").InnerTextAsync());
        Assert.Empty(errors);
    }

    /// <summary>The cheat sheet (docs/BOOK_EXPORT.md 66): what is picked is drawn in the theme, Insert writes it around the selection, and it goes with the theme.</summary>
    [Fact]
    public async Task TheCheatSheet_DrawsWhatIsPicked_AndInsertWritesIt_AndTheThemesOwnGoWithIt()
    {
        var (dm, _, errors) = await StartAsync("Cheats", "party");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await dm.GetByTestId("book-draft-tab-cheats").ClickAsync();
        Assert.Equal(0, await dm.GetByTestId("book-cheat-secret").CountAsync());
        await dm.GetByTestId("book-cheat-scrap").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-cheat-scrap")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(dm.GetByTestId("book-cheats-markup")).ToContainTextAsync("{{note,scrap");
        var example = dm.FrameLocator("[data-testid=book-cheats-example]");
        await Assertions.Expect(example.Locator(".block.note.scrap")).ToBeInViewportAsync();

        // The selected words go into the block.
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\n\nPUBLIC_WRITTEN");
        await dm.Keyboard.PressAsync("Shift+Home");
        await dm.GetByTestId("book-cheats-insert").ClickAsync();
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".block.note.scrap")).ToHaveTextAsync("PUBLIC_WRITTEN");
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved", new() { Timeout = 15_000 });

        // A picture's shape is a variant of it.
        await dm.GetByTestId("book-cheat-portrait").ClickAsync();
        await dm.GetByTestId("book-cheat-word-oval").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-cheats-markup")).ToContainTextAsync("{{portrait,oval");
        await Assertions.Expect(example.Locator(".block.portrait.oval")).ToBeInViewportAsync();

        // Insert is for a chapter's text. Another theme has no note of this kind.
        await dm.GetByTestId("book-draft-css").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-cheats-insert")).ToBeDisabledAsync();
        await dm.GetByTestId("book-draft-theme").SelectOptionAsync("ashen-vellum");
        await Assertions.Expect(dm.GetByTestId("book-cheat-scrap")).ToHaveCountAsync(0);
        await Assertions.Expect(dm.GetByTestId("book-cheat-portrait")).ToBeVisibleAsync();
        Assert.Empty(errors);
    }

    [Fact]
    public async Task TheOutlineShowsTheHeadingsOfTheLiveText_AndTakesArrowKeys_AndTheGmAddsRenamesMovesAndDeletesAChapter()
    {
        var (dm, _, errors) = await StartAsync("Outline", "party");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\n\n## A typed heading\n\ntext\n\n```\n## inside a fence\n```\n");
        var row = dm.Locator("[data-testid=book-tree-heading]", new() { HasText = "A typed heading" });
        await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 10_000 });
        // A heading in a fence is not one.
        await Assertions.Expect(dm.Locator("[data-testid=book-tree-heading]", new() { HasText = "inside a fence" })).ToHaveCountAsync(0);
        await dm.Locator("[data-testid=book-draft-chapter][data-section=front]").ClickAsync();
        // The second click must come after the first has taken effect: two server round trips can finish in either order, and the
        // chapter that finishes last is the one shown (the cursor then stays on an empty line of Cover and contents).
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=front]")).ToHaveAttributeAsync("aria-current", "true");
        await row.ClickAsync(); // opens Cast again (the open chapters stay open) and puts the cursor on the heading
        await Assertions.Expect(dm.Locator(".cm-activeLine")).ToContainTextAsync("A typed heading");

        // Keys: Down moves to the next row, Home to the first.
        await dm.Locator("[data-testid=book-draft-chapter][data-section=front]").FocusAsync();
        await dm.Keyboard.PressAsync("ArrowDown");
        Assert.True(await dm.EvaluateAsync<bool>("document.activeElement?.getAttribute('role') === 'treeitem' && document.activeElement.dataset.section !== 'front'"));
        await dm.Keyboard.PressAsync("Home");
        Assert.Equal("front", await dm.EvaluateAsync<string>("document.activeElement.dataset.section"));

        // A chapter of the GM's own: added after the one shown, renamed, moved, and deleted after asking.
        await dm.GetByTestId("book-add-chapter").ClickAsync();
        await dm.GetByTestId("book-add-input").FillAsync("Handouts");
        await dm.GetByTestId("book-add-input").PressAsync("Enter");
        var own = dm.Locator("[data-testid=book-draft-chapter]", new() { HasText = "Handouts" });
        await Assertions.Expect(own).ToBeVisibleAsync(new() { Timeout = 15_000 });
        await Assertions.Expect(own).ToHaveAttributeAsync("aria-current", "true");
        await dm.GetByTestId("book-own-menu").ClickAsync();
        await dm.GetByTestId("book-own-rename").ClickAsync();
        await dm.GetByTestId("book-own-rename-input").FillAsync("Props");
        await dm.GetByTestId("book-own-rename-input").PressAsync("Enter");
        own = dm.Locator("[data-testid=book-draft-chapter]", new() { HasText = "Props" });
        await Assertions.Expect(own).ToBeVisibleAsync();
        await dm.GetByTestId("book-own-menu").ClickAsync();
        await dm.GetByTestId("book-own-up").ClickAsync();
        await Assertions.Expect(own).ToBeVisibleAsync();
        await dm.GetByTestId("book-own-menu").ClickAsync();
        await dm.GetByTestId("book-own-delete").ClickAsync();
        // Nothing is deleted until it is confirmed.
        await Assertions.Expect(dm.GetByTestId("book-own-delete-ask")).ToBeVisibleAsync();
        await Assertions.Expect(own).ToBeVisibleAsync();
        await dm.GetByTestId("book-own-delete-yes").ClickAsync();
        await Assertions.Expect(own).ToHaveCountAsync(0, new() { Timeout = 15_000 });
        Assert.Empty(errors);
    }

    [Fact]
    public async Task AClickInThePages_MovesTheCursorToTheHeadingAbove_TheCursorMovesThePages_AndFollowCanBeTurnedOff()
    {
        var (dm, _, errors) = await StartAsync("Follow", "party");
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\n\n## First marker\n\nalpha\n\n\\page\n\n## Second marker\n\nbeta\n");
        await Assertions.Expect(preview.Locator("h2", new() { HasText = "Second marker" })).ToBeVisibleAsync(new() { Timeout = 15_000 });
        await Assertions.Expect(dm.GetByTestId("book-page-status")).ToContainTextAsync("Page");

        // A click on the second heading's page puts the cursor on that heading.
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+Home");
        await E2EHelpers.ClickInPagesAsync(preview.Locator("h2", new() { HasText = "Second marker" }));
        await Assertions.Expect(dm.Locator(".cm-activeLine")).ToContainTextAsync("Second marker");

        // With following off, a click leaves the cursor where it was.
        await dm.GetByTestId("book-follow").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-follow")).ToHaveAttributeAsync("aria-pressed", "false");
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+Home");
        await E2EHelpers.ClickInPagesAsync(preview.Locator("h2", new() { HasText = "Second marker" }));
        await Assertions.Expect(dm.Locator(".cm-activeLine")).Not.ToContainTextAsync("Second marker");
        Assert.Empty(errors);
    }

    /// <summary>Arranging on the page (docs/BOOK_EXPORT.md 67): a click selects a stain, a drag writes its new place as one undo step, and a click on plain
    /// text goes to its own line, in another chapter too. Undo never brings back another chapter's text.</summary>
    [Fact]
    public async Task AThingOnThePage_IsDraggedIntoItsMarkup_AndAClickOnTextGoesToItsLineInItsChapter()
    {
        var (dm, _, errors) = await StartAsync("Arrange", "party");
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        var code = dm.Locator(".cm-content");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await code.ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.InsertTextAsync("\n\n\\page\n\n## Marker\n\nalpha words\n\nbeta words\n\n{{watercolor3,top:300px,left:90px,width:200px}}\n");
        await Assertions.Expect(preview.Locator(".watercolor3")).ToHaveCSSAsync("mask-image", new Regex("^url\\(\"data:image/webp"), new() { Timeout = 30_000 });

        // A paragraph's own line, not the heading over it.
        await E2EHelpers.ClickInPagesAsync(preview.Locator("p", new() { HasText = "beta words" }));
        await Assertions.Expect(dm.Locator(".cm-activeLine")).ToHaveTextAsync("beta words");

        // The stain: selected, dragged to the right and down, and undone in one step. Its box reaches far below the page, so the click is near its top.
        await E2EHelpers.ClickInPagesAsync(preview.Locator(".watercolor3"), new() { X = 60, Y = 60 });
        await Assertions.Expect(dm.GetByTestId("book-arrange")).ToBeVisibleAsync();
        await Assertions.Expect(dm.Locator(".cm-activeLine")).ToContainTextAsync("watercolor3");
        var box = (await preview.Locator("#book-arrange").BoundingBoxAsync())!;
        await dm.Mouse.MoveAsync(box.X + box.Width / 2, box.Y + 40);
        await dm.Mouse.DownAsync();
        await dm.Mouse.MoveAsync(box.X + box.Width / 2 + 40, box.Y + 40 + 20, new() { Steps = 5 });
        await dm.Mouse.UpAsync();
        await Assertions.Expect(code).Not.ToContainTextAsync("top:300px,left:90px");
        await Assertions.Expect(code).ToContainTextAsync(new Regex(@"\{\{watercolor3,top:3\d\dpx,left:1\d\dpx,width:200px\}\}"));
        await code.FocusAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+z");
        await Assertions.Expect(code).ToContainTextAsync("{{watercolor3,top:300px,left:90px,width:200px}}");

        // The keyboard moves it too, from the toolbar.
        await dm.GetByTestId("book-arrange-move").FocusAsync();
        await dm.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(code).ToContainTextAsync("left:91px");

        // The cover is another chapter's: its title opens that chapter, whose undo has nothing of the last one.
        await E2EHelpers.ClickInPagesAsync(preview.Locator(".page h1").First);
        await Assertions.Expect(dm.Locator(".cm-activeLine")).ToContainTextAsync("# Arrange");
        await Assertions.Expect(dm.GetByTestId("book-arrange")).ToBeHiddenAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+z");
        await Assertions.Expect(code).Not.ToContainTextAsync("watercolor3,top");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task TheCursorMovesThePages_ToTheHeadingAboveIt_UnlessFollowIsOff()
    {
        var (dm, _, errors) = await StartAsync("Cursor", "party");
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\n\n## First marker\n\nalpha\n\n\\page\n\n## Second marker\n\nbeta\n\n\\page\n\n## Third marker\n\ngamma\n");
        await Assertions.Expect(preview.Locator("h2", new() { HasText = "Third marker" })).ToBeAttachedAsync(new() { Timeout = 15_000 });

        // The preview's own scroll position, read in its frame.
        async Task<double> TopAsync() => await dm.Frames.First(f => f != dm.MainFrame).EvaluateAsync<double>("document.scrollingElement.scrollTop");
        async Task<bool> WaitAsync(Func<double, bool> ok)
        {
            for (var i = 0; i < 50; i++)
            {
                if (ok(await TopAsync())) return true;
                await dm.WaitForTimeoutAsync(100);
            }

            return false;
        }

        // The cursor on the third heading brings the pages to it; on the first, back up.
        await dm.Locator(".cm-line", new() { HasText = "Third marker" }).ClickAsync();
        Assert.True(await WaitAsync(t => t > 0), "the pages did not move to the third heading");
        await Assertions.Expect(preview.Locator("h2", new() { HasText = "Third marker" })).ToBeInViewportAsync();
        var third = await TopAsync();
        await dm.Locator(".cm-line", new() { HasText = "First marker" }).ClickAsync();
        Assert.True(await WaitAsync(t => t < third), "the pages did not move back to the first heading");
        await Assertions.Expect(preview.Locator("h2", new() { HasText = "First marker" })).ToBeInViewportAsync();

        // With following off the cursor moves and the pages stay.
        await dm.GetByTestId("book-follow").ClickAsync();
        var kept = await TopAsync();
        await dm.Locator(".cm-line", new() { HasText = "Third marker" }).ClickAsync();
        await dm.WaitForTimeoutAsync(800);
        Assert.Equal(kept, await TopAsync());

        // The two arrows work with following off. The one pointing at the pages takes them to the cursor's heading.
        await dm.GetByTestId("book-jump-pages").ClickAsync();
        await Assertions.Expect(preview.Locator("h2", new() { HasText = "Third marker" })).ToBeInViewportAsync();
        Assert.NotEqual(kept, await TopAsync());
        // The one pointing at the text takes the cursor to what the pages show, and the pages stay.
        await dm.Locator(".cm-line", new() { HasText = "First marker" }).ClickAsync();
        await Assertions.Expect(dm.Locator(".cm-activeLine")).ToContainTextAsync("First marker");
        var shown = await TopAsync();
        await dm.GetByTestId("book-jump-text").ClickAsync();
        await Assertions.Expect(dm.Locator(".cm-activeLine")).ToContainTextAsync("Third marker");
        Assert.Equal(shown, await TopAsync());
        Assert.Empty(errors);
    }
}
