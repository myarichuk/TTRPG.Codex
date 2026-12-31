using System.Text;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>The book routes over HTTP, against the real app: who may ask, what they get back, and that the PDF is a PDF.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BookRouteE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public BookRouteE2ETests(AppFixture app) => _app = app;

    [Fact]
    public async Task OnlyTheGmGetsABook_AsMarkdownOrAsAPdf_AndNothingButAnEditionIsOne()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bk-dm-" + Guid.NewGuid();
        var otherId = "bk-other-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await _app.SeedUserAsync(otherId, "other_" + otherId, password, "Player");

        await using var dmContext = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await dmContext.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");

        // The draft's files (41.24) are the draft's: with no draft there is nothing to download (the Book page makes one when it opens).
        Assert.Equal(404, (await dmContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/dm/draft/en/md")).Status);
        Assert.Equal(404, (await dmContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/dm/draft/en/pdf")).Status);

        foreach (var edition in new[] { "dm", "party" })
        {
            await E2EHelpers.OpenBookAsync(dm, campaignId, edition);
            await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=front]")).ToBeVisibleAsync(new() { Timeout = 30_000 });

            var md = await dmContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/{edition}/draft/en/md");
            Assert.Equal(200, md.Status);
            Assert.StartsWith("text/markdown", md.Headers["content-type"]);
            Assert.Equal("no-store", md.Headers["cache-control"]);
            Assert.Contains("Saltmere Chronicle", await md.TextAsync());

            var pdf = await dmContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/{edition}/draft/en/pdf");
            Assert.True(pdf.Status == 200, $"pdf status {pdf.Status}: {await pdf.TextAsync()}");
            Assert.Equal("application/pdf", pdf.Headers["content-type"]);
            Assert.Equal("no-store", pdf.Headers["cache-control"]);
            Assert.Contains("default-src 'none'", pdf.Headers["content-security-policy"]);
            Assert.Contains("attachment", pdf.Headers["content-disposition"]);
            Assert.Contains(".pdf", pdf.Headers["content-disposition"]);
            Assert.StartsWith("%PDF-", Encoding.ASCII.GetString((await pdf.BodyAsync()).AsSpan(0, 5)));
        }

        // Only "dm" and "party" are editions; an enum number must not read as a party book that was never cleaned. (The language gate, a theme
        // that refuses a language with 422 instead of printing it in the wrong fonts, is BookDraftShellTests'; a language with no draft is nothing.)
        Assert.Equal(404, (await dmContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/dm/draft/de/pdf")).Status);
        foreach (var edition in new[] { "everyone", "0", "1", "2", "-1" })
        {
            foreach (var file in new[] { "md", "pdf", "art" })
            {
                Assert.Equal(404, (await dmContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/{edition}/draft/en/{file}")).Status);
            }
        }

        // The old route's page and PDF (deleted, BOOK_EXPORT 50) are gone: the address falls through to the app's own pages, never a book.
        foreach (var gone in new[] { "dm", "party", "dm/pdf", "party/pdf" })
        {
            var old = await dmContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/{gone}");
            Assert.False(old.Headers.TryGetValue("content-type", out var type) && type.StartsWith("application/pdf", StringComparison.Ordinal), gone);
            Assert.False(old.Headers.ContainsKey("content-disposition"), gone);
            Assert.DoesNotContain("class=\"chapter", await old.TextAsync(), StringComparison.Ordinal);
        }

        // Somebody who is not this campaign's GM gets nothing, and cannot tell a campaign from no campaign.
        await using var otherContext = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var other = await otherContext.NewPageAsync();
        await E2EHelpers.LoginAsync(other, "other_" + otherId, password);
        foreach (var route in new[] { "dm/draft/en/md", "party/draft/en/md", "dm/draft/en/pdf", "party/draft/en/pdf", "dm/draft/en/art", "party/draft/en/art" })
        {
            Assert.Equal(404, (await otherContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/{route}")).Status);
        }

        Assert.Equal(404, (await otherContext.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/no-such-campaign/book-file/dm/draft/en/md")).Status);
    }

    /// <summary>The book is the GM's alone (BOOK_EXPORT 48): a Player member of the campaign gets 404 on every book route, for either edition,
    /// including their own copy of the party book, on routes the GM is served from the same drafts.</summary>
    [Fact]
    public async Task APlayerOfTheCampaign_GetsNoBook_OnAnyRoute_WhereTheGmGetsOne()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bk0-dm-" + Guid.NewGuid();
        var playerId = "bk0-pl-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await _app.SeedUserAsync(playerId, "pl_" + playerId, password, "Player");

        await using var dmContext = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await dmContext.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        var invite = await E2EHelpers.ReadInviteLinkAsync(dm, campaignId);

        await using var playerContext = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var player = await playerContext.NewPageAsync();
        await E2EHelpers.LoginAsync(player, "pl_" + playerId, password);
        await E2EHelpers.JoinAsync(player, invite);
        await _app.SeedActorsAsync([
            new Codex.Web.TestSeedActor { Id = "bk0-mira-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Mira", Kind = Codex.Runtime.ActorKind.PlayerCharacter, OwnerUserId = playerId },
            // The cast is the people the party meets (BOOK_EXPORT 51): a player's character alone makes no Cast chapter.
            new Codex.Web.TestSeedActor { Id = "bk0-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Kind = Codex.Runtime.ActorKind.NonPlayerCharacter }]);

        // Both drafts exist, so the draft routes have something to serve: the refusal below is the player's, not "no draft yet".
        foreach (var edition in new[] { "dm", "party" })
        {
            await E2EHelpers.OpenBookAsync(dm, campaignId, edition);
            await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast]")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        }

        var routes = new List<string>();
        foreach (var edition in new[] { "dm", "party" })
        {
            routes.AddRange([edition + "/draft/en/md", edition + "/draft/en/pdf", edition + "/draft/en/art"]);
        }

        // The player's own copy of the party book (45) is a GM tool too.
        routes.Add("party/draft/en/md?player=" + Uri.EscapeDataString(playerId));
        routes.Add("party/draft/en/pdf?player=" + Uri.EscapeDataString(playerId));

        foreach (var route in routes)
        {
            var url = $"{_app.BaseUrl}/campaigns/{campaignId}/book-file/{route}";
            var gm = await dmContext.APIRequest.GetAsync(url);
            Assert.True(gm.Status == 200, $"GM on {route}: {gm.Status}");
            var refused = await playerContext.APIRequest.GetAsync(url);
            Assert.True(refused.Status == 404, $"player on {route}: {refused.Status}");
            Assert.DoesNotContain("Saltmere", await refused.TextAsync());
        }

        // And no book UI: Settings has no book panel for them.
        await E2EHelpers.GoToSectionAsync(player, campaignId, "settings");
        await Assertions.Expect(player.GetByTestId("settings-name").Or(player.GetByTestId("campaign-title")).First).ToBeVisibleAsync();
        Assert.Equal(0, await player.GetByTestId("book-panel").CountAsync());
    }
}

/// <summary>The Book page: preview, a real PDF download, the cover slot, a refused print said on the page, and nothing at all for a player.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BookPanelE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public BookPanelE2ETests(AppFixture app) => _app = app;

    [Fact]
    public async Task TheGmOpensTheBookPage_PreviewsAndPrintsIt_AndAPlayerFindsNoBookAnywhere()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bp-dm-" + Guid.NewGuid();
        var playerId = "bp-pl-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await _app.SeedUserAsync(playerId, "pl_" + playerId, password, "Player");

        await using var dmContext = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl, AcceptDownloads = true });
        var dm = await dmContext.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor { Id = "bp-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Biography = "Keeps the lighthouse.", Visibility = Codex.Runtime.ActorVisibility.Known }]);

        // Settings holds one line and a link; the book has its own page, in the rail under Publish and on the overview.
        await E2EHelpers.GoToSectionAsync(dm, campaignId, "settings");
        await Assertions.Expect(dm.GetByTestId("book-settings-line")).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("section-book")).ToBeVisibleAsync();
        await dm.GetByTestId("book-settings-link").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-page")).ToBeVisibleAsync(new() { Timeout = 30_000 });

        // It opens on the finished pages alone; Edit brings the rest, and the address then names the chapter.
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".page h1").First).ToHaveTextAsync("Saltmere Chronicle", new() { Timeout = 30_000 });
        await Assertions.Expect(dm).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/book/gm$"));
        foreach (var part in new[] { "book-draft-code", "book-draft-chapters", "book-draft-dock", "book-draft-theme", "book-draft-fit" })
        {
            await Assertions.Expect(dm.GetByTestId(part)).ToBeHiddenAsync();
        }

        await dm.GetByTestId("book-edit").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-code")).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-read")).ToBeFocusedAsync();
        await Assertions.Expect(dm).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/book/gm/front$"));

        // The page fills the window: no campaign rail, no dialog; a splitter between the Markdown and the preview.
        await Assertions.Expect(dm.Locator(".ws-nav")).ToBeHiddenAsync();
        Assert.Equal(0, await dm.Locator("dialog.book-draft-dialog").CountAsync());
        var separator = dm.GetByTestId("book-splitter");
        Assert.Equal("separator", await separator.GetAttributeAsync("role"));
        Assert.Equal("vertical", await separator.GetAttributeAsync("aria-orientation"));

        // Preview: a frame with no script, showing the book as it prints.
        var frame = dm.GetByTestId("book-draft-preview");
        Assert.Equal("allow-same-origin", await frame.GetAttributeAsync("sandbox"));
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".page h1").First).ToHaveTextAsync("Saltmere Chronicle");

        // The other edition: another address and another draft.
        await dm.GetByTestId("book-edition-party").ClickAsync();
        await Assertions.Expect(dm).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/book/party/front$"));
        await Assertions.Expect(dm.GetByTestId("book-edition-party")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".page h1").First).ToHaveTextAsync("Saltmere Chronicle");

        // A missing edition goes to the GM's; a chapter is kept in the address as the GM moves, and a reload comes back to it.
        await dm.GotoAsync($"/campaigns/{campaignId}/book");
        await Assertions.Expect(dm).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/book/gm$"));
        await dm.GetByTestId("book-edit").ClickAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(dm.GetByTestId("book-draft-chapters")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await Assertions.Expect(dm).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/book/gm/cast$"));
        await dm.ReloadAsync();
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast]")).ToHaveAttributeAsync("aria-current", "true", new() { Timeout = 30_000 });

        // Download: a real PDF named after the campaign.
        var download = await dm.RunAndWaitForDownloadAsync(() => dm.GetByTestId("book-draft-download").ClickAsync());
        Assert.EndsWith(".pdf", download.SuggestedFilename);
        Assert.Contains("Saltmere Chronicle", download.SuggestedFilename);
        await using (var stream = await download.CreateReadStreamAsync())
        {
            var head = new byte[5];
            await stream.ReadExactlyAsync(head);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(head));
        }

        await Assertions.Expect(dm.GetByTestId("book-draft-download")).ToBeEnabledAsync();

        // Back to the finished pages, and the overview's own card: open the book, or its PDF at once.
        await dm.GetByTestId("book-read").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-code")).ToBeHiddenAsync();
        await Assertions.Expect(dm).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/book/gm$"));
        await E2EHelpers.GoToSectionAsync(dm, campaignId, string.Empty);
        await Assertions.Expect(dm.GetByTestId("overview-book-open")).ToBeVisibleAsync();
        var fromOverview = await dm.RunAndWaitForDownloadAsync(() => dm.GetByTestId("overview-book-pdf").ClickAsync(), new() { Timeout = 60_000 });
        Assert.EndsWith(".pdf", fromOverview.SuggestedFilename);
        await Assertions.Expect(dm.GetByTestId("book-edit")).ToBeVisibleAsync();
        Assert.Empty(pageErrors);

        // A player joins by invite: no book line in Settings, no Book in the rail, and the address finds nothing.
        var invite = await E2EHelpers.ReadInviteLinkAsync(dm, campaignId);
        await using var playerContext = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var player = await playerContext.NewPageAsync();
        await E2EHelpers.LoginAsync(player, "pl_" + playerId, password);
        await E2EHelpers.JoinAsync(player, invite);
        await E2EHelpers.GoToSectionAsync(player, campaignId, "settings");
        await Assertions.Expect(player.GetByTestId("settings-name").Or(player.GetByTestId("campaign-title")).First).ToBeVisibleAsync();
        Assert.Equal(0, await player.GetByTestId("book-settings-line").CountAsync());
        Assert.Equal(0, await player.GetByTestId("section-book").CountAsync());
        Assert.Equal(0, await player.Locator(".ws-nav-group[aria-label=Publish]").CountAsync());
        await E2EHelpers.GoToSectionAsync(player, campaignId, string.Empty);
        await Assertions.Expect(player.GetByTestId("campaign-title")).ToBeVisibleAsync();
        Assert.Equal(0, await player.GetByTestId("overview-book").CountAsync());
        await player.GotoAsync($"/campaigns/{campaignId}/book/gm");
        await E2EHelpers.WaitForInteractiveAsync(player);
        Assert.Equal(0, await player.GetByTestId("book-page").CountAsync());
        Assert.DoesNotContain("Saltmere", await player.Locator(".ws-main").InnerTextAsync(), StringComparison.Ordinal);
    }

    // The pictures an edition's book prints: its picture map, the one the preview and the PDF both use (BookDrafts.ArtAsync).
    internal static async Task<int> PicturesAsync(IBrowserContext context, string campaignId, string edition)
    {
        var art = await context.APIRequest.GetAsync($"/campaigns/{campaignId}/book-file/{edition}/draft/en/art");
        Assert.Equal(200, art.Status);
        using var json = System.Text.Json.JsonDocument.Parse(await art.TextAsync());
        return json.RootElement.GetProperty("art").EnumerateObject().Count(p => p.Value.GetString()!.StartsWith("data:image/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheGmPutsAPictureInTheCoverSlot_ThePartyBookShowsIt_AndTheGmTrayCallsItTheParty()
    {
        const string password = "Correct-Horse-1";
        var dmId = "ba-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Gullwatch");
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        // The dock's Pictures tab reads the slots the first time it is shown, in a panel with room for them; Up on its top edge gives it more.
        await dm.GetByTestId("book-draft-tab-art").ClickAsync();
        var slots = dm.GetByTestId("book-art-slots");
        await Assertions.Expect(slots).ToBeVisibleAsync();
        var dock = dm.GetByTestId("book-draft-dock");
        var height = (await dock.BoundingBoxAsync())!.Height;
        Assert.True(height > 250, $"the Pictures panel is {height} px tall");
        await dm.GetByTestId("book-dock-grip").PressAsync("ArrowUp");
        await Assertions.Expect(dock).ToHaveAttributeAsync("style", $"--book-dock:{Math.Round(height) + 24}px");

        // The cover is the first row. Its file input can take keyboard focus, and the ring is drawn on its label.
        var cover = slots.Locator("li").First;
        await Assertions.Expect(cover).ToContainTextAsync("Cover");
        await Assertions.Expect(cover).ToContainTextAsync("no picture");
        var input = cover.Locator("input[type=file]");
        await input.FocusAsync();
        Assert.True(await input.EvaluateAsync<bool>("e => document.activeElement === e"));
        Assert.NotEqual("none", await cover.Locator("label.book-art-file").EvaluateAsync<string>("l => getComputedStyle(l).outlineStyle"));

        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(64, 80));
        bitmap.Erase(new SkiaSharp.SKColor(120, 40, 30));
        var png = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).ToArray();
        await input.PickFileAsync(new FilePayload { Name = "cover.png", MimeType = "image/png", Buffer = png });
        await Assertions.Expect(dm.GetByTestId("book-art-status")).ToContainTextAsync("Picture added.");
        await Assertions.Expect(slots.Locator("li").First).ToContainTextAsync("your picture");
        await Assertions.Expect(slots.Locator("li").First.GetByRole(AriaRole.Button, new() { Name = "Take out" })).ToBeVisibleAsync();

        // The campaign has no cover of its own, so a cover on the party book's title page is the one just added.
        Assert.Equal(1, await PicturesAsync(context, campaignId, "party"));

        // In the GM's tray the same cover is the party edition's (it prints in both books), and there is nothing of the GM's to remove.
        await dm.GetByTestId("book-edition-dm").ClickAsync();
        await Assertions.Expect(slots.Locator("li").First).ToContainTextAsync("party edition's picture", new() { Timeout = 30_000 });
        await Assertions.Expect(slots.Locator("li").First.GetByRole(AriaRole.Button, new() { Name = "Take out" })).ToHaveCountAsync(0);
        Assert.Equal(1, await PicturesAsync(context, campaignId, "dm"));

        // Back in the party tray, removing it takes it out of the book.
        await dm.GetByTestId("book-edition-party").ClickAsync();
        await Assertions.Expect(slots.Locator("li").First.GetByRole(AriaRole.Button, new() { Name = "Take out" })).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await slots.Locator("li").First.GetByRole(AriaRole.Button, new() { Name = "Take out" }).ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-status")).ToContainTextAsync("Picture taken out of the book.");
        await Assertions.Expect(slots.Locator("li").First).ToContainTextAsync("no picture");
        Assert.Equal(0, await PicturesAsync(context, campaignId, "party"));
        Assert.Empty(pageErrors);
    }

    [InlineData(500, "could not be printed", "print-failed")]
    [Theory]
    [InlineData(429, "Another book is being printed", "busy")]
    [InlineData(503, "There is no browser to print with", "no-browser")]
    [InlineData(503, "too old to print a book", "browser-too-old")]
    [InlineData(503, "would not start", "launch-failed")]
    [InlineData(504, "took too long", "timeout")]
    public async Task ARefusedPrintIsSaidOnThePage_NotShownAsAnErrorDocument(int status, string expected, string code)
    {
        const string password = "Correct-Horse-1";
        var dmId = "bpe-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Refusals");
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await Assertions.Expect(dm).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/book/gm/front$"));

        // The server's answers are stood in for here; the real ones are covered by the route and engine tests.
        await dm.RouteAsync("**/book-file/*/draft/*/pdf*", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = status,
            ContentType = "application/problem+json",
            Body = "{\"detail\":\"set CODEX_BOOK_BROWSER to its executable\",\"code\":\"" + code + "\"}"
        }));
        var url = dm.Url;
        await dm.GetByTestId("book-draft-download").ClickAsync();

        var error = dm.GetByTestId("book-draft-error");
        await Assertions.Expect(error).ToContainTextAsync(expected);
        // The setup sentence is for "no browser" only; the other causes keep their details in the server log.
        if (code == "no-browser")
        {
            await Assertions.Expect(error).ToContainTextAsync("CODEX_BOOK_BROWSER");
        }
        else
        {
            Assert.DoesNotContain("CODEX_BOOK_BROWSER", await error.InnerTextAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(url, dm.Url);
        await Assertions.Expect(dm.GetByTestId("book-draft-download")).ToBeEnabledAsync();
    }
}

