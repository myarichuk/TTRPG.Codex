using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>A new D&amp;D character built with the guide: a step says what it still asks for, and an unfinished character can be taken up again from its sheet.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class CharacterCreationE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public CharacterCreationE2ETests(AppFixture app) => _app = app;

    [Fact]
    public async Task Guide_WalksTheSteps_SavesTheCharacter_AndIsOfferedAgainWhileSomethingIsLeft()
    {
        const string password = "Correct-Horse-1";
        var id = "cc-" + Guid.NewGuid().ToString("N")[..12];
        await _app.SeedUserAsync(id, "u_" + id, password, "Player", "GameMaster");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "u_" + id, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Guided Campaign", "srd5e");
        // The GM's word: a note for whoever makes a character, and a class they recommend.
        await E2EHelpers.GoToSectionAsync(page, campaignId, "settings");
        await page.GetByTestId("settings-character-note").FillAsync("The party has no healer.");
        await page.GetByTestId("settings-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("settings-save-bar")).Not.ToContainTextAsync("Not saved yet");
        await page.GotoAsync($"/campaigns/{campaignId}/library/class/cleric");
        await page.GetByTestId("entry-word-recommend").ClickAsync();
        await page.GetByTestId("entry-word-reason").FillAsync("Heals.");
        await page.GetByTestId("entry-word-reason").BlurAsync();
        await Assertions.Expect(page.GetByTestId("library-results").GetByTestId("entry-word")).ToHaveCountAsync(1);
        await E2EHelpers.GoToSectionAsync(page, campaignId, "cast");

        await page.GetByTestId("create-character").ClickAsync();
        // The guide is for a player's character; a game master's dialog starts on an NPC, which has a sheet and no steps.
        await Assertions.Expect(page.GetByTestId("create-character-guided")).ToHaveCountAsync(0);
        await page.GetByTestId("create-character-kind").SelectOptionAsync("PlayerCharacter");
        await page.GetByTestId("create-character-name").FillAsync("Aria");
        await page.GetByTestId("create-character-guided").ClickAsync();

        var title = page.GetByTestId("guide-title");
        var left = page.GetByTestId("guide-left");
        var next = page.GetByTestId("guide-next");
        await Assertions.Expect(title).ToContainTextAsync("Class");
        await Assertions.Expect(title).ToBeFocusedAsync();
        await Assertions.Expect(page.GetByTestId("guide-gm-note")).ToContainTextAsync("The party has no healer.");
        await Assertions.Expect(page.Locator(".entry-card").First).ToContainTextAsync("Heals.");
        await page.GetByTestId("entry-pick-wizard").CheckAsync();
        await Assertions.Expect(left).ToContainTextAsync("Skill Proficiencies");

        // Nobody here has an AI model: the guide has no advice to offer and is whole without it.
        await Assertions.Expect(page.GetByTestId("advice-open")).ToHaveCountAsync(0);

        // What an answer points at is drawn by the page's own script: on an option, on a passage of the open text, and on the button of a step that is
        // not open. It stays through a redraw, and going to it picks nothing.
        await page.EvaluateAsync("""
            () => codex.creationMarks.set([
                { number: 1, step: "guide-step-1", key: "class", option: "fighter", reason: "Few rules." },
                { number: 2, step: "guide-step-1", key: "class", quote: "Hit Point Die: D6", reason: "Frail." },
                { number: 3, step: "guide-step-4", key: "int", reason: "Spells use it." }])
            """);
        var fighter = page.Locator("[data-option=fighter]");
        await Assertions.Expect(fighter).ToHaveAttributeAsync("data-mark", "1");
        await Assertions.Expect(page.GetByTestId("entry-pick-fighter")).ToHaveAttributeAsync("aria-description", "1: Few rules.");
        await Assertions.Expect(page.GetByTestId("guide-step-4")).ToHaveAttributeAsync("data-mark", "3");
        Assert.Equal("Hit Point Die: D6", await page.EvaluateAsync<string>("() => [...CSS.highlights.get('guide-quote')].join()"));
        await page.EvaluateAsync("() => codex.creationMarks.go(1)");
        await Assertions.Expect(page.GetByTestId("entry-pick-fighter")).ToBeFocusedAsync();
        await Assertions.Expect(page.GetByTestId("entry-pick-wizard")).ToBeCheckedAsync();

        await next.ClickAsync();
        await Assertions.Expect(title).ToContainTextAsync("Species");
        await Assertions.Expect(page.GetByTestId("guide-step-1")).ToHaveAttributeAsync("data-mark", "1, 2");
        await page.EvaluateAsync("() => codex.creationMarks.set([])");
        await Assertions.Expect(page.Locator("[data-mark]")).ToHaveCountAsync(0);
        await page.GetByTestId("entry-pick-dwarf").CheckAsync();
        await Assertions.Expect(left).ToHaveTextAsync(string.Empty);

        await next.ClickAsync();
        await page.GetByTestId("entry-pick-sage").CheckAsync();
        // The background leaves one origin feat, so it is already taken, and its own choices are what is left.
        await Assertions.Expect(left).ToContainTextAsync("Magic Initiate");
        Assert.Empty(await E2EHelpers.UnlabelledControlsAsync(page));

        await page.GetByTestId("guide-step-8").ClickAsync();
        // A broken rule is fixed in its step: the way there from the list of problems opens that step, not a tab the guide hides.
        await page.GetByTestId("guide-step-4").ClickAsync();
        var scores = page.Locator(".creation-guide .attr-box input");
        for (var i = 0; i < 4; i++) await scores.Nth(i).CommitAsync("15");
        await Assertions.Expect(left).ToContainTextAsync("36 of 27");
        await page.GetByTestId("guide-step-8").ClickAsync();
        await page.GetByTestId("rule-violations").ClickAsync();
        await page.GetByTestId("rule-show").First.ClickAsync();
        await Assertions.Expect(title).ToContainTextAsync("Abilities");
        await scores.Nth(3).CommitAsync("8");
        await Assertions.Expect(page.GetByTestId("rule-violations")).ToHaveCountAsync(0);
        await page.GetByTestId("guide-step-7").ClickAsync();
        await page.GetByTestId("sheet-biography").FillAsync("Ran lamp oil past the harbour watch.");

        await page.GetByTestId("guide-step-8").ClickAsync();
        await Assertions.Expect(page.GetByTestId("guide-review")).ToContainTextAsync("Magic Initiate");
        await page.GetByTestId("guide-finish").ClickAsync();

        await Assertions.Expect(page.GetByTestId("creation-guide")).ToHaveCountAsync(0);
        Assert.DoesNotContain("#create", page.Url);

        // What was picked is stored, and the sheet takes the player back to the first step with something left.
        await E2EHelpers.GotoInteractiveAsync(page, page.Url);
        await page.GetByTestId("creation-resume").ClickAsync();
        await Assertions.Expect(title).ToContainTextAsync("Class");
        await Assertions.Expect(page.GetByTestId("entry-pick-wizard")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task APlayersOwnItem_CountsForNothing_UntilTheGmApprovesIt()
    {
        const string password = "Correct-Horse-1";
        var id = Guid.NewGuid().ToString("N")[..12];
        async Task<IPage> SignInAsync(string user)
        {
            await _app.SeedUserAsync(user, "u_" + user, password, "Player");
            var page = await (await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl })).NewPageAsync();
            await E2EHelpers.LoginAsync(page, "u_" + user, password);
            return page;
        }

        var gm = await SignInAsync("og-" + id);
        var player = await SignInAsync("op-" + id);
        await using var gmContext = gm.Context;
        await using var playerContext = player.Context;
        var campaignId = await E2EHelpers.CreateCampaignAsync(gm, "Own Items", "srd5e");
        await E2EHelpers.JoinAsync(player, await E2EHelpers.ReadInviteLinkAsync(gm, campaignId));
        await E2EHelpers.GoToSectionAsync(player, campaignId, "cast");
        await player.GetByTestId("create-character").ClickAsync();
        await player.GetByTestId("create-character-name").FillAsync("Mara");
        await player.GetByTestId("create-character-guided").ClickAsync();
        await player.GetByTestId("entry-pick-fighter").CheckAsync();
        await player.GetByTestId("guide-step-6").ClickAsync();

        async Task AskAsync(string name)
        {
            await player.GetByTestId("own-item-ask").ClickAsync();
            await player.GetByTestId("own-item-name").FillAsync(name);
            await player.GetByTestId("own-item-text").FillAsync("Scales of a drowned drake.");
            await player.GetByTestId("own-item-numbers").Locator("summary").ClickAsync();
            await player.GetByTestId("own-item-dialog").GetByLabel("Armor Base AC").CommitAsync("15");
            await player.GetByTestId("own-item-send").ClickAsync();
            await Assertions.Expect(player.GetByTestId("own-item").Filter(new() { HasText = name })).ToContainTextAsync("Waiting for the GM");
        }

        await AskAsync("Drake Coat");
        await AskAsync("Crown of Everything");
        await Assertions.Expect(player.GetByTestId("inventory-item")).ToHaveCountAsync(0);
        await Assertions.Expect(player.GetByTestId("rule-violations")).ToHaveCountAsync(0);
        // What the guide holds and has not saved is still there, and can be saved after the request was stored.
        await player.GetByTestId("guide-step-8").ClickAsync();
        await player.GetByTestId("guide-finish").ClickAsync();
        await Assertions.Expect(player.GetByTestId("creation-guide")).ToHaveCountAsync(0);

        await E2EHelpers.GotoInteractiveAsync(gm, $"/campaigns/{campaignId}/requests");
        await Assertions.Expect(gm.GetByTestId("own-request")).ToHaveCountAsync(2);
        await Assertions.Expect(gm.GetByTestId("requests-waiting").First).ToContainTextAsync("2");
        var crown = gm.GetByTestId("own-request").Filter(new() { HasText = "Crown of Everything" });
        await crown.GetByTestId("own-request-refuse").ClickAsync();
        await crown.GetByTestId("own-request-answer").FillAsync("Not at level 1.");
        await crown.GetByTestId("own-request-refuse-send").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("own-request")).ToHaveCountAsync(1);
        // The GM may change it first: the same request, through the homebrew editor.
        await gm.GetByTestId("own-request-edit").ClickAsync();
        await gm.GetByTestId("homebrew-name").FillAsync("Drake Coat of the Deep");
        await gm.GetByTestId("homebrew-save").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("own-requests")).ToHaveCountAsync(0);
        await Assertions.Expect(gm.GetByTestId("requests-empty")).ToBeVisibleAsync();
        await E2EHelpers.GoToSectionAsync(gm, campaignId, "items");
        await Assertions.Expect(gm.GetByTestId("items-row")).ToContainTextAsync("Drake Coat of the Deep");

        await E2EHelpers.GotoInteractiveAsync(player, player.Url);
        await player.GetByTestId("creation-resume").ClickAsync();
        await player.GetByTestId("guide-step-6").ClickAsync();
        await Assertions.Expect(player.GetByTestId("inventory-item")).ToContainTextAsync("Drake Coat of the Deep");
        await Assertions.Expect(player.GetByTestId("own-item")).ToContainTextAsync("Not at level 1.");
        Assert.Empty(await E2EHelpers.UnlabelledControlsAsync(player));
    }

    [Fact]
    public async Task IdeasForTheWorld_WaitForTheGm_AndAnApprovedOneIsAPageOnlyItsPlayerReads()
    {
        const string password = "Correct-Horse-1";
        var id = Guid.NewGuid().ToString("N")[..12];
        async Task<IPage> SignInAsync(string user)
        {
            await _app.SeedUserAsync(user, "u_" + user, password, "Player");
            var page = await (await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl })).NewPageAsync();
            await E2EHelpers.LoginAsync(page, "u_" + user, password);
            return page;
        }

        var gm = await SignInAsync("wg-" + id);
        var player = await SignInAsync("wp-" + id);
        await using var gmContext = gm.Context;
        await using var playerContext = player.Context;
        var campaignId = await E2EHelpers.CreateCampaignAsync(gm, "Ideas", "srd5e");
        await E2EHelpers.JoinAsync(player, await E2EHelpers.ReadInviteLinkAsync(gm, campaignId));
        await E2EHelpers.GoToSectionAsync(player, campaignId, "cast");
        await player.GetByTestId("create-character").ClickAsync();
        await player.GetByTestId("create-character-name").FillAsync("Mara");
        await player.GetByTestId("create-character-guided").ClickAsync();
        await player.GetByTestId("entry-pick-fighter").CheckAsync();
        await player.GetByTestId("guide-step-7").ClickAsync();

        async Task AskAsync(string kind, string name)
        {
            await player.GetByTestId("world-idea-add").ClickAsync();
            await player.GetByTestId("world-idea-kind").SelectOptionAsync(kind);
            await player.GetByTestId("world-idea-name").FillAsync(name);
            await player.GetByTestId("world-idea-text").FillAsync("From my old life.");
            await player.GetByTestId("world-idea-send").ClickAsync();
            await Assertions.Expect(player.GetByTestId("world-idea").Filter(new() { HasText = name })).ToContainTextAsync("Waiting for the GM");
        }

        // No AI is set up: the player writes the ideas, and is offered no suggestions.
        await AskAsync("Person", "Old Marrek");
        await AskAsync("Place", "Tallow Street");
        await Assertions.Expect(player.GetByTestId("world-ideas-suggest")).ToHaveCountAsync(0);
        Assert.Empty(await E2EHelpers.UnlabelledControlsAsync(player));
        await player.GetByTestId("guide-step-8").ClickAsync();
        await player.GetByTestId("guide-finish").ClickAsync();
        await Assertions.Expect(player.GetByTestId("creation-guide")).ToHaveCountAsync(0);

        await E2EHelpers.GotoInteractiveAsync(gm, $"/campaigns/{campaignId}/requests");
        await Assertions.Expect(gm.GetByTestId("requests-waiting").First).ToContainTextAsync("2");
        var street = gm.GetByTestId("idea-request").Filter(new() { HasText = "Tallow Street" });
        await street.GetByTestId("idea-request-refuse").ClickAsync();
        await gm.GetByTestId("idea-request-answer").FillAsync("The town has no docks.");
        await gm.GetByTestId("idea-request-refuse-send").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("idea-request")).ToHaveCountAsync(1);
        await gm.GetByTestId("idea-request-approve").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("idea-form-player")).ToBeCheckedAsync();
        await gm.GetByTestId("idea-form-name").FillAsync("Marrek the Lame");
        Assert.Empty(await E2EHelpers.UnlabelledControlsAsync(gm));
        await gm.GetByTestId("idea-form-save").ClickAsync();
        await Assertions.Expect(gm.GetByTestId("requests-empty")).ToBeVisibleAsync();
        await E2EHelpers.GoToSectionAsync(gm, campaignId, "wiki");
        await Assertions.Expect(gm.Locator(".wiki-card")).ToContainTextAsync("GM and Mara");

        await E2EHelpers.GotoInteractiveAsync(player, player.Url);
        await player.GetByTestId("creation-resume").ClickAsync();
        await player.GetByTestId("guide-step-7").ClickAsync();
        await Assertions.Expect(player.GetByTestId("world-idea").Filter(new() { HasText = "Tallow Street" })).ToContainTextAsync("The town has no docks.");
        await player.GetByTestId("world-idea").Filter(new() { HasText = "Marrek the Lame" }).GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(player.GetByTestId("wiki-page")).ToContainTextAsync("From my old life.");
        await Assertions.Expect(player.GetByTestId("wiki-known-to-you")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Advice_IsAConversationThatPointsAndNeverPicks_AndASuggestedHistoryWaitsForThePlayer()
    {
        const string password = "Correct-Horse-1";
        var id = "ca-" + Guid.NewGuid().ToString("N")[..12];
        await _app.SeedUserAsync(id, "u_" + id, password, "Player", "GameMaster");
        await using var model = new ScriptedModel();
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "u_" + id, password);
        await E2EHelpers.GotoInteractiveAsync(page, "/settings/ai");
        await page.GetByTestId("ai-add-provider").ClickAsync();
        await E2EHelpers.PickAiServiceAsync(page, "custom", "Custom (OpenAI-compatible)");
        await page.GetByTestId("ai-name").FillAsync("Scripted");
        await page.GetByTestId("ai-url").FillAsync(model.Url);
        await page.GetByTestId("ai-model").FillAsync("scripted");
        await page.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("ai-provider-list")).ToContainTextAsync("Scripted");

        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Advised Campaign", "srd5e");
        await E2EHelpers.GoToSectionAsync(page, campaignId, "cast");
        await page.GetByTestId("create-character").ClickAsync();
        await page.GetByTestId("create-character-kind").SelectOptionAsync("PlayerCharacter");
        await page.GetByTestId("create-character-name").FillAsync("Aria");
        await page.GetByTestId("create-character-guided").ClickAsync();
        await page.GetByTestId("entry-pick-wizard").CheckAsync();

        // What fits the idea asks for the idea first, in the same box.
        var box = page.GetByTestId("advice-question");
        var answers = page.GetByTestId("advice-answer");
        await page.GetByTestId("advice-open").ClickAsync();
        await page.GetByTestId("advice-fits").ClickAsync();
        await Assertions.Expect(box).ToBeFocusedAsync();
        await box.FillAsync("A smuggler with a stolen spellbook");
        await box.PressAsync("Enter");
        await Assertions.Expect(answers).ToHaveCountAsync(1);
        Assert.Contains("A smuggler with a stolen spellbook", model.Last);
        await Assertions.Expect(page.Locator("[data-option=fighter]")).ToHaveAttributeAsync("data-mark", "1");

        // A number goes to its mark, picks nothing and says why; one in another step opens that step, and the conversation stays.
        await page.GetByTestId("advice-mark-1").ClickAsync();
        await Assertions.Expect(page.GetByTestId("entry-pick-fighter")).ToBeFocusedAsync();
        await Assertions.Expect(page.GetByTestId("entry-pick-wizard")).ToBeCheckedAsync();
        await page.GetByTestId("advice-mark-2").ClickAsync();
        await Assertions.Expect(page.GetByTestId("guide-title")).ToContainTextAsync("Abilities");
        await Assertions.Expect(page.GetByTestId("advice-reason")).ToContainTextAsync("Spells use it.");
        await Assertions.Expect(page.Locator(".attr-box:focus-within")).ToHaveAttributeAsync("data-mark", "2");

        // The next question knows what was said, and its own marks take the place of the earlier ones.
        await box.FillAsync("And if I want no spells?");
        await box.PressAsync("Enter");
        await Assertions.Expect(answers).ToHaveCountAsync(2);
        Assert.Contains("What fits my idea?", model.Last);
        Assert.Contains("(Step Class)", model.Last);

        // Closing takes the marks off the page, and opening brings them back.
        await page.GetByTestId("advice-close").ClickAsync();
        await Assertions.Expect(page.Locator("[data-mark]")).ToHaveCountAsync(0);
        await page.GetByTestId("advice-open").ClickAsync();
        await Assertions.Expect(page.GetByTestId("guide-step-1")).ToHaveAttributeAsync("data-mark", "1");
        await page.GetByTestId("advice-clear").ClickAsync();
        await Assertions.Expect(answers).ToHaveCountAsync(0);
        await page.GetByTestId("advice-close").ClickAsync();

        // The suggested history does not touch the box until the player says so, and can be taken back.
        await page.GetByTestId("guide-step-7").ClickAsync();
        var history = page.GetByTestId("sheet-biography");
        await history.FillAsync("Mine.");
        await page.GetByTestId("sheet-biography-ai").ClickAsync();
        await Assertions.Expect(page.GetByTestId("bio-draft")).ToContainTextAsync("lamp oil");
        await Assertions.Expect(history).ToHaveValueAsync("Mine.");
        await page.GetByTestId("bio-draft-use").ClickAsync();
        await Assertions.Expect(history).ToHaveValueAsync("She ran lamp oil past the watch.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Undo", Exact = true }).ClickAsync();
        await Assertions.Expect(history).ToHaveValueAsync("Mine.");
    }

    /// <summary>An OpenAI-compatible model that, given the <c>highlight</c> tool, marks the Fighter and Intelligence and then answers, and otherwise writes a history.</summary>
    private sealed class ScriptedModel : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Task _loop;

        public ScriptedModel()
        {
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            var port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            Url = $"http://127.0.0.1:{port}/v1";
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _loop = Task.Run(ServeAsync);
        }

        public string Url { get; }

        /// <summary>The messages of the last request.</summary>
        public string Last { get; private set; } = string.Empty;

        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); } catch { return; }
                var asked = (await JsonNode.ParseAsync(context.Request.InputStream))!;
                var messages = asked["messages"]!.AsArray();
                Last = string.Join('\n', messages.Select(m => m!["content"]?.ToString()));
                object message = asked["tools"] == null ? new { role = "assistant", content = "She ran lamp oil past the watch." }
                    : messages[^1]!["role"]!.ToString() == "tool" ? new { role = "assistant", content = "The Fighter [1] is simplest. A Wizard needs Intelligence [2]." }
                    : new
                    {
                        role = "assistant",
                        content = (string?)null,
                        tool_calls = new[]
                        {
                            new
                            {
                                id = "call_1",
                                type = "function",
                                function = new
                                {
                                    name = "highlight",
                                    arguments = """{"highlights":{"marks":[{"place":"class","option":"fighter","reason":"Few rules."},{"place":"int","reason":"Spells use it."}]}}"""
                                }
                            }
                        }
                    };
                var reply = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    id = "x",
                    @object = "chat.completion",
                    created = 1,
                    model = "scripted",
                    choices = new[] { new { index = 0, finish_reason = message.GetType().GetProperty("tool_calls") == null ? "stop" : "tool_calls", message } }
                });
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = reply.Length;
                await context.Response.OutputStream.WriteAsync(reply);
                context.Response.Close();
            }
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Close();
            await _loop;
        }
    }

    [Fact]
    public async Task FourDegreesGuide_BuildsFromBoosts_AndDropsTheOldClasssSubclass()
    {
        const string password = "Correct-Horse-1";
        var id = "cf-" + Guid.NewGuid().ToString("N")[..12];
        await _app.SeedUserAsync(id, "u_" + id, password, "Player", "GameMaster");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "u_" + id, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Boosted Campaign", "four-degrees");
        await E2EHelpers.GoToSectionAsync(page, campaignId, "cast");
        await page.GetByTestId("create-character").ClickAsync();
        await page.GetByTestId("create-character-kind").SelectOptionAsync("PlayerCharacter");
        await page.GetByTestId("create-character-name").FillAsync("Aria");
        await page.GetByTestId("create-character-guided").ClickAsync();

        var left = page.GetByTestId("guide-left");
        await page.GetByTestId("entry-pick-elf-ancestry").CheckAsync();
        await Assertions.Expect(page.GetByTestId("entry-ancestry-facts")).ToContainTextAsync("Dexterity, Intelligence, one of your choice, Flaw: Constitution");
        await Assertions.Expect(left).ToContainTextAsync("Heritage");

        // A class without subclasses isn't asked for one, and the one of the class before it is gone.
        await page.GetByTestId("guide-step-3").ClickAsync();
        await Assertions.Expect(page.GetByTestId("entry-subclass")).ToHaveCountAsync(0);
        await page.GetByTestId("entry-pick-wizard-class").CheckAsync();
        await page.GetByTestId("entry-subclass").GetByRole(AriaRole.Radio).First.CheckAsync();
        await Assertions.Expect(page.GetByTestId("entry-subclass-picked")).ToBeVisibleAsync();
        await page.GetByTestId("entry-pick-fighter-class").CheckAsync();
        await Assertions.Expect(page.GetByTestId("entry-subclass")).ToHaveCountAsync(0);
        await Assertions.Expect(left).ToBeEmptyAsync();

        await page.GetByTestId("guide-step-4").ClickAsync();
        await Assertions.Expect(page.GetByTestId("attr-method")).ToHaveValueAsync("boosts");
        await Assertions.Expect(left).ToContainTextAsync("Level 1: 4 to choose");
        await page.GetByTestId("guide-step-5").ClickAsync();
        await Assertions.Expect(left).ToContainTextAsync("Skills: 5 to choose");
        await page.GetByTestId("guide-step-9").ClickAsync();
        await page.GetByTestId("guide-finish").ClickAsync();
        await Assertions.Expect(page.GetByTestId("creation-guide")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task BlackFlagGuide_AsksForTheBackgroundsTalent_AndQuotesWhatACharacterStartsWith()
    {
        const string password = "Correct-Horse-1";
        var id = "cb-" + Guid.NewGuid().ToString("N")[..12];
        await _app.SeedUserAsync(id, "u_" + id, password, "Player", "GameMaster");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "u_" + id, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Flag Campaign", "bfrd");
        await E2EHelpers.GoToSectionAsync(page, campaignId, "cast");
        await page.GetByTestId("create-character").ClickAsync();
        await page.GetByTestId("create-character-kind").SelectOptionAsync("PlayerCharacter");
        await page.GetByTestId("create-character-name").FillAsync("Aria");
        await page.GetByTestId("create-character-guided").ClickAsync();

        var left = page.GetByTestId("guide-left");
        await page.GetByTestId("entry-pick-wizard").CheckAsync();
        await Assertions.Expect(page.GetByTestId("entry-subclass")).ToHaveCountAsync(0);

        await page.GetByTestId("guide-step-4").ClickAsync();
        await page.GetByTestId("entry-pick-soldier").CheckAsync();
        await Assertions.Expect(left).ToContainTextAsync("Background Talent");
        await page.GetByTestId("entry-pick-field-medic").CheckAsync();
        await Assertions.Expect(left).Not.ToContainTextAsync("Background Talent");

        // The lists a feature fills are not a new character's to pick from.
        await page.GetByTestId("guide-step-6").ClickAsync();
        await Assertions.Expect(left).ToContainTextAsync("Cantrips: 3 to choose");
        await Assertions.Expect(page.Locator("[data-rule-key=grantedSpells], [data-rule-key=grantedTalents]")).ToHaveCountAsync(0);
        await page.GetByTestId("guide-step-7").ClickAsync();
        await Assertions.Expect(page.GetByTestId("creation-guide")).ToContainTextAsync("A symbol of rank");
        await Assertions.Expect(page.GetByTestId("entry-text-class").GetByRole(AriaRole.Listitem)).ToHaveCountAsync(4);
        await page.GetByTestId("guide-step-9").ClickAsync();
        await page.GetByTestId("guide-finish").ClickAsync();
        await Assertions.Expect(page.GetByTestId("creation-guide")).ToHaveCountAsync(0);
    }

    /// <summary>A system of sheet kinds alone: its steps are made of the sheet's own widgets, and what they ask for is the system's data.</summary>
    [Fact]
    public async Task AScoundrelsGuide_CountsTheDotsToPlace_AndShowsWhatAnAbilitySays()
    {
        const string password = "Correct-Horse-1";
        var id = "cs-" + Guid.NewGuid().ToString("N")[..12];
        await _app.SeedUserAsync(id, "u_" + id, password, "Player", "GameMaster");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "u_" + id, password);
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Score Campaign", "fitd-srd");
        await E2EHelpers.GoToSectionAsync(page, campaignId, "cast");
        await page.GetByTestId("create-character").ClickAsync();
        await page.GetByTestId("create-character-kind").SelectOptionAsync("PlayerCharacter");
        await page.GetByTestId("create-character-name").FillAsync("Aria");
        await page.GetByTestId("create-character-guided").ClickAsync();

        // Nothing is asked for in the first step, but nothing is written in it either.
        var left = page.GetByTestId("guide-left");
        await Assertions.Expect(page.GetByTestId("guide-title")).ToHaveTextAsync("Who they are");
        await page.GetByTestId("text-heritage").FillAsync("Ore miners, now war refugees.");
        // The rules leave the words to the player, so a few are there to press.
        await page.GetByTestId("example-playbook").First.ClickAsync();
        await Assertions.Expect(page.GetByTestId("text-playbook")).ToHaveValueAsync("Burglar");
        await Assertions.Expect(page.GetByTestId("example-playbook")).ToHaveCountAsync(0);
        await page.GetByTestId("guide-next").ClickAsync();
        await Assertions.Expect(left).ToContainTextAsync("Action dots: 7 to choose");
        await page.GetByTestId("cell-actions-prowl-rating-2").CheckAsync();
        await Assertions.Expect(left).ToContainTextAsync("Action dots: 5 to choose");

        await page.GetByTestId("guide-step-3").ClickAsync();
        await page.GetByTestId("add-abilities").SelectOptionAsync("alchemist");
        await Assertions.Expect(page.GetByTestId("add-abilities-text")).ToContainTextAsync("special formula already known");
        await page.GetByTestId("add-abilities-go").ClickAsync();
        await Assertions.Expect(left).ToBeEmptyAsync();

        // Finish pressed the moment it is there, while the step just left is still being saved: that press did nothing, and the guide stayed.
        await page.EvaluateAsync(@"() => {
            const find = id => document.querySelector(`[data-testid=${id}]`);
            const seen = new MutationObserver(() => { const finish = find('guide-finish'); if (finish) { seen.disconnect(); finish.click(); } });
            seen.observe(document.body, { childList: true, subtree: true });
            find('guide-step-6').click();
        }");
        await Assertions.Expect(page.GetByTestId("creation-guide")).ToHaveCountAsync(0);
        await page.ReloadAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Profile" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("text-heritage")).ToHaveValueAsync("Ore miners, now war refugees.");
    }
}
