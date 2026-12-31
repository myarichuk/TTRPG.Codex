using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// The book editor's preview in each browser engine a GM may use (docs/BOOK_EXPORT.md 41.20): Chromium, WebKit (Safari's) and Firefox. The PDF is
/// always printed by the server's Chromium; the preview is drawn by the GM's own browser, so it must draw, measure and update there too.
/// An engine this machine does not have is passed over (only Chromium is required; <c>playwright install webkit firefox</c> adds the others).
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BookDraftEnginesE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public BookDraftEnginesE2ETests(AppFixture app) => _app = app;

    // Each chapter page with text in its second column, and how far above the foot of the content box its first column ends, in the page's
    // own pixels. The columns fill top to bottom, so a page that reached its second column has a full first one. The last page of a chapter has
    // level columns instead (56): there it is how far apart the two end.
    private const string FirstColumnGaps = @"() => {
        const d = document.querySelector('[data-testid=book-draft-preview]').contentDocument, w = d.defaultView;
        return [...d.querySelectorAll('.page')].filter(p => p.querySelector('.chapter') || (p.dataset.section && p.dataset.section !== 'front')).map(page => {
            const box = page.getBoundingClientRect(), scale = box.width / page.offsetWidth, cs = w.getComputedStyle(page);
            const foot = box.bottom - parseFloat(cs.paddingBottom) * scale, middle = box.left + box.width / 2;
            // Text only, as Fit pages counts it: no page number or footer (placed absolutely), no empty filler, not the chapter's title.
            const text = el => !['absolute', 'fixed'].includes(w.getComputedStyle(el).position) && el.textContent.trim() !== '' && el.tagName !== 'H1';
            const rects = [...page.querySelectorAll('.columnWrapper > *')].filter(text).flatMap(el => [...el.getClientRects()]).filter(r => r.height > 0);
            const left = rects.filter(r => r.right <= middle), right = rects.filter(r => r.left >= middle);
            if (!right.length || !left.length) return null;
            const end = side => Math.max(...side.map(r => r.bottom));
            return Math.round((page.dataset.level ? Math.abs(end(left) - end(right)) : foot - end(left)) / scale);
        }).filter(g => g !== null);
    }";

    // Each page's first words.
    private const string PageStarts = @"() => [...document.querySelector('[data-testid=book-draft-preview]').contentDocument.querySelectorAll('.page')]
        .map(p => p.textContent.replace(/\s+/g, ' ').trim().slice(0, 40)).join(' | ')";

    // Waits until something is true of the preview's page (`d`), read through the book page as the app itself reads it. Not with a FrameLocator:
    // Playwright's Firefox now and then misses the page put in the frame (the log has its "load" and no new page), and the next look into the
    // frame then never ends, whatever its time limit. It came on busy machines, when themes follow each other quickly (main's runs 52748783336 and 52887180730).
    private static async Task PreviewAsync(IPage page, string isTrue)
    {
        try
        {
            await page.WaitForFunctionAsync($"() => {{ const d = document.querySelector('[data-testid=book-draft-preview]')?.contentDocument; return !!d && !!({isTrue}); }}",
                null, new() { Timeout = 15_000, PollingInterval = 100 });
        }
        catch (TimeoutException)
        {
            var has = await page.EvaluateAsync<string>("() => { const d = document.querySelector('[data-testid=book-draft-preview]')?.contentDocument; return `${d?.body?.className}: ${d?.body?.textContent.replace(/\\s+/g, ' ').trim().slice(0, 300)}`; }");
            throw new TimeoutException($"The preview never came to: {isTrue}. It has {has}");
        }
    }

    private static string OnePageSays(string words) => $"[...d.querySelectorAll('.page')].filter(p => p.textContent.replace(/\\s+/g, ' ').includes('{words}')).length === 1";

    [Theory]
    [InlineData("chromium")]
    [InlineData("webkit")]
    [InlineData("firefox")]
    public async Task ThePreview_Draws_Updates_ChangesTheme_AndSaysPagesRunOn_InEveryEngine(string engine)
    {
        // Reading a page, opening one and closing a browser window have no time limit in Playwright. On Windows one of them never answered
        // (twice, 2026-12-24), and the whole run was stopped 10 minutes later without a word on where. So the test stops itself and says it.
        var at = "starting the browser";
        var run = DrawAsync(engine, step => at = step);
        try
        {
            await run.WaitAsync(TimeSpan.FromMinutes(4));
        }
        catch (TimeoutException) when (!run.IsCompleted)
        {
            throw new TimeoutException($"{engine} stopped answering while {at}.\nThe app's output:\n{_app.ServerOutput}");
        }
    }

    private async Task DrawAsync(string engine, Action<string> step)
    {
        if (await _app.EngineAsync(engine) is not { } browser) return;
        const string password = "Correct-Horse-1";
        var dmId = "bde-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        var errors = new List<string>();
        async Task<IPage> SignInAsync(IBrowserContext context)
        {
            var page = await context.NewPageAsync();
            page.PageError += (_, e) => errors.Add(e);
            // WebKit says it blocked a script in the preview frame when the test reads the frame while it is still loading: that is the test
            // driver's own script (with a pause before the first read, six runs out of six were clean, and the app draws in that pause). The
            // frame runs no script by design; nothing of the app's tries to. (WebKit on macOS names the frame about:srcdoc, on Linux about:blank.)
            page.Console += (_, m) =>
            {
                if (m.Type == "error" && !(engine == "webkit" && (m.Text.StartsWith("Blocked script execution in 'about:srcdoc'", StringComparison.Ordinal)
                    || m.Text.StartsWith("Blocked script execution in 'about:blank'", StringComparison.Ordinal))))
                    errors.Add(m.Text);
            };
            await E2EHelpers.LoginAsync(page, "dm_" + dmId, password);
            return page;
        }

        async Task OpenAsync(IPage page, string campaign)
        {
            await E2EHelpers.OpenBookAsync(page, campaign, "party");
            // From the book on: Firefox logs a connection the sign-in's own reload cut short, which is the helpers', not the book's.
            errors.Clear();
            await Assertions.Expect(page.GetByTestId("book-page")).ToBeVisibleAsync();
        }

        static string Story(int lines) => string.Join("\n\n", Enumerable.Range(0, lines).Select(i => $"Line {i} of the keeper's long story, which goes on past one page and then another."));

        // A chapter that fits in one page: its two columns end level, as the PDF's do, in every engine. The long book below has full pages too.
        step("signing in and creating the campaign");
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await SignInAsync(context);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await _app.SeedActorsAsync([
            new Codex.Web.TestSeedActor { Id = "bde-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Biography = "Keeps the lighthouse.", Visibility = Codex.Runtime.ActorVisibility.Known },
            new Codex.Web.TestSeedActor { Id = "bde-short-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Short", Biography = Story(30), Visibility = Codex.Runtime.ActorVisibility.Known }]);
        step("opening the book");
        await OpenAsync(dm, campaignId);
        await PreviewAsync(dm, "d.querySelector('.page h1')?.textContent.trim() === 'Saltmere Chronicle'");
        await PreviewAsync(dm, OnePageSays("Keeps the lighthouse."));
        await Assertions.Expect(dm.GetByTestId("book-draft-run-on")).ToBeHiddenAsync();
        step("reading the first pages");
        var gaps = await dm.EvaluateAsync<int[]>(FirstColumnGaps);
        Assert.True(gaps.Length == 1 && gaps[0] is >= 0 and < 60, "columns end short or uneven by: " + string.Join(", ", gaps));

        // The campaign grows past its pages, and the book is opened in a fresh browser (nothing of the theme's faces loaded yet). The long
        // story runs past its page: the preview measures that in this engine and says so.
        string[] names = ["Ash Morrow", "Brother Oswin", "Captain Ilse Varn", "Mistress Ondine", "Old Tam", "Pell the Ferryman", "The Widow Crane"];
        await _app.SeedActorsAsync(names.Select((name, i) => new Codex.Web.TestSeedActor
        {
            Id = $"bde-{i}-" + Guid.NewGuid(), CampaignId = campaignId, Name = name, Visibility = Codex.Runtime.ActorVisibility.Known,
            Biography = string.Join("\n\n", Enumerable.Range(0, 3 + i % 4).Select(k => $"{name} paragraph {k}: keeps watch over the harbour lights, trades rumours for salt fish, and remembers every storm since the bell tower fell into the sea. Nobody asks twice."))
        }));
        await _app.SeedActorsAsync([
            new Codex.Web.TestSeedActor { Id = "bde-long-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Long", Biography = Story(130), Visibility = Codex.Runtime.ActorVisibility.Known }]);
        step("closing the first window");
        await context.CloseAsync();
        step("signing in again");
        await using var fresh = await browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        // Firefox now and then drops the page put in a new frame, and says "load" for the empty one the frame started with. Here every engine does.
        await fresh.AddInitScriptAsync(@"const shell = Object.getOwnPropertyDescriptor(HTMLIFrameElement.prototype, 'srcdoc'), seen = new WeakSet();
            Object.defineProperty(HTMLIFrameElement.prototype, 'srcdoc', { ...shell, set(value) {
                if (seen.has(this)) return shell.set.call(this, value);
                seen.add(this);
                setTimeout(() => this.dispatchEvent(new Event('load')));
            } });");
        dm = await SignInAsync(fresh);
        step("opening the long book");
        await OpenAsync(dm, campaignId);
        await PreviewAsync(dm, OnePageSays("Line 129 of"));
        await Assertions.Expect(dm.GetByTestId("book-draft-run-on")).ToBeVisibleAsync();
        step("reading the long book's pages");
        gaps = await dm.EvaluateAsync<int[]>(FirstColumnGaps);
        Assert.True(gaps.Length >= 2 && gaps.All(g => g is >= 0 and < 60), "columns end short or uneven by: " + string.Join(", ", gaps));

        // The first drawing is measured in the theme's own faces: drawn again, nothing moves (Safari's engine measured the first in fallback
        // faces, and broke pages early).
        var first = await dm.EvaluateAsync<string>(PageStarts);
        step("changing the theme");
        await dm.GetByTestId("book-draft-theme").SelectOptionAsync("plain");
        await PreviewAsync(dm, "d.body?.matches('.theme-plain')");
        // Back to the theme the book started in.
        await dm.GetByTestId("book-draft-theme").SelectOptionAsync(Codex.Core.Book.BookDraftThemes.Default.Id);
        await PreviewAsync(dm, $"d.body?.matches('.theme-{Codex.Core.Book.BookDraftThemes.Default.Id}')");
        var again = "";
        for (var tries = 0; tries < 50 && (again = await dm.EvaluateAsync<string>(PageStarts)) != first; tries++) await dm.WaitForTimeoutAsync(100);
        Assert.Equal(first, again);
        // Themes picked in quick succession leave one editor (an opening began while the last was still drawing; Firefox kept both). The last one is
        // none of the others, here and below: seen, it says that every opening is over, and nothing is typed into an editor about to be replaced.
        foreach (var theme in new[] { "ashen-vellum", Codex.Core.Book.BookDraftThemes.Default.Id, "ashen-vellum", "plain" }) await dm.GetByTestId("book-draft-theme").SelectOptionAsync(theme);
        await PreviewAsync(dm, "d.body?.matches('.theme-plain')");
        // From here on the pictures are slow, so the pages are drawn long after the editor is there: what is typed meanwhile is saved all the same.
        step("changing the theme with slow pictures");
        await dm.RouteAsync("**/draft/*/art", async route => { await Task.Delay(4000); await route.ContinueAsync(); });
        // Two themes picked before the page could turn the list off: the last one counts (it was dropped, and the book kept the first).
        step("picking two themes at once");
        await dm.GetByTestId("book-draft-theme").EvaluateAsync("el => { for (const theme of ['" + Codex.Core.Book.BookDraftThemes.Default.Id + "', 'ashen-vellum']) { el.value = theme; el.dispatchEvent(new Event('change', { bubbles: true })); } }");
        step("waiting a moment");
        await dm.WaitForTimeoutAsync(1500);
        step("looking for the last theme with slow pictures");
        await PreviewAsync(dm, "d.body?.matches('.theme-ashen-vellum')");
        step("counting the editors");
        await Assertions.Expect(dm.Locator(".cm-content")).ToHaveCountAsync(1);

        step("typing in a chapter");
        await E2EHelpers.OpenChapterAsync(dm, "cast", "Ash Morrow");
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\nPUBLIC_GM_LINE\n");
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast] .book-draft-badge-edited")).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        await PreviewAsync(dm, OnePageSays("PUBLIC_GM_LINE"));
        step("drawing the book once more");
        await dm.UnrouteAllAsync(new() { Behavior = UnrouteBehavior.IgnoreErrors });

        await dm.GetByTestId("book-draft-theme").SelectOptionAsync("plain");
        await PreviewAsync(dm, "d.body?.matches('.theme-plain')");
        await PreviewAsync(dm, OnePageSays("PUBLIC_GM_LINE"));

        step("closing the window");
        Assert.True(errors.Count == 0, string.Join("\n----\n", errors));
    }
}