/// <summary>
/// The book's paid AI work end to end, on an OpenAI-compatible model the GM adds through AI settings (a fake server in this process stands in
/// for it, and writes its own request log): the art director and drawing, priced first. Its <see cref="FakeModelServer"/> serves the draft's
/// AI tests too.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BookAiPanelE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public BookAiPanelE2ETests(AppFixture app) => _app = app;

    internal sealed class FakeModelServer : IAsyncDisposable
    {
        private readonly System.Net.HttpListener _listener = new();
        private readonly Task _loop;
        public string Url { get; }
        public List<string> Requests { get; } = [];
        public List<string> ImagePrompts { get; } = [];

        public FakeModelServer()
        {
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            Url = $"http://127.0.0.1:{port}/v1";
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _loop = Task.Run(Serve);
        }

        private async Task Serve()
        {
            while (_listener.IsListening)
            {
                System.Net.HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); } catch { return; }
                try
                {
                    using var reader = new StreamReader(context.Request.InputStream);
                    var body = await reader.ReadToEndAsync();
                    lock (Requests) Requests.Add(body);
                    // A picture model: one small PNG for every prompt, the prompt kept.
                    if (context.Request.Url!.AbsolutePath.EndsWith("/images/generations", StringComparison.Ordinal))
                    {
                        lock (ImagePrompts) ImagePrompts.Add(System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("prompt").GetString() ?? string.Empty);
                        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(96, 128));
                        bitmap.Erase(new SkiaSharp.SKColor(40, 60, 90));
                        var png = Convert.ToBase64String(SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).ToArray());
                        var picture = Encoding.UTF8.GetBytes("{\"created\":1,\"data\":[{\"b64_json\":\"" + png + "\"}]}");
                        context.Response.ContentType = "application/json";
                        context.Response.ContentLength64 = picture.Length;
                        await context.Response.OutputStream.WriteAsync(picture);
                        context.Response.Close();
                        continue;
                    }

                    var last = System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString() ?? string.Empty;
                    // The app builds its prompts with AppendLine (\r\n on Windows); the markers below are looked up with \n.
                    last = last.ReplaceLineEndings("\n");
                    string reply;
                    if (last.Contains("\n<mine>\n", StringComparison.Ordinal))
                    {
                        // A conflict of "Bring up to date": the GM's entry back, with the campaign's new fact in it.
                        var from = last.IndexOf("\n<mine>\n", StringComparison.Ordinal) + "\n<mine>\n".Length;
                        reply = last[from..last.IndexOf("\n</mine>", from, StringComparison.Ordinal)].Trim().Replace("on the point", "on the far point");
                    }
                    else if (last.Contains("<passage>", StringComparison.Ordinal))
                    {
                        // An AI edit of the editable book: the passage back, one word changed.
                        var from = last.IndexOf("<passage>", StringComparison.Ordinal) + "<passage>".Length;
                        reply = last[from..last.IndexOf("</passage>", StringComparison.Ordinal)].Trim().Replace("lighthouse", "beacon tower");
                        // Asked for a missing part: it goes after the passage.
                        if (last.Contains("headed exactly \"## Adventure background\"", StringComparison.Ordinal)) reply += "\n\n## Adventure background\n\nThe sea took the old town.";
                        // Rewritten throughout, as a real model does "as the book": every prose line's words in reverse order.
                        if (reply.Contains("REWRITE_WHOLE", StringComparison.Ordinal))
                        {
                            reply = string.Join("\n", reply.Split('\n').Select(l => l.StartsWith("{{", StringComparison.Ordinal) || l.StartsWith('#') || l.StartsWith("}}", StringComparison.Ordinal)
                                ? l : string.Join(' ', l.Split(' ').Reverse())));
                        }
                    }
                    else if (!last.Contains("<source>", StringComparison.Ordinal))
                    {
                        // The art director: the same harmless picture for every slot it is shown.
                        var slots = System.Text.RegularExpressions.Regex.Matches(last, @"^Slot (?<n>\d+) \([^)]*\): (?<label>.*)$", System.Text.RegularExpressions.RegexOptions.Multiline)
                            .Select(m => new { slot = int.Parse(m.Groups["n"].Value), depicts = m.Groups["label"].Value.Trim(), visual = "a lamp burning in a high window above dark water", mood = "serene" });
                        reply = System.Text.Json.JsonSerializer.Serialize(new { slots });
                    }
                    else
                    {
                        var from = last.IndexOf("<source>", StringComparison.Ordinal) + "<source>".Length;
                        var source = last[from..last.IndexOf("</source>", StringComparison.Ordinal)].Trim();
                        reply = source.Replace("walks", "strolls");
                    }

                    var json = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        id = "x", @object = "chat.completion", created = 0, model = "fake-model",
                        choices = new[] { new { index = 0, message = new { role = "assistant", content = reply }, finish_reason = "stop" } },
                        usage = new { prompt_tokens = 1000, completion_tokens = 400, total_tokens = 1400 }
                    });
                    var bytes = Encoding.UTF8.GetBytes(json);
                    context.Response.ContentType = "application/json";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes);
                    context.Response.Close();
                }
                catch
                {
                    try { context.Response.Abort(); } catch { }
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Close();
            await _loop;
        }
    }

    [Fact]
    public async Task TheGmTicksASuggestedPlace_SeesThePriceFirst_AndThePartyBookPrintsThePictureDrawn()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bd-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var model = new FakeModelServer();

        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Lamplight");
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor { Id = "bd-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Biography = "Keeps the lighthouse." }]);

        await E2EHelpers.GotoInteractiveAsync(dm, "/settings/ai");
        await dm.GetByTestId("ai-add-provider").ClickAsync();
        await E2EHelpers.PickAiServiceAsync(dm, "custom", "Custom (OpenAI-compatible)");
        await dm.GetByTestId("ai-name").FillAsync("Fake model");
        await dm.GetByTestId("ai-url").FillAsync(model.Url);
        await dm.GetByTestId("ai-model").FillAsync("fake-model");
        await dm.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("ai-provider-list")).ToContainTextAsync("Fake model");
        await dm.GetByTestId("ai-add-image-provider").ClickAsync();
        await E2EHelpers.PickAiServiceAsync(dm, "custom", "Custom (OpenAI images API)");
        await dm.GetByTestId("ai-name").FillAsync("Fake pictures");
        await dm.GetByTestId("ai-url").FillAsync(model.Url);
        await dm.GetByTestId("ai-model").FillAsync("fake-pictures");
        await dm.GetByTestId("ai-price-image").FillAsync("0.05");
        await dm.GetByTestId("ai-price-image-label").FillAsync("USD");
        await dm.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("ai-image-provider-list")).ToContainTextAsync("0.050 USD per picture");

        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        await dm.GetByTestId("book-draft-tab-art").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-draw-preflight")).ToContainTextAsync("Tick a place");
        await dm.GetByTestId("book-art-style-medium").SelectOptionAsync("woodcut");
        await Assertions.Expect(dm.GetByTestId("book-art-status")).ToContainTextAsync("Style saved");

        await dm.GetByTestId("book-art-suggest").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-director-progress")).ToContainTextAsync("Done");
        var vera = dm.GetByTestId("book-art-slots").Locator("li", new() { HasText = "Vera" });
        await Assertions.Expect(vera).ToContainTextAsync("a lamp burning in a high window");
        Assert.Empty(model.ImagePrompts);

        await vera.GetByRole(AriaRole.Checkbox, new() { Name = "Draw Vera" }).CheckAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-draw-preflight")).ToContainTextAsync("About 0.050 USD");
        // A name in the description is refused before anything is drawn, and the button counts nothing.
        var visual = vera.Locator("textarea");
        await visual.FillAsync("Vera by the lamp");
        await visual.BlurAsync();
        await Assertions.Expect(vera.Locator(".field-error")).ToContainTextAsync("can't be used");
        await Assertions.Expect(dm.GetByTestId("book-art-draw-start")).ToBeDisabledAsync();
        await visual.FillAsync("a keeper trimming a lamp in a storm");
        await visual.BlurAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-draw-start")).ToContainTextAsync("Draw selected (1)");
        Assert.Empty(model.ImagePrompts);

        await dm.GetByTestId("book-art-draw-start").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-draw-progress")).ToContainTextAsync("Done: drew 1 of 1");
        await Assertions.Expect(vera).ToContainTextAsync("your picture · drawn");
        var prompt = Assert.Single(model.ImagePrompts);
        Assert.Contains("a keeper trimming a lamp in a storm", prompt);
        Assert.Contains("Woodcut print", prompt);
        Assert.DoesNotContain("Vera", prompt);
        await Assertions.Expect(dm.GetByTestId("book-art-draw-totals")).ToContainTextAsync("Pictures drawn for this book so far: 1. Cost so far: 0.050 USD.");

        // The picture can show a moment before the tick it was drawn from is taken off: a new tick waits for that, or it would be the old one.
        async Task TickAgainAsync()
        {
            var again = vera.GetByRole(AriaRole.Checkbox, new() { Name = "Draw again Vera" });
            await Assertions.Expect(again).Not.ToBeCheckedAsync();
            await again.CheckAsync();
        }

        // Draw again (28.3, item 3): the pre-flight says the picture in use is kept, and after the run the slot has two versions to choose from.
        await TickAgainAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-draw-replaces")).ToContainTextAsync("kept as an earlier version: Vera");
        await dm.GetByTestId("book-art-draw-start").ClickAsync();
        // The progress line reads "Done" from the first run too: the versions button is what says the second picture is in.
        await vera.GetByRole(AriaRole.Button, new() { Name = "Versions (2)" }).ClickAsync();
        Assert.Equal(2, model.ImagePrompts.Count);
        var versions = vera.GetByTestId("book-art-version");
        await Assertions.Expect(versions).ToHaveCountAsync(2);
        await Assertions.Expect(versions.Locator("img")).ToHaveCountAsync(2);
        await Assertions.Expect(versions.First).ToHaveAttributeAsync("data-in-use", "true");

        // The earlier one is put in use; the one drawn second is kept.
        await versions.Nth(1).GetByTestId("book-art-version-use").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-status")).ToContainTextAsync("The picture in use is changed.");
        await Assertions.Expect(vera.Locator("[data-testid=book-art-version][data-in-use=true]")).ToHaveCountAsync(1);

        // Deleting a version asks first; "Keep it" keeps it, and "Delete for good" leaves the slot one picture and no versions to show.
        var kept = vera.Locator("[data-testid=book-art-version][data-in-use=false]");
        await kept.GetByTestId("book-art-version-delete").ClickAsync();
        await Assertions.Expect(kept).ToContainTextAsync("can't be brought back");
        await kept.GetByTestId("book-art-version-delete-no").ClickAsync();
        await Assertions.Expect(versions).ToHaveCountAsync(2);
        // The keyboard keeps its place: focus is back on Delete.
        await Assertions.Expect(kept.GetByTestId("book-art-version-delete")).ToBeFocusedAsync();
        await kept.GetByTestId("book-art-version-delete").ClickAsync();
        await kept.GetByTestId("book-art-version-delete-yes").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-status")).ToContainTextAsync("Version deleted.");
        await Assertions.Expect(versions).ToHaveCountAsync(0);
        await Assertions.Expect(vera).ToContainTextAsync("your picture · drawn");
        // The deleted item is gone and the slot has no versions left to show: focus is on what stands for the slot now, not on the page.
        await Assertions.Expect(vera.Locator("[data-testid$='-remove']")).ToBeFocusedAsync();
        Assert.Equal(2, model.ImagePrompts.Count);

        // Two more draws make three versions; ticking a fourth says first, in the pre-flight, that it deletes a paid one.
        foreach (var count in new[] { 2, 3 })
        {
            await TickAgainAsync();
            await Assertions.Expect(dm.GetByTestId("book-art-draw-start")).ToContainTextAsync("Draw selected (1)");
            await dm.GetByTestId("book-art-draw-start").ClickAsync();
            await Assertions.Expect(vera.GetByRole(AriaRole.Button, new() { Name = $"Versions ({count})" })).ToBeVisibleAsync();
        }

        await TickAgainAsync();
        await Assertions.Expect(dm.GetByTestId("book-art-draw-drops")).ToContainTextAsync("deletes the oldest earlier one, which was paid for: Vera");
        await Assertions.Expect(dm.GetByTestId("book-art-draw-replaces")).ToHaveCountAsync(0);
        await vera.GetByRole(AriaRole.Checkbox, new() { Name = "Draw again Vera" }).UncheckAsync();
        Assert.Equal(4, model.ImagePrompts.Count);

        Assert.True(await BookPanelE2ETests.PicturesAsync(context, campaignId, "party") >= 1, "the party book has the picture drawn");
        Assert.Empty(pageErrors);
    }
}

