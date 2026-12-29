using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>Steps every end-to-end scenario repeats: sign in, create a campaign, join by invite.</summary>
public static class E2EHelpers
{
    public static async Task LoginAsync(IPage page, string username, string password)
    {
        await page.GotoAsync("/login");
        await WaitForSplashGoneAsync(page);
        await page.Locator("#username").FillAsync(username);
        await page.Locator("#password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await page.WaitForAddressAsync(url => !url.Contains("/login"));
    }

    /// <summary>Waits until the loading splash is gone. It covers the page until Blazor has started (or 8 s after the page's load),
    /// then fades for 0.3 s, and takes every click meanwhile. On a loaded CI runner that has taken longer than a click's 30 s, so
    /// Sign in was never pressed.</summary>
    public static Task WaitForSplashGoneAsync(IPage page) =>
        page.Locator("#boot-splash").WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 60_000 });

    /// <summary>Hovers <paramref name="target"/> once it has stopped moving. A page still filling in (a wiki page's notes, say) can
    /// shift its text just after the pointer arrives; the pointer is then off the link before a preview's delay is up, and the card
    /// rightly never opens. Its box must read the same twice, a quarter second apart, before the hover.</summary>
    public static async Task HoverWhenStillAsync(ILocator target, LocatorHoverOptions? options = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        var last = await target.BoundingBoxAsync();
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(250);
            var now = await target.BoundingBoxAsync();
            if (now != null && last != null && now.X == last.X && now.Y == last.Y && now.Width == last.Width && now.Height == last.Height)
                break;
            last = now;
        }

        await target.HoverAsync(options);
    }

    /// <summary>Opens the book editor's More menu and waits for <paramref name="item"/> in it. The menu opens on the server; a
    /// click that lands while the page is redrawn (straight after a language switch, say) is lost, so one more click is made
    /// if the menu has still not said it is open after a while. Not for closing the menu: that is a plain click.</summary>
    public static async Task OpenBookMenuAsync(IPage page, string item)
    {
        var more = page.GetByTestId("book-draft-more");
        await more.ClickAsync();
        try
        {
            await Assertions.Expect(more).ToHaveAttributeAsync("aria-expanded", "true", new() { Timeout = 10_000 });
        }
        catch (PlaywrightException)
        {
            if (await more.GetAttributeAsync("aria-expanded") != "true")
                await more.ClickAsync();
        }

        await Assertions.Expect(page.GetByTestId(item)).ToBeVisibleAsync(new() { Timeout = 30_000 });
    }

    /// <summary>Waits until the page's address is the one wanted, and the page has loaded. Use this, not Playwright's WaitForURLAsync: that one looks at
    /// the address and only then starts to listen for a change, so a change in between is missed and it waits its 30 seconds out on the right page
    /// (seen in CI; about 1 wait in 55 when the change comes at the worst moment).</summary>
    public static async Task WaitForAddressAsync(this IPage page, Func<string, bool> wanted)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!wanted(page.Url))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"The page is still at {page.Url}.");
            await Task.Delay(50);
        }

        await page.WaitForLoadStateAsync();
    }

    /// <summary>Opens a chapter in the book's editor and waits until the editor shows it. The server answers the click first, and what is typed
    /// before that lands in the chapter that was open.</summary>
    /// <param name="words">Words only that chapter has.</param>
    public static async Task OpenChapterAsync(IPage page, string section, string words)
    {
        await page.Locator($"[data-testid=book-draft-chapter][data-section={section}]").ClickAsync();
        await Assertions.Expect(page.Locator(".cm-content")).ToContainTextAsync(words, new() { Timeout = 30_000 });
    }

    /// <summary>Picks a file as SetInputFilesAsync does, once Blazor listens to the input. It starts to only after the input is on the page, and a file picked
    /// before that is never uploaded.</summary>
    public static async Task PickFileAsync(this ILocator input, FilePayload file)
    {
        await input.EvaluateAsync("async e => { while (e._blazorInputFileNextFileId === undefined) await new Promise(r => setTimeout(r, 20)); }");
        await input.SetInputFilesAsync(file);
    }

    /// <summary>Clicks something in the book's pages. Use this, not ClickAsync, there: when the pages move under a click (they follow the cursor),
    /// Playwright tries again after a wait it runs inside the frame, and that frame runs no scripts, so from the second retry on the wait never ends.
    /// Each try here is a new click, which starts without that wait.</summary>
    public static async Task ClickInPagesAsync(ILocator target, Position? at = null)
    {
        for (var tries = 10; ; tries--)
        {
            try
            {
                await target.ClickAsync(new() { Timeout = 3_000, Position = at });
                return;
            }
            catch (TimeoutException) when (tries > 1)
            {
            }
        }
    }

    /// <summary>Creates a campaign through the New campaign dialog and returns its id (from the URL).</summary>
    public static async Task<string> CreateCampaignAsync(IPage dm, string name, string? systemId = null)
    {
        await dm.GotoAsync("/");
        await WaitForInteractiveAsync(dm);
        await dm.GetByTestId("new-campaign").ClickAsync();
        await dm.GetByTestId("new-campaign-name").FillAsync(name);
        if (systemId != null)
        {
            await dm.GetByTestId("new-campaign-system").SelectOptionAsync(systemId);
        }

        await dm.GetByTestId("new-campaign-create").ClickAsync();
        await dm.WaitForAddressAsync(url => url.Contains("/campaigns/") && !url.EndsWith("/campaigns/"));
        await dm.GetByTestId("campaign-title").WaitForAsync();
        return new Uri(dm.Url).Segments[2].TrimEnd('/');
    }

    public static async Task<string> ReadInviteLinkAsync(IPage dm, string campaignId)
    {
        await dm.GotoAsync($"/campaigns/{campaignId}");
        await WaitForInteractiveAsync(dm);
        return await dm.GetByTestId("invite-link").InputValueAsync();
    }

    public static async Task GotoInteractiveAsync(IPage page, string url)
    {
        await page.GotoAsync(url);
        await WaitForInteractiveAsync(page);
    }

    public static async Task JoinAsync(IPage player, string inviteUrl)
    {
        await player.GotoAsync(inviteUrl);
        await player.GetByText("You're in!").WaitForAsync();
        await player.GetByRole(AriaRole.Link, new() { Name = "Go to campaign" }).ClickAsync();
        await player.GetByTestId("campaign-title").WaitForAsync();
        await WaitForInteractiveAsync(player);
    }

    /// <summary>Opens the campaign's Book page on an edition ("dm" or "party"; the address says "gm" for the first) and waits until the editor has its chapters.
    /// <paramref name="chapter"/> is a section id or "style" to open the editor on.</summary>
    public static async Task OpenBookAsync(IPage page, string campaignId, string edition, string? chapter = null)
    {
        await page.GotoAsync($"/campaigns/{campaignId}/book/{(edition == "dm" ? "gm" : edition)}" + (chapter == null ? string.Empty : "/" + chapter));
        await WaitForInteractiveAsync(page);
        // With no chapter in the address the book opens on its finished pages; the editor is a click away.
        if (chapter == null) await page.GetByTestId("book-edit").ClickAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(page.GetByTestId("book-draft-code")).ToBeVisibleAsync(new() { Timeout = 30_000 });
    }

    public static async Task GoToSectionAsync(IPage page, string campaignId, string section)
    {
        await page.GotoAsync($"/campaigns/{campaignId}/{section}");
        await WaitForInteractiveAsync(page);
    }

    /// <summary>A full page load prerenders statically first; input typed before the circuit takes
    /// over is lost. MainLayout renders a marker only from the interactive circuit.</summary>
    /// <summary>Fill a field and move focus on, so Blazor's change handler runs (number inputs commit on change, not on every keystroke).</summary>
    public static async Task CommitAsync(this ILocator field, string value)
    {
        await field.FillAsync(value);
        await field.PressAsync("Tab");
    }

    /// <summary>Presses the sheet's Save and waits for "Saved.", which shows once the actor is stored. The unsaved-changes
    /// count clears before that (the edits are applied to the page's copy first), so waiting for it races the write. Use on a
    /// page load's first save: a "Saved." left from an earlier one would pass at once.</summary>
    public static async Task SaveSheetAsync(IPage page)
    {
        await page.GetByTestId("sheet-save").ClickAsync();
        await ExpectStatusAsync(page, "Saved.");
    }

    /// <summary>Waits for a status toast saying <paramref name="text"/>. A sheet opens inside the campaign page (U2) and each
    /// keeps its own toast region, so the page holds two; this reads the one that says it.</summary>
    public static Task ExpectStatusAsync(IPage page, string text) =>
        Assertions.Expect(page.GetByTestId("status-message").Filter(new() { HasText = text }).First).ToContainTextAsync(text);

    /// <summary>Picks a service in the AI settings form and waits until the page shows that service's defaults. The change is
    /// handled on the server, which then replaces the name, base URL and model with the service's own (a new model's fields are
    /// always replaced); typing before that lands is overwritten, so on a loaded machine a name and URL filled straight after the
    /// pick were lost and the model never saved. <paramref name="defaultName"/> is the service's name in English.</summary>
    public static async Task PickAiServiceAsync(IPage page, string kind, string defaultName)
    {
        await page.GetByTestId("ai-kind").SelectOptionAsync(kind);
        await Assertions.Expect(page.GetByTestId("ai-name")).ToHaveValueAsync(defaultName);
    }

    public static async Task WaitForInteractiveAsync(IPage page)
    {
        await page.Locator("[data-interactive]").WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 30_000 });
        await WaitForSplashGoneAsync(page);
    }

    /// <summary>Form controls and buttons on the page that have no accessible name - the single most
    /// common screen-reader failure. Returns a description of each offender, so the assertion message
    /// says what to fix.</summary>
    public static Task<string[]> UnlabelledControlsAsync(IPage page) =>
        page.EvaluateAsync<string[]>("""
            () => {
              const offenders = [];
              const hasName = (el) => {
                if (el.getAttribute('aria-label') || el.getAttribute('aria-labelledby') || el.getAttribute('title')) return true;
                if (el.id && document.querySelector(`label[for="${CSS.escape(el.id)}"]`)) return true;
                if (el.closest('label')) return true;
                if (el.tagName === 'BUTTON' || el.tagName === 'A') {
                  if ((el.textContent || '').trim().length > 0) return true;
                  if (el.querySelector('[aria-label], img[alt]')) return true;
                }
                if (el.tagName === 'INPUT' && ['hidden', 'submit', 'button'].includes(el.type)) return true;
                return false;
              };
              document.querySelectorAll('input, select, textarea, button, a[href]').forEach(el => {
                if (el.closest('[hidden]') || el.closest('dialog:not([open])')) return;
                if (!hasName(el)) offenders.push(el.outerHTML.slice(0, 160));
              });
              return offenders;
            }
            """);
}
