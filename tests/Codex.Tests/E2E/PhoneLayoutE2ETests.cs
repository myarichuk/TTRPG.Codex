using Codex.Runtime;
using Codex.Web;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// The app on a phone-sized screen: no page scrolls sideways, the header folds language, theme and sign-out
/// into one menu, campaign sections sit in a tab bar at the bottom, and details that sit beside a list on a wide
/// screen (a Library entry, the journal editor, the combat command panel) open as sheets in view.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class PhoneLayoutE2ETests : IClassFixture<AppFixture>
{
    private const int PhoneWidth = 375;
    private const int PhoneHeight = 812;

    private readonly AppFixture _app;

    public PhoneLayoutE2ETests(AppFixture app) => _app = app;

    private static Task<int> OverflowAsync(IPage page) =>
        page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");

    private async Task<(IBrowserContext Context, IPage Page, string CampaignId)> SignInAsDmAsync(string campaignName)
    {
        const string password = "Correct-Horse-1";
        var userId = "phone-dm-" + Guid.NewGuid();
        var username = "dm_" + userId;
        await _app.SeedUserAsync(userId, username, password, "Player");

        var context = await _app.Browser.NewContextAsync(new()
        {
            BaseURL = _app.BaseUrl,
            ViewportSize = new ViewportSize { Width = PhoneWidth, Height = PhoneHeight },
        });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, username, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, campaignName, "srd5e");
        return (context, page, campaignId);
    }

    /// <summary>The element is on screen, and what is drawn at its centre is the element itself (no tab bar or later row over it).</summary>
    private static async Task AssertOnTopInViewAsync(ILocator locator, string what)
    {
        await SettleAsync(locator);
        var box = await locator.BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.True(box!.Y >= 0 && box.Y < PhoneHeight, $"{what} starts off screen at y={box.Y}");
        Assert.True(await locator.EvaluateAsync<bool>(
            "el => { const r = el.getBoundingClientRect(); const hit = document.elementFromPoint(r.left + r.width / 2, Math.min(r.top + 20, innerHeight - 1)); return el.contains(hit); }"),
            $"{what} is covered by something else");
    }

    /// <summary>Sheets slide in; measure them where they come to rest.</summary>
    /// <remarks>
    /// Only the animations that can move the element count: its own, its descendants' and its ancestors' (a sheet slides in on the
    /// element that holds the one measured). Waiting on every animation in the document hung the whole test run on CI for ten
    /// minutes at a time: under Chromium 153 the colour transitions of the tab bar's closed "More" menu items read as finished
    /// but their finished promise never resolves, and they have nothing to do with the element measured. Playwright's evaluate has
    /// no timeout of its own, so the wait is also bounded, and an animation that is still going names itself instead of hanging.
    /// </remarks>
    private static async Task SettleAsync(ILocator locator)
    {
        var unfinished = await locator.EvaluateAsync<string?>("""
            el => {
              const related = document.getAnimations().filter(a => {
                const t = a.effect && a.effect.target;
                return t && a.effect.getComputedTiming().endTime !== Infinity && (el.contains(t) || t.contains(el));
              });
              const describe = () => JSON.stringify(related.map(a => ({
                name: a.animationName ?? a.transitionProperty ?? a.id, state: a.playState, on: (a.effect.target.className ?? '') + '' })));
              return Promise.race([
                Promise.all(related.map(a => a.finished.catch(() => {}))).then(() => null),
                new Promise(done => setTimeout(() => done(describe()), 5000))]);
            }
            """);
        Assert.True(unfinished is null, "An animation on the element was still going 5 s after it appeared: " + unfinished);
    }

    [Fact]
    public async Task MainPages_OnAPhone_DoNotScrollSideways_AndTheHeaderMenuHoldsTheRest()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Phone Test");
        await using var _ = context;

        foreach (var section in new[] { "", "table", "sessions", "journal", "cast", "world", "wiki", "library", "settings" })
        {
            await E2EHelpers.GoToSectionAsync(page, campaignId, section);
            Assert.True(await OverflowAsync(page) <= 0, $"/campaigns/…/{section} scrolls sideways on a phone");
        }

        foreach (var url in new[] { "/", "/library", "/about" })
        {
            await E2EHelpers.GotoInteractiveAsync(page, url);
            Assert.True(await OverflowAsync(page) <= 0, $"{url} scrolls sideways on a phone");
        }

        // The wide-screen controls are hidden; the menu shows the languages and sign-out.
        var signOut = page.GetByRole(AriaRole.Button, new() { Name = "Sign out" });
        await Assertions.Expect(signOut).ToBeHiddenAsync();
        await page.GetByLabel("Menu").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Русский" })).ToBeVisibleAsync();
        await Assertions.Expect(signOut).ToBeVisibleAsync();

        // A tap elsewhere (well below the open panel) closes it again.
        await page.Mouse.ClickAsync(20, 700);
        await Assertions.Expect(signOut).ToBeHiddenAsync();
    }

    /// <summary>A region with its map button, kind and delete, in the languages whose words are longer than English ones.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    [InlineData("he")]
    public async Task PlacesWithARegion_AndTheBook_OnAPhone_DoNotScrollSideways(string language)
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Phone Places");
        await using var _ = context;
        await page.GotoAsync($"/set-culture?culture={language}&returnUrl=/campaigns/{campaignId}/world");
        await E2EHelpers.WaitForInteractiveAsync(page);
        await page.GetByTestId("new-region-name").FillAsync("Greyharbour");
        await page.GetByTestId("new-region-add").ClickAsync();
        await Assertions.Expect(page.GetByTestId("region-kind-select")).ToBeVisibleAsync();
        Assert.True(await OverflowAsync(page) <= 0, $"Places with a region scrolls sideways on a phone in {language}");

        await E2EHelpers.OpenBookAsync(page, campaignId, "party");
        await Assertions.Expect(page.GetByTestId("book-page")).ToBeVisibleAsync();
        Assert.True(await OverflowAsync(page) <= 0, $"The Book page scrolls sideways on a phone in {language}");
    }

    [Fact]
    public async Task CampaignSections_OnAPhone_AreATabBar_AndDetailsOpenAsSheets()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Phone Sheets");
        await using var _ = context;

        // The section rail is a tab bar at the bottom; More lists the rest and closes once one is picked.
        await E2EHelpers.GoToSectionAsync(page, campaignId, "");
        await Assertions.Expect(page.GetByTestId("section-table")).ToBeHiddenAsync();
        // The DM's bar holds what the DM runs the table with (U7); a player's holds their journal and the places instead.
        await Assertions.Expect(page.GetByTestId("tabbar-cast")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("tabbar-wiki")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("tabbar-journal")).ToHaveCountAsync(0);
        await page.GetByTestId("tabbar-sessions").ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/sessions$"));
        await page.GetByTestId("tabbar-more").ClickAsync();
        var libraryInMenu = page.Locator(".tabbar-more .popover-panel a", new() { HasText = "Library" });
        await libraryInMenu.ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/library$"));
        await Assertions.Expect(libraryInMenu).ToBeHiddenAsync();

        // A Library entry opens over the list, not 18,000px below it; Back returns to the same place in the list.
        await page.GetByTestId("library-type-monster").ClickAsync();
        await Assertions.Expect(page.GetByTestId("library-item").Nth(40)).ToBeAttachedAsync();
        await page.WaitForFunctionAsync("() => document.documentElement.scrollHeight > 4000");
        await page.EvaluateAsync("() => window.scrollTo({ top: 2000, behavior: 'instant' })");
        var listScroll = await page.EvaluateAsync<double>("() => window.scrollY");
        var inView = await page.EvaluateAsync<int>(
            "() => [...document.querySelectorAll('[data-testid=library-item]')].findIndex(a => { const r = a.getBoundingClientRect(); return r.top > 120 && r.bottom < innerHeight - 120; })");
        Assert.True(inView >= 0, "no Library row is on screen after scrolling: " + await page.EvaluateAsync<string>(
            "() => JSON.stringify({ y: scrollY, h: document.documentElement.scrollHeight, n: document.querySelectorAll('[data-testid=library-item]').length, r: [...document.querySelectorAll('[data-testid=library-item]')].slice(0, 60).map(a => Math.round(a.getBoundingClientRect().top)).join(',') })"));
        var item = page.GetByTestId("library-item").Nth(inView);
        var itemName = (await item.TextContentAsync())!.Trim();
        await item.ClickAsync();
        var detail = page.GetByTestId("library-detail");
        await Assertions.Expect(detail).ToContainTextAsync(itemName);
        await AssertOnTopInViewAsync(detail, "The Library entry");
        Assert.True(await OverflowAsync(page) <= 0, "a monster's stat block scrolls the page sideways");
        await page.GetByRole(AriaRole.Link, new() { Name = "Close detail" }).First.ClickAsync();
        await Assertions.Expect(detail).ToBeHiddenAsync();
        // Bootstrap scrolls smoothly; give a scroll that should not happen time to show.
        await page.WaitForTimeoutAsync(800);
        var backScroll = await page.EvaluateAsync<double>("() => window.scrollY");
        Assert.True(Math.Abs(backScroll - listScroll) < 50, $"closing the entry moved the list from {listScroll} to {backScroll}");

        // The journal editor opens in view, with Back to cancel it.
        await page.GetByTestId("tabbar-more").ClickAsync();
        await page.Locator(".tabbar-more .popover-panel a", new() { HasText = "My journal" }).ClickAsync();
        await page.GetByTestId("journal-new").ClickAsync();
        await AssertOnTopInViewAsync(page.GetByTestId("journal-title"), "The journal editor");
        await page.Locator(".sheet-bar button").ClickAsync();
        await Assertions.Expect(page.GetByTestId("journal-title")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task CommandPanel_OnAPhone_IsASheetAboveTheTabBar_WithQuickAmounts()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Phone Table");
        await using var _ = context;

        var goblinId = "phone-goblin-" + Guid.NewGuid();
        var orcId = "phone-orc-" + Guid.NewGuid();
        await _app.SeedActorsAsync(new[]
        {
            new TestSeedActor { Id = goblinId, CampaignId = campaignId, Name = "Goblin", Kind = ActorKind.Monster, Visibility = ActorVisibility.Known, Hp = 20, HpMax = 20 },
            new TestSeedActor { Id = orcId, CampaignId = campaignId, Name = "Orc", Kind = ActorKind.Monster, Visibility = ActorVisibility.Known, Hp = 15, HpMax = 15 }
        });

        await E2EHelpers.GoToSectionAsync(page, campaignId, "table");
        await page.GetByTestId("start-table").ClickAsync();
        await page.GetByTestId("initiative-header").WaitForAsync();
        await SetInitiativeAsync(page, "Goblin", 15);
        await SetInitiativeAsync(page, "Orc", 10);

        // The first row's panel would be painted over by the second row if it stayed in the row's layer.
        var goblinRow = page.Locator($"[data-testid='participant-row'][data-actor-id='{goblinId}']");
        await goblinRow.GetByTestId("select-participant").ClickAsync();
        var panel = page.GetByTestId("command-panel");
        await Assertions.Expect(panel).ToBeVisibleAsync();
        await SettleAsync(panel);
        var box = await panel.BoundingBoxAsync();
        var bar = await page.Locator(".ws-tabbar").BoundingBoxAsync();
        Assert.True(box!.Y + box.Height <= bar!.Y + 1, "the command sheet runs under the tab bar");
        await AssertOnTopInViewAsync(panel, "The command sheet");
        // The notes drawer's tab hangs at the same edge: away while the sheet is open, so it covers none of its buttons.
        await Assertions.Expect(page.GetByTestId("notes-toggle")).ToBeHiddenAsync();

        // +5 twice is 10 damage, without the number keyboard.
        await panel.GetByTestId("quick-amount-5").ClickAsync();
        await panel.GetByTestId("quick-amount-5").ClickAsync();
        await Assertions.Expect(panel.GetByTestId("damage-input")).ToHaveValueAsync("10");
        await panel.GetByTestId("damage-btn").ClickAsync();
        await Assertions.Expect(goblinRow.GetByTestId("hp-badge")).ToHaveTextAsync("10/20 HP");

        // The sheet's own close button deselects.
        await panel.GetByRole(AriaRole.Button, new() { Name = "Deselect Goblin" }).ClickAsync();
        await Assertions.Expect(panel).ToBeHiddenAsync();

        // The notes drawer covers the tab bar rather than losing its bottom edge under it.
        await page.GetByTestId("notes-toggle").ClickAsync();
        await Assertions.Expect(page.GetByTestId("quick-note")).ToBeVisibleAsync();
        await SettleAsync(page.GetByTestId("notes-dock"));
        Assert.True(await page.EvaluateAsync<bool>("() => !!document.elementFromPoint(innerWidth / 2, innerHeight - 10)?.closest('.notes-drawer')"),
            "the tab bar is drawn over the open notes drawer");
    }

    [Fact]
    public async Task APlayersOwnCard_OnAPhone_ComesBeforeTheOrder_AndARowShowsHitPointsOnce()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Phone Player");
        await using var _ = context;

        const string password = "Correct-Horse-2";
        var playerId = "phone-player-" + Guid.NewGuid();
        await _app.SeedUserAsync(playerId, "p_" + playerId, password, "Player");
        await using var playerContext = await _app.Browser.NewContextAsync(new()
        {
            BaseURL = _app.BaseUrl,
            ViewportSize = new ViewportSize { Width = PhoneWidth, Height = PhoneHeight },
        });
        var player = await playerContext.NewPageAsync();
        await E2EHelpers.LoginAsync(player, "p_" + playerId, password);
        await E2EHelpers.JoinAsync(player, await E2EHelpers.ReadInviteLinkAsync(page, campaignId));

        var ariaId = "phone-aria-" + Guid.NewGuid();
        var orcId = "phone-orc-" + Guid.NewGuid();
        await _app.SeedActorsAsync(new[]
        {
            new TestSeedActor { Id = ariaId, CampaignId = campaignId, Name = "Aria", Kind = ActorKind.PlayerCharacter, OwnerUserId = playerId, Visibility = ActorVisibility.Known, Hp = 8, HpMax = 12 },
            new TestSeedActor { Id = orcId, CampaignId = campaignId, Name = "Orc", Kind = ActorKind.Monster, Visibility = ActorVisibility.Known, Hp = 15, HpMax = 15 }
        });

        await E2EHelpers.GoToSectionAsync(page, campaignId, "table");
        await page.GetByTestId("start-table").ClickAsync();
        await page.GetByTestId("initiative-header").WaitForAsync();
        await SetInitiativeAsync(page, "Orc", 15);
        await SetInitiativeAsync(page, "Aria", 10);

        await E2EHelpers.GoToSectionAsync(player, campaignId, "table");
        var row = player.Locator($"[data-testid='participant-row'][data-actor-id='{ariaId}']");
        await Assertions.Expect(row).ToBeVisibleAsync();
        // One card, above the order and on the first screen. The orc is in the order, whose row says all its card would, so it has no card besides.
        var own = player.GetByTestId("own-cards").GetByTestId("table-card");
        await Assertions.Expect(own).ToHaveCountAsync(1);
        await Assertions.Expect(own).ToHaveAttributeAsync("data-actor-id", ariaId);
        await Assertions.Expect(player.Locator($"[data-testid='table-card'][data-actor-id='{ariaId}']")).ToHaveCountAsync(1);
        await Assertions.Expect(player.Locator($"[data-testid='participant-row'][data-actor-id='{orcId}']")).ToBeVisibleAsync();
        await Assertions.Expect(player.Locator($"[data-testid='table-card'][data-actor-id='{orcId}']")).ToHaveCountAsync(0);
        await AssertOnTopInViewAsync(own, "The player's own card");
        await SettleAsync(player.GetByTestId("initiative-panel"));
        var ownBox = await own.BoundingBoxAsync();
        var orderBox = await player.GetByTestId("initiative-panel").BoundingBoxAsync();
        Assert.True(ownBox!.Y + ownBox.Height <= orderBox!.Y, "the player's own card is not above the order");

        // Notes is the tab bar's last button: inside the bar, beside More, over nothing on the page.
        var notes = (await player.GetByTestId("notes-toggle").BoundingBoxAsync())!;
        var tabs = (await player.Locator(".ws-tabbar").BoundingBoxAsync())!;
        var more = (await player.GetByTestId("tabbar-more").BoundingBoxAsync())!;
        Assert.True(notes.Y >= tabs.Y - 1, $"the Notes tab starts at {notes.Y}, above the tab bar at {tabs.Y}");
        Assert.True(notes.X >= more.X + more.Width - 1, "the Notes tab lies over More");
        Assert.True(notes.X + notes.Width <= PhoneWidth + 1, "the Notes tab runs off the screen");

        // The numbers are on the badge; the bar has none of its own.
        await Assertions.Expect(row.GetByTestId("hp-badge")).ToHaveTextAsync("8/12 HP");
        await Assertions.Expect(row.GetByRole(AriaRole.Progressbar)).ToHaveTextAsync("");

        // The GM's page opens on the order they run.
        await Assertions.Expect(page.GetByTestId("own-cards")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("table-cards").GetByTestId("table-card")).ToHaveCountAsync(2);
    }

    [Fact]
    public async Task ACharacterSheet_OnAPhone_OpensOnVitals_AndAWideOneShowsThemBesideTheTabs()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Phone Vitals");
        await using var _ = context;
        var actorId = "phone-sheet-" + Guid.NewGuid();
        await _app.SeedActorsAsync(new[] { new TestSeedActor { Id = actorId, CampaignId = campaignId, Name = "Mira", Kind = ActorKind.PlayerCharacter, Visibility = ActorVisibility.Known, Hp = 12, HpMax = 20 } });

        await E2EHelpers.GotoInteractiveAsync(page, $"/campaigns/{campaignId}/actors/{actorId}");
        var (vitals, attributes) = (page.GetByTestId("tab-vitals"), page.GetByTestId("tab-attributes"));
        var (side, name) = (page.GetByTestId("sheet-side"), page.GetByTestId("sheet-name"));
        await Assertions.Expect(side).ToBeVisibleAsync();
        await Assertions.Expect(name).ToBeHiddenAsync();
        await Assertions.Expect(vitals).ToHaveAttributeAsync("aria-current", "page");
        await Assertions.Expect(page.Locator(".sheet-tab[aria-current=page]")).ToHaveCountAsync(1);
        Assert.True(await OverflowAsync(page) <= 0, "the sheet scrolls sideways on a phone");

        await attributes.ClickAsync();
        await Assertions.Expect(name).ToBeVisibleAsync();
        await Assertions.Expect(side).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".sheet-tab[aria-current=page]")).ToHaveCountAsync(1);
        await vitals.ClickAsync();
        await Assertions.Expect(side).ToBeVisibleAsync();

        // Turned to a wide window, the column stands beside the tabs again and its tab is gone.
        await page.SetViewportSizeAsync(1440, 900);
        await Assertions.Expect(vitals).ToBeHiddenAsync();
        await Assertions.Expect(side).ToBeVisibleAsync();
        await Assertions.Expect(name).ToBeVisibleAsync();
        await Assertions.Expect(attributes).ToHaveAttributeAsync("aria-current", "page");
    }

    /// <summary>The result of a roll shows where the button was tapped: under it on a table card, above the tab bar on a sheet, never only in the log further down the page.</summary>
    [Fact]
    public async Task ARoll_OnAPhone_ShowsItsResultWhereItWasTapped()
    {
        var (context, page, campaignId) = await SignInAsDmAsync("Phone Rolls");
        await using var _ = context;
        var actorId = "phone-roller-" + Guid.NewGuid();
        await _app.SeedActorsAsync(new[] { new TestSeedActor { Id = actorId, CampaignId = campaignId, Name = "Mira", Kind = ActorKind.PlayerCharacter, Visibility = ActorVisibility.Known, Hp = 12, HpMax = 20 } });

        await E2EHelpers.GoToSectionAsync(page, campaignId, "table");
        await page.GetByTestId("start-table").ClickAsync();
        await page.Locator("#monster-search").FillAsync("Ogre");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add Ogre to the encounter", Exact = true }).ClickAsync();
        await SetInitiativeAsync(page, "Ogre", 15);
        var card = page.GetByTestId("table-card").Filter(new() { HasText = "Ogre" });
        // It is the Ogre's turn, so the GM's card for it is open already.
        var row = card.Locator(".ref-row", new() { Has = page.GetByTestId("ref-rolls") }).First;
        await row.GetByRole(AriaRole.Button).First.ClickAsync();
        var beside = row.GetByTestId("roll-beside");
        await Assertions.Expect(beside.Locator(".dice-total")).ToBeVisibleAsync();
        await AssertOnTopInViewAsync(beside, "The roll's result");
        // The next roll takes its place, and folding the card forgets it.
        await row.GetByRole(AriaRole.Button).Nth(1).ClickAsync();
        await Assertions.Expect(page.GetByTestId("roll-log-entry")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("roll-beside")).ToHaveCountAsync(1);
        await card.GetByTestId("table-card-toggle").ClickAsync();
        await card.GetByTestId("table-card-toggle").ClickAsync();
        await Assertions.Expect(row).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("roll-beside")).ToHaveCountAsync(0);

        await E2EHelpers.GotoInteractiveAsync(page, $"/campaigns/{campaignId}/actors/{actorId}");
        await page.GetByTestId("tab-attributes").ClickAsync();
        await page.GetByTestId("roll-save-wis").ClickAsync();
        var last = page.GetByTestId("plate-roll");
        await AssertOnTopInViewAsync(last, "The sheet's last roll");
        var strip = (await last.BoundingBoxAsync())!;
        var bar = (await page.Locator(".ws-tabbar").BoundingBoxAsync())!;
        Assert.True(strip.Y + strip.Height <= bar.Y + 1, "the last roll runs under the tab bar");
        await page.GetByTestId("plate-roll-close").ClickAsync();
        await Assertions.Expect(last).ToHaveCountAsync(0);
    }

    private static async Task SetInitiativeAsync(IPage dm, string actorName, int roll)
    {
        // Outside an encounter the order is a bar; the GM opens it to add the first creature.
        if (!await dm.GetByTestId("add-to-initiative-select").IsVisibleAsync()) await dm.GetByTestId("start-encounter").ClickAsync();
        var select = dm.GetByTestId("add-to-initiative-select");
        var setBtn = dm.GetByTestId("set-initiative-btn");
        await select.Locator("option", new() { HasText = actorName })
            .WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 20_000 });

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await select.SelectOptionAsync(new SelectOptionValue { Label = actorName });
            try
            {
                await Assertions.Expect(setBtn).ToBeEnabledAsync(new() { Timeout = 3_000 });
                break;
            }
            catch (PlaywrightException) when (attempt < 5)
            {
                await select.SelectOptionAsync(new SelectOptionValue { Label = "Choose someone…" });
            }
        }

        await dm.GetByTestId("manual-initiative-input").FillAsync(roll.ToString());
        await setBtn.ClickAsync();
        await Assertions.Expect(dm.Locator("[data-testid='participant-row']", new() { HasText = actorName })).ToBeVisibleAsync();
    }
}