/// <summary>The editable book in the real app (docs/BOOK_EXPORT.md 41): the editor opens on a draft made from the campaign, saves what the GM
/// types, shows it in the preview, tells the GM when the campaign changed under an edited chapter, regenerates it, and prints the draft.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class BookDraftE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public BookDraftE2ETests(AppFixture app) => _app = app;

    [Fact]
    public async Task TheGmEditsAChapter_IsToldWhenTheCampaignChanges_RegeneratesIt_AndPrintsTheDraft()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bdr-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl, AcceptDownloads = true });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        var veraId = "bdr-vera-" + Guid.NewGuid();
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor { Id = veraId, CampaignId = campaignId, Name = "Vera", Biography = "Keeps the lighthouse.", Visibility = Codex.Runtime.ActorVisibility.Known }]);
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        var dialog = dm.GetByTestId("book-page");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        // The preview frame runs no script; same-origin only, so the editor can draw into it.
        Assert.Equal("allow-same-origin", await dm.GetByTestId("book-draft-preview").GetAttributeAsync("sandbox"));
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(preview.Locator(".page h1").First).ToHaveTextAsync("Saltmere Chronicle");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "Keeps the lighthouse." })).ToHaveCountAsync(1);

        // The GM writes into the Cast chapter: it is saved, marked edited, and drawn.
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("Keeps the lighthouse"); // the editor has the chapter before anything is typed
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\nPUBLIC_GM_LINE\n");
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast] .book-draft-badge-edited")).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "PUBLIC_GM_LINE" })).ToHaveCountAsync(1);

        // The campaign changes under the edited chapter: on opening again the chapter says so, naming the entry.
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor { Id = veraId, CampaignId = campaignId, Name = "Vera", Biography = "Rings the bell at dusk.", Visibility = Codex.Runtime.ActorVisibility.Known }]);
        // The finished pages say so too, and Edit opens that chapter.
        await dm.GotoAsync($"/campaigns/{campaignId}/book/party");
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("The campaign changed since you edited the book", new() { Timeout = 30_000 });
        await dm.GetByTestId("book-edit").ClickAsync();
        var stale = dm.GetByTestId("book-draft-stale");
        await Assertions.Expect(stale).ToBeVisibleAsync();
        await Assertions.Expect(stale).ToContainTextAsync("Vera");

        // Regenerate takes the campaign's text, and the GM's line goes (undo is offered).
        await dm.GetByTestId("book-draft-regenerate").ClickAsync();
        await Assertions.Expect(stale).Not.ToBeVisibleAsync();
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("Rings the bell at dusk.");
        await Assertions.Expect(dm.Locator(".cm-content")).Not.ToContainTextAsync("PUBLIC_GM_LINE");
        await Assertions.Expect(dm.GetByTestId("book-draft-undo")).ToBeVisibleAsync();
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "Rings the bell at dusk." })).ToHaveCountAsync(1);

        // Another theme, straight after typing: what was typed is saved first, the theme is stored, and the preview is drawn again in the new
        // theme's page with the same text.
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\nPUBLIC_BEFORE_THEME\n");
        await dm.GetByTestId("book-draft-theme").SelectOptionAsync("ashen-vellum");
        await Assertions.Expect(preview.Locator("body.theme-ashen-vellum")).ToHaveCountAsync(1);
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "PUBLIC_BEFORE_THEME" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        await Assertions.Expect(dm.GetByTestId("book-draft-theme")).ToHaveValueAsync("ashen-vellum");

        // The Homebrewery layer is on by default; turned off, the preview is drawn again without it, and that is stored too.
        await Assertions.Expect(preview.Locator("body.homebrewery-layer")).ToHaveCountAsync(1);
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-homebrewery");
        await dm.GetByTestId("book-draft-homebrewery").ClickAsync();
        await Assertions.Expect(preview.Locator("body.theme-ashen-vellum:not(.homebrewery-layer)")).ToHaveCountAsync(1);
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "PUBLIC_BEFORE_THEME" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-homebrewery");
        await Assertions.Expect(dm.GetByTestId("book-draft-homebrewery")).ToHaveAttributeAsync("aria-checked", "false");
        await dm.GetByTestId("book-draft-more").ClickAsync();

        // The draft prints.
        var download = await dm.RunAndWaitForDownloadAsync(() => dm.GetByTestId("book-draft-download").ClickAsync());
        Assert.EndsWith(".pdf", download.SuggestedFilename);
        await using (var stream = await download.CreateReadStreamAsync())
        {
            var head = new byte[5];
            await stream.ReadExactlyAsync(head);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(head));
        }

        Assert.Empty(pageErrors);
    }

    /// <summary>The party leak check (41.19): a secret the GM pastes into the party draft stops Download with a warning naming it and its chapter,
    /// and "Download anyway" prints the book all the same.</summary>
    [Fact]
    public async Task ASecretPastedIntoThePartyDraft_IsNamedBeforeDownload_AndDownloadAnywayStillPrints()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bdl-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl, AcceptDownloads = true });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        var downloads = 0;
        dm.Download += (_, _) => downloads++;
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor
        {
            Id = "bdl-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Visibility = Codex.Runtime.ActorVisibility.Known,
            Biography = "Keeps the lighthouse.\n\n:::dm\nThe vault key lies under the chapel altar.\n:::"
        }, new Codex.Web.TestSeedActor
        {
            // A portrait the book cannot read: the Problems tab names it (41.24).
            Id = "bdl-oren-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Oren the ferryman", Visibility = Codex.Runtime.ActorVisibility.Known, HasPortrait = true
        }]);
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        // The editor takes the chapter's text a moment after the tab turns current; typing before that lands in the chapter that was
        // showing (Cover and contents), and the leak is then named there instead of in Cast (seen on a loaded Windows runner).
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("Keeps the lighthouse");
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\nShe knows the vault key lies under the chapel altar.\n");
        // Straight to Download: what was typed is saved first, and that is what is checked.
        await dm.GetByTestId("book-draft-download").ClickAsync();

        var leftOut = dm.GetByTestId("book-draft-left-out-item");
        await Assertions.Expect(leftOut).ToHaveCountAsync(1, new() { Timeout = 30_000 });
        await Assertions.Expect(leftOut).ToContainTextAsync("Oren the ferryman");
        await Assertions.Expect(leftOut).ToContainTextAsync("the file could not be read");
        await Assertions.Expect(leftOut).ToHaveAttributeAsync("data-reason", "missing");

        var leaks = dm.GetByTestId("book-draft-leaks");
        await Assertions.Expect(leaks).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(leaks).ToContainTextAsync("only the GM edition should have");
        var hit = dm.GetByTestId("book-draft-leak");
        await Assertions.Expect(hit).ToHaveCountAsync(1);
        await Assertions.Expect(hit).ToContainTextAsync("Cast");
        await Assertions.Expect(hit).ToContainTextAsync("words of a secret in Vera");
        await Assertions.Expect(hit).ToContainTextAsync("The vault key lies under the chapel altar.");
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-problems")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        Assert.Equal(0, downloads);

        // The hit opens its chapter.
        await dm.Locator("[data-testid=book-draft-chapter][data-section=front]").ClickAsync();
        await hit.Locator("button").ClickAsync();
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast]")).ToHaveAttributeAsync("aria-current", "true");

        var download = await dm.RunAndWaitForDownloadAsync(() => dm.GetByTestId("book-draft-download-anyway").ClickAsync());
        await using (var stream = await download.CreateReadStreamAsync())
        {
            var head = new byte[5];
            await stream.ReadExactlyAsync(head);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(head));
        }

        // The Markdown file (41.24) is checked the same way: nothing is downloaded until Download anyway, which then gives the .md.
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-markdown");
        await dm.GetByTestId("book-draft-markdown").ClickAsync();
        // The PDF's warning stands until this one's check is done, and its button gives the PDF: wait for the Markdown file's own.
        await Assertions.Expect(leaks).ToHaveAttributeAsync("data-file", "md");
        await Assertions.Expect(hit).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-download-anyway")).ToBeEnabledAsync();
        Assert.Equal(1, downloads);
        var md = await dm.RunAndWaitForDownloadAsync(() => dm.GetByTestId("book-draft-download-anyway").ClickAsync());
        Assert.EndsWith(" (party).md", md.SuggestedFilename);
        await using (var stream = await md.CreateReadStreamAsync())
        {
            var text = await new StreamReader(stream).ReadToEndAsync();
            Assert.Contains("She knows the vault key lies under the chapel altar.", text);
            Assert.Contains("{{entry,#e-", text);
        }

        var route = await context.APIRequest.GetAsync($"/campaigns/{campaignId}/book-file/party/draft/en/md");
        Assert.StartsWith("text/markdown", route.Headers["content-type"]);
        Assert.Equal("no-store", route.Headers["cache-control"]);

        Assert.Empty(pageErrors);
    }

    /// <summary>A player's own book (45): the party draft's menu lists each player by their characters; their PDF is named by them, and their
    /// copy has what only their character was told, which the party's own has not.</summary>
    [Fact]
    public async Task TheGmDownloadsOnePlayersOwnBook_NamedByTheirCharacter_WithWhatOnlyTheyWereTold()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bpp-dm-" + Guid.NewGuid();
        var playerId = "bpp-pl-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await _app.SeedUserAsync(playerId, "pl_" + playerId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl, AcceptDownloads = true });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        var invite = await E2EHelpers.ReadInviteLinkAsync(dm, campaignId);
        await using (var playerContext = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl }))
        {
            var player = await playerContext.NewPageAsync();
            await E2EHelpers.LoginAsync(player, "pl_" + playerId, password);
            await E2EHelpers.JoinAsync(player, invite);
        }

        var mira = "bpp-mira-" + Guid.NewGuid();
        await _app.SeedActorsAsync([
            new Codex.Web.TestSeedActor { Id = mira, CampaignId = campaignId, Name = "Mira", Kind = Codex.Runtime.ActorKind.PlayerCharacter, OwnerUserId = playerId },
            new Codex.Web.TestSeedActor
            {
                Id = "bpp-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Visibility = Codex.Runtime.ActorVisibility.Known,
                Biography = "Keeps the lighthouse.\n\n:::for [[actor:" + mira + "]]\nShe told Mira where the bell is buried.\n:::"
            }]);
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast]")).ToBeVisibleAsync(new() { Timeout = 30_000 });

        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-for-player");
        var forPlayer = dm.GetByTestId("book-draft-for-player");
        await Assertions.Expect(forPlayer).ToHaveCountAsync(1);
        await Assertions.Expect(forPlayer).ToHaveTextAsync("Mira");
        var download = await dm.RunAndWaitForDownloadAsync(() => forPlayer.ClickAsync());
        Assert.Equal("Saltmere Chronicle (Mira).pdf", download.SuggestedFilename);
        await using (var stream = await download.CreateReadStreamAsync())
        {
            var head = new byte[5];
            await stream.ReadExactlyAsync(head);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(head));
        }

        var theirs = await (await context.APIRequest.GetAsync($"/campaigns/{campaignId}/book-file/party/draft/en/md?player={Uri.EscapeDataString(playerId)}")).TextAsync();
        Assert.Contains("She told Mira where the bell is buried.", theirs);
        Assert.Contains("##### Only for Mira", theirs);
        var party = await (await context.APIRequest.GetAsync($"/campaigns/{campaignId}/book-file/party/draft/en/md")).TextAsync();
        Assert.Contains("Keeps the lighthouse.", party);
        Assert.DoesNotContain("bell", party);
        // Someone who is not a player of the campaign has no book.
        Assert.Equal(404, (await context.APIRequest.GetAsync($"/campaigns/{campaignId}/book-file/party/draft/en/md?player={Uri.EscapeDataString(dmId)}")).Status);
        Assert.Empty(pageErrors);
    }

    /// <summary>The editor's suggestions and help (47): "{{" offers the blocks (no secret in the party draft), "art:" this edition's pictures by name,
    /// hovering an entry's marker says whose it is; turned off from the menu, nothing is offered, and it stays off in this browser.</summary>
    [Fact]
    public async Task TheEditorSuggestsBlocksAndPictures_ExplainsAMarker_AndCanBeTurnedOff()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bas-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor
        {
            Id = "bas-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera Holloway", Visibility = Codex.Runtime.ActorVisibility.Known, Biography = "Keeps the lighthouse."
        }]);
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("Vera Holloway", new() { Timeout = 30_000 });

        await dm.Locator(".cm-content").ClickAsync();
        // The editor must hold the focus before typing: on a slow runner the click lands before CodeMirror takes it, and "{{" typed
        // too early never opens the list. The list itself can take longer than the default 5 s to appear there.
        await Assertions.Expect(dm.Locator(".cm-editor.cm-focused")).ToBeVisibleAsync(new() { Timeout = 15_000 });
        var list = dm.Locator(".cm-tooltip-autocomplete");
        for (var attempt = 1; ; attempt++)
        {
            await dm.Keyboard.PressAsync("ControlOrMeta+End");
            await dm.Keyboard.TypeAsync("\n{{");
            try
            {
                await Assertions.Expect(list).ToBeVisibleAsync(new() { Timeout = 15_000 });
                break;
            }
            // On a loaded runner the chapter's text can still be loaded into the editor after the click, and that replaces what was
            // typed (and closes the list). Type it once more then; if "{{" is there and no list opened, that is a real failure.
            catch (PlaywrightException) when (attempt == 1)
            {
                if ((await dm.Locator(".cm-line").Last.InnerTextAsync()).TrimStart().StartsWith("{{"))
                    throw;
            }
        }
        await Assertions.Expect(list).ToContainTextAsync("note");
        await Assertions.Expect(list).ToContainTextAsync("portrait");
        await Assertions.Expect(list).Not.ToContainTextAsync("secret");
        await dm.Keyboard.PressAsync("Escape");
        await dm.Keyboard.TypeAsync("portrait\n![Vera](art:Ve");
        await Assertions.Expect(list).ToContainTextAsync("Vera Holloway");
        // The list takes no key for a moment after it changes (CodeMirror's interactionDelay); a person is never that quick.
        await dm.WaitForTimeoutAsync(200);
        await dm.Keyboard.PressAsync("Enter");
        // The key, and one closing bracket (the editor had already closed it).
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync(new System.Text.RegularExpressions.Regex(@"\]\(art:s[0-9a-f]{24}\)"));
        Assert.DoesNotContain("))", await dm.Locator(".cm-content").InnerTextAsync());

        // Hovering an entry's marker says whose it is.
        await E2EHelpers.HoverWhenStillAsync(dm.Locator(".cm-line", new() { HasText = "{{entry,#e-" }).First, new() { Position = new() { X = 30, Y = 5 } });
        await Assertions.Expect(dm.Locator(".cm-book-help")).ToContainTextAsync("Vera Holloway");

        // Off from the menu: nothing is offered, and it stays off after the page is loaded again.
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-assist");
        await Assertions.Expect(dm.GetByTestId("book-draft-assist")).ToHaveAttributeAsync("aria-checked", "true");
        await dm.GetByTestId("book-draft-assist").ClickAsync();
        // The menu closed: focus is back on the button that opened it.
        await Assertions.Expect(dm.GetByTestId("book-draft-more")).ToBeFocusedAsync();
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\n{{");
        await dm.WaitForTimeoutAsync(400);
        Assert.Equal(0, await list.CountAsync());
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-assist");
        await Assertions.Expect(dm.GetByTestId("book-draft-assist")).ToHaveAttributeAsync("aria-checked", "false");
        Assert.Equal("0", await dm.EvaluateAsync<string>("localStorage.getItem('codex.bookEditor.assist')"));
        Assert.Empty(pageErrors);
    }

    /// <summary>Fit pages from the editor (41.15): the preview says pages run on, Fit pages writes the breaks into the chapter (shown in the
    /// editor, saved, the chapter not marked edited), and a block too tall for any page is named with its chapter, before the PDF and after it.</summary>
    [Fact]
    public async Task TheGmFitsPages_TheBreaksAreWrittenIntoTheText_AndWhatCannotFitIsNamed()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bdf-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl, AcceptDownloads = true });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        var bio = string.Join("\n\n", Enumerable.Range(0, 70).Select(i => $"Line {i} of the keeper's long story, which goes on past one page and then another."));
        var wall = string.Join(" ", Enumerable.Range(0, 2600).Select(i => "PUBLIC_WALL"));
        await _app.SeedActorsAsync([
            new Codex.Web.TestSeedActor { Id = "bdf-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Biography = bio, Visibility = Codex.Runtime.ActorVisibility.Known },
            new Codex.Web.TestSeedActor { Id = "bdf-wall-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Wall", Biography = wall, Visibility = Codex.Runtime.ActorVisibility.Known }]);
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "Line 69 of" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-run-on")).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-overflow")).ToContainTextAsync("Cast");

        await dm.GetByTestId("book-draft-fit").ClickAsync();
        var report = dm.GetByTestId("book-draft-fit-report");
        // Fit pages starts the print browser and lays the book out there: seconds, more when the machine is busy.
        await Assertions.Expect(report).ToContainTextAsync("Page breaks in the book:", new() { Timeout = 60_000 });
        await Assertions.Expect(dm.GetByTestId("book-draft-fit-too-tall")).ToContainTextAsync("Cast");
        await Assertions.Expect(dm.GetByTestId("book-draft-fit-too-tall")).ToContainTextAsync("PUBLIC_WALL");
        // The report opens the panel on its own tab, whatever tab was open.
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-problems")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(dm.GetByTestId("book-draft-fit-too-tall")).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-problems-count")).ToHaveTextAsync("1");
        await Assertions.Expect(dm.GetByTestId("book-draft-run-on")).ToBeHiddenAsync();
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        // CodeMirror draws only the lines in view: the chapter is scrolled through and read as it goes.
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync("Line 0 of");
        var lines = await dm.Locator(".cm-scroller").EvaluateAsync<string>(@"async e => {
            let seen = '';
            for (let y = 0; y <= e.scrollHeight; y += Math.max(50, e.clientHeight / 2)) {
                e.scrollTop = y;
                await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                seen += [...e.querySelectorAll('.cm-line')].map(l => l.textContent).join('\n') + '\n';
            }
            return seen;
        }");
        Assert.Contains(@"\page {fitted}", lines);
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast] .book-draft-badge-edited")).ToHaveCountAsync(0);
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");

        // Run again, nothing changes; the report says so.
        await dm.GetByTestId("book-draft-fit").ClickAsync();
        await Assertions.Expect(report).ToContainTextAsync("Every page already fits", new() { Timeout = 60_000 });

        // The PDF is given, and what printed cut off is said beside it, with its chapter.
        var download = await dm.RunAndWaitForDownloadAsync(() => dm.GetByTestId("book-draft-download").ClickAsync());
        Assert.EndsWith(".pdf", download.SuggestedFilename);
        await Assertions.Expect(dm.GetByTestId("book-draft-print-overflow")).ToContainTextAsync("(Appendix A: Cast)");
        Assert.Empty(pageErrors);
    }

    /// <summary>
    /// AI edits (docs/BOOK_EXPORT.md 41.4): the GM selects a line, asks for it shorter, sees the cost before anything is sent, and reviews the
    /// reply change by change; the preview shows only what was accepted; what is kept is saved like typing, and a discarded reply changes nothing.
    /// The model (a local process) is sent no secret.
    /// </summary>
    [Fact]
    public async Task TheGmAsksAiToEditASelection_ReviewsTheChange_AndOnlyWhatIsAcceptedIsSaved()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bai-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var model = new BookAiPanelE2ETests.FakeModelServer();
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor
        {
            Id = "bai-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Visibility = Codex.Runtime.ActorVisibility.Known,
            Biography = "Keeps the lighthouse on the point.\n\nHer lighthouse log is kept dry.\n\n:::dm\nCANARY_AI_SECRET\n:::"
        }]);

        await E2EHelpers.GotoInteractiveAsync(dm, "/settings/ai");
        await dm.GetByTestId("ai-add-provider").ClickAsync();
        await E2EHelpers.PickAiServiceAsync(dm, "custom", "Custom (OpenAI-compatible)");
        await dm.GetByTestId("ai-name").FillAsync("Fake model");
        await dm.GetByTestId("ai-url").FillAsync(model.Url);
        await dm.GetByTestId("ai-model").FillAsync("fake-model");
        await dm.GetByTestId("ai-price-in").FillAsync("1");
        await dm.GetByTestId("ai-price-out").FillAsync("2");
        await dm.GetByTestId("ai-price-label").FillAsync("USD");
        await dm.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("ai-provider-list")).ToContainTextAsync("Fake model", new() { Timeout = 30_000 });

        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        // The GM edition: its secret is in the chapter, and must not reach the model.
        await Assertions.Expect(dm.GetByTestId("book-page")).ToBeVisibleAsync();
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "Keeps the lighthouse" })).ToHaveCountAsync(1);

        // The line is selected and the GM asks for it shorter: the cost first, nothing sent.
        await dm.Locator(".cm-line", new() { HasText = "Keeps the lighthouse" }).ClickAsync();
        await dm.Keyboard.PressAsync("Home");
        await dm.Keyboard.PressAsync("Shift+End");
        await dm.GetByTestId("book-draft-ai-shorter").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-ai-confirm")).ToContainTextAsync("fake-model");
        await Assertions.Expect(dm.GetByTestId("book-draft-ai-cost")).ToContainTextAsync("USD");
        lock (model.Requests) Assert.Empty(model.Requests);
        await dm.GetByTestId("book-draft-ai-send").ClickAsync();

        // The review: one change, nothing accepted yet, so the preview still has the old words.
        var review = dm.GetByTestId("book-draft-review");
        await Assertions.Expect(review).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(dm.GetByTestId("book-draft-review-left")).ToContainTextAsync("1");
        await Assertions.Expect(dm.GetByTestId("book-draft-code")).ToBeHiddenAsync();
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "Keeps the lighthouse" })).ToHaveCountAsync(1);
        lock (model.Requests)
        {
            var sent = Assert.Single(model.Requests);
            Assert.Contains("Keeps the lighthouse", sent);
            Assert.DoesNotContain("CANARY_AI_SECRET", sent);
        }

        // The review's buttons sit on the chapter they lock: switching or folding the panel below does not hide them.
        await dm.GetByTestId("book-draft-tab-problems").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-review-keep")).ToBeVisibleAsync();
        await dm.GetByTestId("book-draft-panel-toggle").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-review-discard")).ToBeVisibleAsync();

        // Accepted: the preview takes it at once, and the review is kept with what was accepted.
        await dm.GetByTestId("book-draft-review-code").GetByRole(AriaRole.Button, new() { Name = "Accept" }).ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-review-left")).ToContainTextAsync("0");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "Keeps the beacon tower" })).ToHaveCountAsync(1);
        await dm.GetByTestId("book-draft-review-keep").ClickAsync();
        await Assertions.Expect(review).ToBeHiddenAsync();
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "Keeps the beacon tower" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast] .book-draft-badge-edited")).ToBeVisibleAsync();
        // The editor has the focus back with the cursor after what was kept, not with it selected: the next key types, it does not replace the passage.
        await dm.Keyboard.TypeAsync(" PUBLIC_AFTER_KEEP");
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "PUBLIC_AFTER_KEEP" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "Keeps the beacon tower" })).ToHaveCountAsync(1);

        // A second ask, of the whole chapter (nothing selected), in the GM's own words, discarded: nothing changes, and the editor takes typing again.
        await dm.Locator(".cm-line", new() { HasText = "Keeps the beacon tower" }).ClickAsync();
        await dm.GetByTestId("book-draft-tab-ai").ClickAsync();
        await dm.GetByTestId("book-draft-ai-ask").FillAsync("Call it a beacon tower");
        await dm.GetByTestId("book-draft-ai-go").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-ai-confirm")).ToContainTextAsync("whole chapter");
        await dm.GetByTestId("book-draft-tab-problems").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-ai-send")).ToBeVisibleAsync();
        await dm.GetByTestId("book-draft-ai-send").ClickAsync();
        await Assertions.Expect(review).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await dm.GetByTestId("book-draft-review-discard").ClickAsync();
        await Assertions.Expect(review).ToBeHiddenAsync();
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "Her lighthouse log" })).ToHaveCountAsync(1);
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "Her lighthouse log" })).ToHaveCountAsync(1);
        lock (model.Requests) Assert.All(model.Requests, r => Assert.DoesNotContain("CANARY_AI_SECRET", r));
        // What the edition's AI work has cost so far, over every run (the line the AI polish tab used to show, BOOK_EXPORT 50).
        await Assertions.Expect(dm.GetByTestId("book-ai-totals")).ToContainTextAsync("AI work on this edition so far:");
        await dm.Locator(".cm-line", new() { HasText = "Keeps the beacon tower" }).ClickAsync();
        await dm.Keyboard.PressAsync("End");
        await dm.Keyboard.TypeAsync(" PUBLIC_TYPED");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "PUBLIC_TYPED" })).ToHaveCountAsync(1);
        Assert.Empty(pageErrors);
    }

    /// <summary>
    /// "As the book" over the whole book (docs/BOOK_EXPORT.md 42, step 3) with a local fake model: the cost of every chapter first and nothing
    /// sent; then chapter by chapter, entry by entry (one request each), each reviewed before the next is sent; a chapter the model left as it
    /// was is not shown for review; the party edition's requests are written for the players and carry no secret.
    /// </summary>
    [Fact]
    public async Task WhatSeemsTooShort_IsWrittenByTheAiAfterAReview_ByTheGm_OrLeftAsFine()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bth-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var model = new BookAiPanelE2ETests.FakeModelServer();
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var errors = new List<string>();
        dm.PageError += (_, e) => errors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Lamplight");
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor { Id = "bth-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Kind = Codex.Runtime.ActorKind.NonPlayerCharacter, Biography = "Keeps the lighthouse." }]);
        await BookPicturesE2ETests.AddModelAsync(dm, model.Url, pictures: false);

        // Opened on another chapter: the marks are the whole book's, counted quietly on the tab.
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm", "cast");
        await Assertions.Expect(dm.GetByTestId("book-thin-count")).ToContainTextAsync("2", new() { Timeout = 30_000 });
        await Assertions.Expect(dm.GetByTestId("book-draft-problems-count")).ToHaveCountAsync(0);
        await dm.GetByTestId("book-draft-tab-problems").ClickAsync();
        var background = dm.Locator("[data-testid=book-thin-item][data-kind=background]");
        var hooks = dm.Locator("[data-testid=book-thin-item][data-kind=hooks]");

        // Priced first, reviewed next, in the book last.
        await background.GetByTestId("book-thin-ai").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-ai-confirm")).ToContainTextAsync("Send this text to Fake model");
        await Assertions.Expect(dm.GetByTestId("book-thin-reads")).ToBeVisibleAsync();
        lock (model.Requests) Assert.Empty(model.Requests);
        await dm.GetByTestId("book-draft-ai-send").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-review")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        lock (model.Requests) Assert.Contains("Keeps the lighthouse", Assert.Single(model.Requests));
        await dm.GetByTestId("book-draft-review-code").GetByRole(AriaRole.Button, new() { Name = "Accept" }).ClickAsync();
        await dm.GetByTestId("book-draft-review-keep").ClickAsync();
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".page", new() { HasText = "The sea took the old town" }).First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await dm.GetByTestId("book-draft-tab-problems").ClickAsync();
        await Assertions.Expect(background).ToHaveCountAsync(0);

        // Written by hand: the heading is put in, the cursor is under it, and the mark goes once there are words.
        await hooks.GetByTestId("book-thin-edit").ClickAsync();
        await Assertions.Expect(dm.Locator(".cm-content")).ToBeFocusedAsync();
        await dm.Keyboard.TypeAsync("A letter smells of the sea.");
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "## Adventure hooks" })).ToHaveCountAsync(1);
        await Assertions.Expect(hooks).ToHaveCountAsync(0, new() { Timeout = 30_000 });

        // The players' own edition: fine as it is, and still so the next time the book is opened.
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".page").First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        // The panel is as the GM left it: open on Problems.
        await Assertions.Expect(dm.GetByTestId("book-thin-item")).ToHaveCountAsync(1, new() { Timeout = 30_000 });
        await background.GetByTestId("book-thin-fine").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-thin")).ToHaveCountAsync(0);
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-problems")).ToBeFocusedAsync();
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".page").First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(dm.GetByTestId("book-thin-count")).ToHaveCountAsync(0);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task TheGmRewritesTheWholeBookAsTheBook_PricedFirst_ReviewedChapterByChapter()
    {
        // Long enough that a diff of the whole chapter gives up on precision, as it did on the real run (one change for the chapter).
        static string Long(string who) => string.Join(' ', Enumerable.Range(0, 120).Select(i => who + "word" + i));
        const string password = "Correct-Horse-1";
        var dmId = "bshape-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var model = new BookAiPanelE2ETests.FakeModelServer();
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await _app.SeedActorsAsync([
            new Codex.Web.TestSeedActor
            {
                Id = "bshape-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Visibility = Codex.Runtime.ActorVisibility.Known,
                Biography = "Keeps the lighthouse on the point. REWRITE_WHOLE " + Long("vera") + "\n\n:::dm\nCANARY_SHAPE_SECRET\n:::"
            },
            new Codex.Web.TestSeedActor
            {
                Id = "bshape-oren-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Oren", Visibility = Codex.Runtime.ActorVisibility.Known,
                Biography = "Rows out to the lighthouse at dusk. REWRITE_WHOLE " + Long("oren")
            }]);

        await E2EHelpers.GotoInteractiveAsync(dm, "/settings/ai");
        await dm.GetByTestId("ai-add-provider").ClickAsync();
        await E2EHelpers.PickAiServiceAsync(dm, "custom", "Custom (OpenAI-compatible)");
        await dm.GetByTestId("ai-name").FillAsync("Fake model");
        await dm.GetByTestId("ai-url").FillAsync(model.Url);
        await dm.GetByTestId("ai-model").FillAsync("fake-model");
        await dm.GetByTestId("ai-price-in").FillAsync("1");
        await dm.GetByTestId("ai-price-out").FillAsync("2");
        await dm.GetByTestId("ai-price-label").FillAsync("USD");
        await dm.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("ai-provider-list")).ToContainTextAsync("Fake model", new() { Timeout = 30_000 });

        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        await Assertions.Expect(dm.GetByTestId("book-page")).ToBeVisibleAsync();
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "Rows out to the lighthouse" })).ToHaveCountAsync(1, new() { Timeout = 30_000 });

        // The cost of the whole book first; nothing is sent.
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-shape-book");
        await dm.GetByTestId("book-draft-shape-book").ClickAsync();
        var confirm = dm.GetByTestId("book-draft-shape-confirm");
        await Assertions.Expect(confirm).ToContainTextAsync("fake-model");
        await Assertions.Expect(dm.GetByTestId("book-draft-shape-cost")).ToContainTextAsync("USD");
        lock (model.Requests) Assert.Empty(model.Requests);
        await dm.GetByTestId("book-draft-shape-start").ClickAsync();

        // The cast chapter, entry by entry: its two entries changed, reviewed before anything else is sent.
        var review = dm.GetByTestId("book-draft-review");
        await Assertions.Expect(review).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(dm.GetByTestId("book-draft-shape-progress")).ToContainTextAsync("Chapter");
        // Every line rewritten, and still one change per entry: each can be accepted or rejected on its own.
        await Assertions.Expect(dm.GetByTestId("book-draft-review-left")).ToContainTextAsync("2");
        int sentForCast;
        lock (model.Requests)
        {
            sentForCast = model.Requests.Count;
            // Each entry is its own passage (the text around it is sent to read only).
            static string Last(string body) => System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString() ?? "";
            static string Passage(string r) => r[(r.IndexOf("<passage>", StringComparison.Ordinal) + 9)..r.IndexOf("</passage>", StringComparison.Ordinal)];
            var passages = model.Requests.Select(Last).Where(r => r.Contains("<passage>", StringComparison.Ordinal)).Select(Passage).ToList();
            Assert.Contains(passages, p => p.Contains("Keeps the lighthouse") && !p.Contains("Rows out"));
            Assert.Contains(passages, p => p.Contains("Rows out") && !p.Contains("Keeps the lighthouse"));
            Assert.All(model.Requests, r => Assert.DoesNotContain("CANARY_SHAPE_SECRET", r));
            Assert.All(model.Requests, r => Assert.Contains("players' edition", r));
        }

        // Oren's change rejected, Vera's accepted: only Vera's entry is rewritten.
        var code = dm.GetByTestId("book-draft-review-code");
        await code.GetByRole(AriaRole.Button, new() { Name = "Reject" }).First.ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-review-left")).ToContainTextAsync("1");
        await dm.GetByTestId("book-draft-review-all").ClickAsync();
        // The rest of the book runs on; chapters with nothing to change are not offered for review, and the run ends.
        await Assertions.Expect(dm.GetByTestId("book-draft-ai-note")).ToContainTextAsync("whole book", new() { Timeout = 60_000 });
        await Assertions.Expect(review).ToBeHiddenAsync();
        // One entry kept as it was, the other rewritten (which is which follows the chapter's order).
        var kept = await dm.Locator(".cm-content").InnerTextAsync();
        Assert.True(kept.Contains("Rows out to the lighthouse at dusk.") ^ kept.Contains("Keeps the lighthouse on the point."), kept);
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        lock (model.Requests)
        {
            Assert.True(model.Requests.Count >= sentForCast);
            Assert.All(model.Requests, r => Assert.DoesNotContain("CANARY_SHAPE_SECRET", r));
        }

        Assert.Empty(pageErrors);
    }

    /// <summary>
    /// "Bring up to date" (docs/BOOK_EXPORT.md 41.18) in a real browser with a local fake model: the GM edits two entries, the campaign then
    /// changes one of them and adds another; the merge says what it will do and cost, sends only the entry both changed (never its secret), opens
    /// the review, and keeping it saves the merge with its new base: the notice goes, the editor takes typing, and Undo brings the notice back.
    /// </summary>
    [Fact]
    public async Task TheGmBringsAnEditedChapterUpToDate_OnlyTheConflictGoesToTheModel_AndUndoBringsTheNoticeBack()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bmg-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var model = new BookAiPanelE2ETests.FakeModelServer();
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        var veraId = "bmg-vera-" + Guid.NewGuid();
        Codex.Web.TestSeedActor Vera(string bio) => new()
        {
            Id = veraId, CampaignId = campaignId, Name = "Vera", Visibility = Codex.Runtime.ActorVisibility.Known,
            Biography = bio + "\n\nHer log is kept dry.\n\n:::dm\nCANARY_MERGE_SECRET\n:::"
        };
        await _app.SeedActorsAsync([
            Vera("Keeps the lighthouse on the point."),
            new Codex.Web.TestSeedActor { Id = "bmg-tom-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Tomas", Visibility = Codex.Runtime.ActorVisibility.Known, Biography = "Tom mends nets." }
        ]);

        await E2EHelpers.GotoInteractiveAsync(dm, "/settings/ai");
        await dm.GetByTestId("ai-add-provider").ClickAsync();
        await E2EHelpers.PickAiServiceAsync(dm, "custom", "Custom (OpenAI-compatible)");
        await dm.GetByTestId("ai-name").FillAsync("Fake model");
        await dm.GetByTestId("ai-url").FillAsync(model.Url);
        await dm.GetByTestId("ai-model").FillAsync("fake-model");
        await dm.GetByTestId("ai-price-in").FillAsync("1");
        await dm.GetByTestId("ai-price-out").FillAsync("2");
        await dm.GetByTestId("ai-price-label").FillAsync("USD");
        await dm.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("ai-provider-list")).ToContainTextAsync("Fake model", new() { Timeout = 30_000 });

        // The GM edits Vera's line and Tom's.
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await Assertions.Expect(dm.GetByTestId("book-page")).ToBeVisibleAsync();
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        foreach (var (line, words) in new[] { ("Keeps the lighthouse", " PUBLIC_GM_WORDS"), ("Tom mends nets", " PUBLIC_GM_TOM") })
        {
            await dm.Locator(".cm-line", new() { HasText = line }).ClickAsync();
            await dm.Keyboard.PressAsync("End");
            await dm.Keyboard.TypeAsync(words);
        }

        // Typing is handed to the server a moment after it stops (and a page left sooner loses it): wait for the chapter to say it is edited.
        await Assertions.Expect(dm.Locator("[data-testid=book-draft-chapter][data-section=cast] .book-draft-badge-edited")).ToBeVisibleAsync(new() { Timeout = 15_000 });
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved", new() { Timeout = 15_000 });

        // The campaign changes Vera's biography and gains Ann.
        await _app.SeedActorsAsync([
            Vera("Keeps the lighthouse on the far point."),
            new Codex.Web.TestSeedActor { Id = "bmg-ann-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Ann", Visibility = Codex.Runtime.ActorVisibility.Known, Biography = "PUBLIC_ANN sells fish." }
        ]);
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await dm.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-stale")).ToBeVisibleAsync();

        // The pre-flight: what the merge does, and that one entry goes to the model at a price; nothing sent yet.
        await dm.GetByTestId("book-draft-merge").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-merge-conflicts")).ToContainTextAsync("1");
        await Assertions.Expect(dm.GetByTestId("book-draft-merge-confirm")).ToContainTextAsync("fake-model");
        await Assertions.Expect(dm.GetByTestId("book-draft-merge-cost")).ToContainTextAsync("USD");
        lock (model.Requests) Assert.Empty(model.Requests);
        await dm.GetByTestId("book-draft-merge-ai").ClickAsync();

        var review = dm.GetByTestId("book-draft-review");
        await Assertions.Expect(review).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(review).ToContainTextAsync("campaign");
        lock (model.Requests)
        {
            var sent = Assert.Single(model.Requests);
            Assert.Contains("PUBLIC_GM_WORDS", sent);
            Assert.DoesNotContain("CANARY_MERGE_SECRET", sent);
            // Only the conflict: Tom's entry (the GM's alone) and Ann's (the campaign's alone) are merged by the code.
            Assert.DoesNotContain("PUBLIC_GM_TOM", sent);
            Assert.DoesNotContain("PUBLIC_ANN", sent);
        }

        await dm.GetByTestId("book-draft-review-all").ClickAsync();
        await Assertions.Expect(review).ToBeHiddenAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-stale")).ToBeHiddenAsync();
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "on the far point. PUBLIC_GM_WORDS" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "PUBLIC_GM_TOM" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "PUBLIC_ANN" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "CANARY_MERGE_SECRET" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-ai-note")).ToContainTextAsync("up to date");
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "PUBLIC_ANN" })).ToHaveCountAsync(1);

        // The editor takes typing again, and its own undo history does not hold the merge.
        await dm.Locator(".cm-line", new() { HasText = "PUBLIC_GM_TOM" }).ClickAsync();
        await dm.Keyboard.PressAsync("End");
        await dm.Keyboard.TypeAsync(" PUBLIC_TYPED");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "PUBLIC_TYPED" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved", new() { Timeout = 15_000 });

        // Undo takes the merge back with its base: the notice returns.
        await dm.GetByTestId("book-draft-undo").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-stale")).ToBeVisibleAsync();
        await Assertions.Expect(dm.Locator(".cm-line", new() { HasText = "PUBLIC_ANN" })).ToHaveCountAsync(0);
        Assert.Empty(pageErrors);
    }

    /// <summary>
    /// The editor's layout (docs/BOOK_EXPORT.md 41.17): the chapters and the preview fold to a strip and open again, what is open is remembered
    /// when the editor is opened again, a folded preview is still drawn (the editor still measures it), the panel's tabs move with the arrow
    /// keys, and Start over is behind More.
    /// </summary>
    [Fact]
    public async Task TheEditorsPanesFoldAndAreRemembered_TheFoldedPreviewStillDraws_AndThePanelTabsTakeTheArrowKeys()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bly-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        var dialog = dm.GetByTestId("book-page");
        await Assertions.Expect(dialog).ToBeVisibleAsync();

        // Both side panes fold to a strip; the chapter list is gone, the Markdown stays.
        await dm.GetByTestId("book-draft-pane-chapters-toggle").ClickAsync();
        await dm.GetByTestId("book-draft-pane-preview-toggle").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-chapters")).ToHaveCountAsync(0);
        await Assertions.Expect(dm.GetByTestId("book-draft-pane-chapters-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(dm.GetByTestId("book-draft-pane-preview-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(dm.GetByTestId("book-draft-code")).ToBeVisibleAsync();

        // Typing still draws the folded preview: it is laid out off the screen, so the editor can measure it.
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\nPUBLIC_FOLDED_LINE\n");
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(preview.Locator(".page", new() { HasText = "PUBLIC_FOLDED_LINE" })).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");

        // The panel's tabs: the arrow keys move between them, and the open one shows its content.
        await dm.GetByTestId("book-draft-tab-ai").FocusAsync();
        await dm.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-art")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-art")).ToBeFocusedAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-art")).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-ai")).ToBeHiddenAsync();
        await dm.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-problems")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(dm.GetByTestId("book-draft-fit-report")).ToBeVisibleAsync();
        await dm.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(dm.GetByTestId("book-cheats")).ToBeVisibleAsync();
        // (The focus comes after the content: until it has moved here, Problems still holds it, and the wait below would pass before the key lands.)
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-cheats")).ToBeFocusedAsync();
        await dm.Keyboard.PressAsync("ArrowLeft");
        // (Waited for: the Cheat sheet tab is remembered too now, so leaving before this lands would open on it.)
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-problems")).ToBeFocusedAsync();

        // Opened again after the page is loaded again, the editor is as it was left: the layout is kept in this browser.
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-pane-chapters-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(dm.GetByTestId("book-draft-tab-problems")).ToHaveAttributeAsync("aria-selected", "true");
        await dm.GetByTestId("book-draft-pane-chapters-toggle").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-chapters")).ToBeVisibleAsync();

        // Start over is behind More, and still asks first.
        await Assertions.Expect(dm.GetByTestId("book-draft-start-over")).ToHaveCountAsync(0);
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-start-over");
        await dm.GetByTestId("book-draft-start-over").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-start-over-yes")).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-start-over")).ToHaveCountAsync(0);
        Assert.Empty(pageErrors);
    }

    [Fact]
    public async Task WhatIsTypedWhileAnotherThemeOpens_StaysInTheBook()
    {
        const string password = "Correct-Horse-1";
        var dmId = "btt-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        // Every word the GM saw in the editor, whichever editor it was: each theme opens a new one.
        await dm.EvaluateAsync("""
            () => {
                window.seenWords = new Set();
                new MutationObserver(() => { for (const w of document.querySelector('.cm-content')?.textContent.match(/W\d{3}(?=\.)/g) ?? []) window.seenWords.add(w); })
                    .observe(document.body, { childList: true, subtree: true, characterData: true });
                const theme = document.querySelector('[data-testid=book-draft-theme]');
                theme.value = 'plain';
                theme.dispatchEvent(new Event('change', { bubbles: true }));
            }
            """);
        await dm.Keyboard.TypeAsync(string.Concat(Enumerable.Range(1, 80).Select(i => $" W{i:000}.")), new() { Delay = 5 });
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator("body.theme-plain")).ToHaveCountAsync(1);
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        await Assertions.Expect(dm.Locator("[data-unsaved]")).ToBeHiddenAsync();

        var seen = await dm.EvaluateAsync<string[]>("() => [...window.seenWords]");
        Assert.NotEmpty(seen);
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        // (The editor draws only the lines in view, and the words are at the end.)
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await Assertions.Expect(dm.Locator(".cm-content")).ToContainTextAsync(seen[0]);
        var kept = await dm.Locator(".cm-content").TextContentAsync() ?? "";
        Assert.True(seen.All(kept.Contains), $"typed and seen: {string.Join(' ', seen)}\nkept: {kept}");
    }

    [Fact]
    public async Task AnEditedBook_IsLaidOutAnotherWay_AndBackAsTheCampaigns_WithItsWords()
    {
        const string password = "Correct-Horse-1";
        var dmId = "blt-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await dm.Locator(".cm-content").ClickAsync();
        await dm.Keyboard.PressAsync("ControlOrMeta+End");
        await dm.Keyboard.TypeAsync("\nPUBLIC_GM_WORDS\n");
        await Assertions.Expect(dm.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");

        var layout = dm.GetByTestId("book-draft-template");
        var note = dm.GetByTestId("book-draft-template-note");
        await Assertions.Expect(layout).ToHaveValueAsync("");
        foreach (var chosen in new[] { "classic", "" })
        {
            await layout.SelectOptionAsync(chosen);
            await Assertions.Expect(note).ToBeVisibleAsync();
            await Assertions.Expect(layout).ToHaveValueAsync(chosen);
            await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".page", new() { HasText = "PUBLIC_GM_WORDS" })).ToHaveCountAsync(1);
            await note.GetByRole(AriaRole.Button).ClickAsync();
            await Assertions.Expect(note).ToHaveCountAsync(0);
        }
    }

    [Fact]
    public async Task AChapterWrittenInTheWiki_IsAChapterOfTheBook()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bch-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        async Task WriteAsync(string title, string kind, string body, Func<Task>? more = null)
        {
            await E2EHelpers.GotoInteractiveAsync(dm, $"/campaigns/{campaignId}/wiki/new");
            await dm.GetByTestId("wiki-kind-select").SelectOptionAsync(kind);
            await dm.GetByTestId("wiki-title").FillAsync(title);
            await dm.Locator("#wiki-body").FillAsync(body);
            if (more != null) await more();
            await dm.GetByTestId("wiki-save").ClickAsync();
            await Assertions.Expect(dm.GetByTestId("wiki-page-title")).ToHaveTextAsync(title);
        }

        var contents = dm.GetByTestId("chapter-contents").GetByRole(AriaRole.Listitem);
        await WriteAsync("Silence the Bell", "Quest", "Find who rings it.");
        await WriteAsync("Low Water", "Chapter", "The tide goes out.");
        await WriteAsync("The Bell Below", "Chapter", "The bell has rung three nights running.", async () =>
        {
            await dm.GetByTestId("chapter-order").SelectOptionAsync("0");
            await dm.GetByTestId("chapter-level-from").FillAsync("3");
            await dm.GetByTestId("chapter-level-to").FillAsync("4");
            await dm.GetByTestId("chapter-add").SelectOptionAsync(new SelectOptionValue { Label = "Silence the Bell" });
            await dm.GetByTestId("chapter-add-button").ClickAsync();
            await Assertions.Expect(contents).ToHaveCountAsync(1);
            // Taken out, the list to choose from has the focus and the quest again.
            await contents.GetByRole(AriaRole.Button).ClickAsync();
            await Assertions.Expect(contents).ToHaveCountAsync(0);
            await Assertions.Expect(dm.GetByTestId("chapter-add")).ToBeFocusedAsync();
            await dm.GetByTestId("chapter-add").SelectOptionAsync(new SelectOptionValue { Label = "Silence the Bell" });
            await dm.GetByTestId("chapter-add-button").ClickAsync();
            await dm.GetByTestId("chapter-leads").GetByLabel("Low Water").CheckAsync();
        });
        var view = dm.GetByTestId("chapter-view");
        await Assertions.Expect(view.GetByTestId("chapter-view-levels")).ToContainTextAsync("3–4");
        await Assertions.Expect(view.GetByRole(AriaRole.Link)).ToHaveTextAsync(["Silence the Bell", "Low Water"]);

        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".chapter h1")).ToHaveTextAsync(["Introduction", "Chapter 1: The Bell Below", "Chapter 2: Low Water"]);
        await Assertions.Expect(dm.FrameLocator("[data-testid=book-draft-preview]").Locator(".glance").First).ToContainTextAsync("Silence the Bell");
    }

    [Fact]
    public async Task AQuestGivenClues_IsAMysteryInTheBook()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bmy-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        async Task StartAsync(string title, string kind, string body)
        {
            await E2EHelpers.GotoInteractiveAsync(dm, $"/campaigns/{campaignId}/wiki/new");
            await dm.GetByTestId("wiki-kind-select").SelectOptionAsync(kind);
            await dm.GetByTestId("wiki-title").FillAsync(title);
            await dm.Locator("#wiki-body").FillAsync(body);
        }

        await StartAsync("Brother Pike", "Person", "Prays for them.");
        await dm.GetByTestId("wiki-save").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("wiki-page-title")).ToHaveTextAsync("Brother Pike");

        // The focus goes to each row as it is added, and Enter in one neither saves the page nor leaves it.
        await StartAsync("The Fifth Diver", "Quest", "Four divers are missing.");
        await dm.GetByTestId("mystery-toggle").ClickAsync();
        await dm.GetByTestId("mystery-add-conclusion").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("mystery-conclusion-text")).ToBeFocusedAsync();
        await dm.Keyboard.TypeAsync("There was a fifth diver");
        await dm.GetByTestId("mystery-clue-text").FillAsync("Five hooks, four coats");
        await dm.Keyboard.PressAsync("Enter");
        await dm.GetByTestId("mystery-clue-where").SelectOptionAsync(new SelectOptionValue { Label = "Brother Pike" });
        await Assertions.Expect(dm.GetByTestId("mystery-few")).ToContainTextAsync("One clue so far.");
        await dm.GetByTestId("mystery-add-clue").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("mystery-clue-text").Nth(1)).ToBeFocusedAsync();
        await dm.GetByTestId("mystery-add-suspect").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("mystery-suspect-who")).ToBeFocusedAsync();
        await dm.GetByTestId("mystery-suspect-who").SelectOptionAsync(new SelectOptionValue { Label = "Brother Pike" });
        await dm.GetByTestId("mystery-suspect-truth").FillAsync("Wants the clapper");
        await dm.GetByTestId("wiki-save").ClickAsync();
        var view = dm.GetByTestId("mystery-view");
        await Assertions.Expect(view).ToContainTextAsync("Five hooks, four coats");
        await Assertions.Expect(view.GetByRole(AriaRole.Link)).ToHaveTextAsync(["Brother Pike", "Brother Pike"]);

        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await dm.GetByTestId("book-draft-template").SelectOptionAsync("investigation");
        var book = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(book.Locator(".chapter h1")).ToHaveTextAsync(["Introduction", "The Fifth Diver", "Compendium"]);
        await Assertions.Expect(book.Locator(".glance.clues")).ToHaveCountAsync(2);
        await Assertions.Expect(book.Locator(".note")).ToContainTextAsync("Five hooks, four coats");
    }

    [Fact]
    public async Task AFactionGivenPeopleAndTies_OpensTheIntrigue()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bfa-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        async Task StartAsync(string title, string kind, string body)
        {
            await E2EHelpers.GotoInteractiveAsync(dm, $"/campaigns/{campaignId}/wiki/new");
            await dm.GetByTestId("wiki-kind-select").SelectOptionAsync(kind);
            await dm.GetByTestId("wiki-title").FillAsync(title);
            await dm.Locator("#wiki-body").FillAsync(body);
        }

        foreach (var (title, kind, body) in new[] { ("Brother Pike", "Person", "Prays for them."), ("The Watch", "Faction", "Keeps the peace.") })
        {
            await StartAsync(title, kind, body);
            await dm.GetByTestId("wiki-save").ClickAsync();
            await Assertions.Expect(dm.GetByTestId("wiki-page-title")).ToHaveTextAsync(title);
        }

        // The focus goes to each row as it is added, and Enter in one neither saves the page nor leaves it.
        await StartAsync("Harbour Guild", "Faction", "Runs the docks.");
        await dm.GetByTestId("faction-toggle").ClickAsync();
        await dm.GetByLabel("Wants", new PageGetByLabelOptions { Exact = true }).FillAsync("The tolls");
        await dm.Keyboard.PressAsync("Enter");
        await dm.GetByTestId("faction-add-person").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("faction-person-who")).ToBeFocusedAsync();
        await dm.GetByTestId("faction-person-who").SelectOptionAsync(new SelectOptionValue { Label = "Brother Pike" });
        await dm.GetByTestId("faction-person-role").FillAsync("Chaplain");
        await dm.GetByTestId("faction-add-tie").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("faction-tie-with")).ToBeFocusedAsync();
        await dm.GetByTestId("faction-tie-with").SelectOptionAsync(new SelectOptionValue { Label = "The Watch" });
        await dm.GetByTestId("faction-tie-holds").FillAsync("The forged ledger");
        await dm.GetByTestId("wiki-save").ClickAsync();
        var view = dm.GetByTestId("faction-view");
        await Assertions.Expect(view).ToContainTextAsync("The tolls");
        await Assertions.Expect(view.GetByRole(AriaRole.Link)).ToHaveTextAsync(["Brother Pike", "The Watch"]);

        await E2EHelpers.OpenBookAsync(dm, campaignId, "dm");
        await dm.GetByTestId("book-draft-template").SelectOptionAsync("intrigue");
        var book = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(book.Locator(".chapter h1")).ToHaveTextAsync(["Factions"]);
        await Assertions.Expect(book.Locator(".glance.clues")).ToHaveCountAsync(2);
        await Assertions.Expect(book.Locator(".note")).ToContainTextAsync("The forged ledger");
    }

    [Fact]
    public async Task ATabThatOnlyLooksAtAChapter_NeverSavesIt_SoAnotherTabsEditIsNotAConflict()
    {
        const string password = "Correct-Horse-1";
        var dmId = "bdt-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var a = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(a, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(a, "Two Tabs");
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor { Id = "bdt-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "Vera", Biography = "Keeps the lighthouse.", Visibility = Codex.Runtime.ActorVisibility.Known }]);

        async Task OpenAsync(IPage page)
        {
            await E2EHelpers.OpenBookAsync(page, campaignId, "party");
            await Assertions.Expect(page.FrameLocator("[data-testid=book-draft-preview]").Locator(".page").First).ToBeVisibleAsync();
        }

        await OpenAsync(a);
        var b = await context.NewPageAsync();
        await OpenAsync(b);

        // Tab B edits Cast and saves it.
        await b.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await Assertions.Expect(b.Locator(".cm-content")).ToContainTextAsync("Keeps the lighthouse"); // the editor has the chapter before anything is typed
        await b.Locator(".cm-content").ClickAsync();
        await b.Keyboard.PressAsync("ControlOrMeta+End");
        await b.Keyboard.TypeAsync("\nPUBLIC_TAB_B\n");
        await Assertions.Expect(b.Locator("[data-testid=book-draft-chapter][data-section=cast] .book-draft-badge-edited")).ToBeVisibleAsync();
        await Assertions.Expect(b.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");

        // Tab A only looks: Cast, the stylesheet, the front pages, then closes. Nothing it showed was typed, so nothing is saved or refused.
        await a.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await a.GetByTestId("book-draft-css").ClickAsync();
        await a.Locator("[data-testid=book-draft-chapter][data-section=front]").ClickAsync();
        await a.WaitForTimeoutAsync(1500);
        await Assertions.Expect(a.GetByTestId("book-draft-save-state")).ToHaveTextAsync("Saved");
        await E2EHelpers.OpenBookAsync(a, campaignId, "party");

        // B's line is still the chapter's.
        await a.Locator("[data-testid=book-draft-chapter][data-section=cast]").ClickAsync();
        await Assertions.Expect(a.Locator(".cm-content")).ToContainTextAsync("PUBLIC_TAB_B");
    }

    /// <summary>
    /// The theme wizard (docs/BOOK_EXPORT.md 41.22) on a Hebrew party draft: a pasted theme whose faces have Latin letters only is measured, a
    /// stand-in is proposed for each of its families for Hebrew, the sample pages draw under it, and once kept it is the draft's theme, the
    /// preview carries its stand-ins, it prints, and the wizard lists it. The pasted sheet is far over a message's 32 KB (its faces are written
    /// in), as a real one often is.
    /// </summary>
    [Fact]
    public async Task ThePastedThemesLatinFaces_GetHebrewStandIns_AndTheThemeIsKeptAndPrints()
    {
        const string password = "Correct-Horse-1";
        var dmId = "btw-dm-" + Guid.NewGuid();
        await _app.SeedUserAsync(dmId, "dm_" + dmId, password, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var dm = await context.NewPageAsync();
        var pageErrors = new List<string>();
        dm.PageError += (_, e) => pageErrors.Add(e);
        await E2EHelpers.LoginAsync(dm, "dm_" + dmId, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(dm, "Saltmere Chronicle");
        await _app.SeedActorsAsync([new Codex.Web.TestSeedActor
        {
            Id = "btw-vera-" + Guid.NewGuid(), CampaignId = campaignId, Name = "ורה הולוויי", Visibility = Codex.Runtime.ActorVisibility.Known,
            Biography = "ורה שומרת על המגדלור של גרייווטר."
        }]);
        await E2EHelpers.OpenBookAsync(dm, campaignId, "party");
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-language-he");
        await dm.GetByTestId("book-draft-language-he").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-draft-chapters")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        // The preview draws its pages again in Hebrew: as slow as the first draw, so the same 30 s.
        await Assertions.Expect(dm.GetByTestId("book-page")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(dm.GetByTestId("book-homebrewery-credit").Locator("a[href='https://homebrewery.naturalcrit.com/']")).ToBeVisibleAsync();

        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-theme-wizard");
        await dm.GetByTestId("book-draft-theme-wizard").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-theme-wizard")).ToBeVisibleAsync();
        await dm.GetByTestId("book-theme-name").FillAsync("Saltmere vellum");
        // The theme's faces as data, read from the app's own bundled files (no address outside the test is fetched).
        await dm.EvaluateAsync(@"async () => {
            const b64 = async u => { const a = new Uint8Array(await (await fetch(u)).arrayBuffer()); let s = ''; for (let i = 0; i < a.length; i += 8192) s += String.fromCharCode(...a.subarray(i, i + 8192)); return btoa(s); };
            const text = await b64('/fonts/im-fell-english/im-fell-english-latin-400-normal.woff2'), titles = await b64('/fonts/pirata-one/pirata-one-latin-400-normal.woff2');
            document.querySelector('[data-testid=book-theme-css]').value =
                `@font-face { font-family: 'Saltmere Text'; src: url(data:font/woff2;base64,${text}) format('woff2'); }\n` +
                `@font-face { font-family: 'Saltmere Titles'; src: url(data:font/woff2;base64,${titles}) format('woff2'); }\n` +
                `.page { font-family: 'Saltmere Text', serif; } .page :is(h1, h2, h3) { font-family: 'Saltmere Titles', serif; }`; }");
        await dm.GetByTestId("book-theme-homebrewery").UncheckAsync();
        await dm.GetByTestId("book-theme-next").ClickAsync();

        var hebrew = dm.Locator("[data-testid=book-theme-language][data-language=he]");
        await Assertions.Expect(hebrew.Locator("[data-testid=book-theme-standin]")).ToHaveCountAsync(2);
        await Assertions.Expect(hebrew.Locator("[data-testid=book-theme-standin][data-family='Saltmere Text']")).ToHaveValueAsync("he-david");
        await Assertions.Expect(hebrew.Locator("[data-testid=book-theme-standin][data-family='Saltmere Titles']")).ToHaveValueAsync("he-frank-ruhl-black");
        await Assertions.Expect(hebrew.GetByTestId("book-theme-language-on")).ToBeCheckedAsync();
        await Assertions.Expect(dm.Locator("[data-testid=book-theme-language][data-language=en] [data-testid=book-theme-covered]")).ToBeVisibleAsync();

        await dm.GetByTestId("book-theme-preview-next").ClickAsync();
        var sample = dm.FrameLocator("[data-testid=book-theme-preview]");
        await Assertions.Expect(sample.Locator(".page", new() { HasText = "ורה הולוויי" }).First).ToBeVisibleAsync();
        await Assertions.Expect(dm.GetByTestId("book-theme-letters")).ToHaveCountAsync(0);
        await dm.GetByTestId("book-theme-save").ClickAsync();

        await Assertions.Expect(dm.GetByTestId("book-theme-wizard")).ToHaveCountAsync(0);
        await Assertions.Expect(dm.GetByTestId("book-draft-theme")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("^custom:[0-9a-f]{32}$"));
        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-homebrewery");
        await Assertions.Expect(dm.GetByTestId("book-draft-homebrewery")).ToHaveAttributeAsync("aria-checked", "false");
        await dm.GetByTestId("book-draft-more").ClickAsync();
        var preview = dm.FrameLocator("[data-testid=book-draft-preview]");
        await Assertions.Expect(preview.Locator("style#theme")).ToHaveCountAsync(1);
        Assert.Contains("Stand-ins for this book", await dm.FrameLocator("[data-testid=book-draft-preview]").Locator("style#theme").TextContentAsync() ?? "");
        var pdf = await context.APIRequest.GetAsync($"{_app.BaseUrl}/campaigns/{campaignId}/book-file/party/draft/he/pdf");
        Assert.Equal(200, pdf.Status);

        await E2EHelpers.OpenBookMenuAsync(dm, "book-draft-theme-wizard");
        await dm.GetByTestId("book-draft-theme-wizard").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("book-theme-item")).ToContainTextAsync("Saltmere vellum");
        Assert.Empty(pageErrors);
    }
}
