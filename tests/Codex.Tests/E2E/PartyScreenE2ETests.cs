using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Codex.Runtime;
using Codex.Web;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// The GM's party view (Cast, "The party"): the characters with their histories, a page written from a card, and the world builder started from it. A player who
/// types the address gets the cast. The world builder's first message from a starter address keeps its chat on show.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class PartyScreenE2ETests(AppFixture app) : IClassFixture<AppFixture>
{
    [Fact]
    public async Task TheGm_ReadsTheParty_WritesAPageFromACard_AndBuildsAroundThem_Async()
    {
        const string password = "Correct-Horse-1";
        var run = Guid.NewGuid().ToString("N")[..12];
        await app.SeedUserAsync("gm-" + run, "gm_" + run, password, "Player");
        await app.SeedUserAsync("pl-" + run, "pl_" + run, password, "Player");
        await using var model = new StreamingModel();
        await using var gmContext = await app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = app.BaseUrl });
        await using var playerContext = await app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = app.BaseUrl });
        var gm = await gmContext.NewPageAsync();
        var player = await playerContext.NewPageAsync();
        await E2EHelpers.LoginAsync(gm, "gm_" + run, password);
        await E2EHelpers.LoginAsync(player, "pl_" + run, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(gm, "Party Screen", "srd5e");
        await E2EHelpers.JoinAsync(player, await E2EHelpers.ReadInviteLinkAsync(gm, campaignId));
        var party = $"/campaigns/{campaignId}/cast/party";

        await E2EHelpers.GotoInteractiveAsync(gm, party);
        await Assertions.Expect(gm.GetByTestId("party-empty")).ToBeVisibleAsync();

        await app.SeedActorsAsync(new[]
        {
            new TestSeedActor
            {
                Id = "bram-" + run, CampaignId = campaignId, Name = "Bram Quickfoot", Kind = ActorKind.PlayerCharacter, Hp = 10, HpMax = 10
            },
            new TestSeedActor
            {
                Id = "aria-" + run, CampaignId = campaignId, Name = "Aria Stonehelm", Kind = ActorKind.PlayerCharacter, OwnerUserId = "pl-" + run, Hp = 10, HpMax = 10,
                Biography = "Her brother vanished from the garrison.", Sheet = new Dictionary<string, object> { ["str"] = 17, ["dex"] = 12, ["level"] = 3 }
            }
        });
        await E2EHelpers.GoToSectionAsync(gm, campaignId, "cast");
        await gm.GetByTestId("cast-view-party").ClickAsync();
        var card = gm.Locator($"[data-testid=party-card][data-actor-id='aria-{run}']");
        var other = gm.Locator($"[data-testid=party-card][data-actor-id='bram-{run}']");
        await Assertions.Expect(card.GetByTestId("party-history")).ToContainTextAsync("vanished from the garrison");
        await Assertions.Expect(card.GetByTestId("party-attributes")).ToContainTextAsync("17 (+3)");
        await Assertions.Expect(card.GetByTestId("party-facts")).ToContainTextAsync("pl_" + run);
        await Assertions.Expect(card.GetByTestId("party-gap")).ToBeVisibleAsync();
        // Without a model set up nothing offers one.
        await Assertions.Expect(gm.GetByTestId("party-build")).ToHaveCountAsync(0);
        await Assertions.Expect(gm.GetByTestId("party-build-one")).ToHaveCountAsync(0);
        Assert.Empty(await E2EHelpers.UnlabelledControlsAsync(gm));

        // A page is written beside the cards, starting with the character's mention; a card's Mention puts another one in at the caret.
        await gm.SetViewportSizeAsync(1280, 800);
        await card.GetByTestId("party-write").ClickAsync();
        var title = gm.GetByTestId("wiki-title");
        var text = gm.Locator("#wiki-body");
        await Assertions.Expect(title).ToBeFocusedAsync();
        await Assertions.Expect(text).ToHaveValueAsync("@Aria Stonehelm ");
        await Assertions.Expect(gm.GetByTestId("party-card").First).ToContainTextAsync("Aria Stonehelm");
        // Each side scrolls by itself: at the end of the cards the page being written has not moved.
        await card.HoverAsync();
        await gm.Mouse.WheelAsync(0, 4000);
        await Assertions.Expect(gm.GetByTestId("party-card").Last.GetByTestId("party-world")).ToBeInViewportAsync();
        await Assertions.Expect(title).ToBeInViewportAsync();
        Assert.Equal(0, await gm.EvaluateAsync<double>("() => window.scrollY + document.querySelector('.party-page').scrollTop"));
        await title.FillAsync("The Garrison");
        await other.GetByTestId("party-mention").ClickAsync();
        await Assertions.Expect(text).ToHaveValueAsync("@Aria Stonehelm @Bram Quickfoot ");
        Assert.Empty(await E2EHelpers.UnlabelledControlsAsync(gm));

        // On a phone one of the two shows at a time, and what was typed stays.
        await gm.SetViewportSizeAsync(390, 844);
        await Assertions.Expect(card).ToBeHiddenAsync();
        await gm.GetByTestId("party-pane-cards").ClickAsync();
        await Assertions.Expect(card).ToBeVisibleAsync();
        await Assertions.Expect(title).ToBeHiddenAsync();
        await gm.GetByTestId("party-pane-page").ClickAsync();
        await Assertions.Expect(title).ToHaveValueAsync("The Garrison");

        // Saving goes back to the cards, which have the page now, and to the button it started from.
        await gm.GetByTestId("wiki-save").ClickAsync();
        await Assertions.Expect(card.GetByTestId("party-pages")).ToContainTextAsync("The Garrison");
        await Assertions.Expect(other.GetByTestId("party-pages")).ToContainTextAsync("The Garrison");
        await Assertions.Expect(card.GetByTestId("party-write")).ToBeFocusedAsync();
        await Assertions.Expect(card.GetByTestId("party-gap")).ToHaveCountAsync(0);

        await E2EHelpers.GotoInteractiveAsync(player, party);
        await Assertions.Expect(player.GetByText("Aria Stonehelm").First).ToBeVisibleAsync();
        await Assertions.Expect(player.GetByTestId("party-card")).ToHaveCountAsync(0);
        await Assertions.Expect(player.GetByTestId("cast-view-party")).ToHaveCountAsync(0);

        await E2EHelpers.GotoInteractiveAsync(gm, "/settings/ai");
        await gm.GetByTestId("ai-add-provider").ClickAsync();
        await E2EHelpers.PickAiServiceAsync(gm, "custom", "Custom (OpenAI-compatible)");
        await gm.GetByTestId("ai-name").FillAsync("Scripted");
        await gm.GetByTestId("ai-url").FillAsync(model.Url);
        await gm.GetByTestId("ai-model").FillAsync("scripted");
        await gm.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("ai-provider-list")).ToContainTextAsync("Scripted");

        await gm.SetViewportSizeAsync(1280, 800);
        await E2EHelpers.GotoInteractiveAsync(gm, party);
        await card.GetByTestId("party-build-one").ClickAsync();
        var box = gm.GetByTestId("world-chat-input");
        await Assertions.Expect(box).ToHaveValueAsync(new Regex("Aria Stonehelm"));
        // The cards stay beside the conversation, and one of them adds its request to what the box holds.
        await Assertions.Expect(gm.GetByTestId("world-party").GetByTestId("party-card")).ToHaveCountAsync(2);
        await other.GetByTestId("world-party-build").ClickAsync();
        await Assertions.Expect(box).ToHaveValueAsync(new Regex("Aria Stonehelm[\\s\\S]*Bram Quickfoot"));
        await Assertions.Expect(box).ToBeFocusedAsync();
        await gm.GetByTestId("world-ledger-tab-proposal").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("world-proposal")).ToBeVisibleAsync();
        await Assertions.Expect(gm.GetByTestId("world-party")).ToHaveCountAsync(0);
        await gm.GetByTestId("world-ledger-tab-party").ClickAsync();
        await gm.GetByTestId("world-ledger-hide").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("world-party")).ToBeHiddenAsync();
        await gm.GetByTestId("world-ledger-rail").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("world-party")).ToBeVisibleAsync();
        await gm.GetByTestId("world-chat-send").ClickAsync();
        // The address moves on to the chat's own, and the chat stays on show with an empty box.
        await Assertions.Expect(gm).ToHaveURLAsync(new Regex(@"/build\?chat="));
        await Assertions.Expect(gm.GetByTestId("world-chat-log")).ToContainTextAsync(StreamingModel.Reply);
        await Assertions.Expect(box).ToHaveValueAsync(string.Empty);
    }

    /// <summary>A stand-in for an OpenAI-compatible server that streams the same short reply to everything.</summary>
    private sealed class StreamingModel : IAsyncDisposable
    {
        public const string Reply = "Shall I build the garrison?";

        private readonly HttpListener _listener = new();
        private readonly Task _loop;

        public StreamingModel()
        {
            using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Url = $"http://127.0.0.1:{port}/v1";
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _loop = Task.Run(ServeAsync);
        }

        public string Url { get; }

        private async Task ServeAsync()
        {
            const string head = """data: {"id":"r","object":"chat.completion.chunk","created":1,"model":"scripted","choices":[{"index":0,""";
            var stream = Encoding.UTF8.GetBytes($$$"""
                {{{head}}}"delta":{"role":"assistant","content":"{{{Reply}}}"},"finish_reason":null}]}

                {{{head}}}"delta":{},"finish_reason":"stop"}]}

                data: [DONE]


                """);
            try
            {
                while (_listener.IsListening)
                {
                    var context = await _listener.GetContextAsync();
                    await context.Request.InputStream.CopyToAsync(Stream.Null);
                    context.Response.ContentType = "text/event-stream";
                    await context.Response.OutputStream.WriteAsync(stream);
                    context.Response.Close();
                }
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // Stopping.
            }
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Close();
            await _loop;
        }
    }
}
