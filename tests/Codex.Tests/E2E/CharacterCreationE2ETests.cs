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
        await page.GetByTestId("entry-pick-wizard").CheckAsync();
        await Assertions.Expect(left).ToContainTextAsync("Skill Proficiencies");

        // Nobody here has an AI model: the guide has no advice to offer and is whole without it.
        await Assertions.Expect(page.GetByTestId("guide-advice")).ToHaveCountAsync(0);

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
}
