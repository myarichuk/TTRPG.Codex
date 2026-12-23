using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>A new D&amp;D character built with the guide: a step says what it still asks for, and an unfinished character can be taken up again from its sheet.</summary>
[Collection("RavenDb")]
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
}
