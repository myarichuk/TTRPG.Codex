using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>Leaving campaign settings or AI settings with something unsaved asks first, and each save covers only its own part. On a session's
/// page, adding a note leaves an unsaved recap as it is.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class UnsavedSettingsE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public UnsavedSettingsE2ETests(AppFixture app) => _app = app;

    private async Task<(IBrowserContext Context, IPage Page)> SignInAsync()
    {
        const string password = "Correct-Horse-1";
        var id = "us-" + Guid.NewGuid().ToString("N")[..12];
        await _app.SeedUserAsync(id, "u_" + id, password, "Player", "GameMaster");
        var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "u_" + id, password);
        return (context, page);
    }

    [Fact]
    public async Task CampaignSettings_EachSaveCoversItsOwnPart_AndLeavingWithEitherUnsavedAsks()
    {
        var (context, page) = await SignInAsync();
        await using var _ = context;
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Unsaved Campaign", "srd5e");
        await E2EHelpers.GoToSectionAsync(page, campaignId, "settings");
        var detailsNote = page.GetByTestId("settings-save-bar-dirty");
        var packsNote = page.GetByTestId("settings-packs-save-bar-dirty");
        var pack = page.Locator("input[id^='pack-']").First;
        await Assertions.Expect(detailsNote).ToHaveCountAsync(0);
        await Assertions.Expect(packsNote).ToHaveCountAsync(0);

        var ticked = await pack.IsCheckedAsync();
        await pack.SetCheckedAsync(!ticked);
        await page.GetByTestId("settings-tagline").FillAsync("A tale of salt");
        await Assertions.Expect(detailsNote).ToBeVisibleAsync();
        await Assertions.Expect(packsNote).ToBeVisibleAsync();

        // Saving the details stores them alone: the pack's tick stays as it was set, and stays unsaved.
        await page.GetByTestId("settings-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("campaign-tagline")).ToHaveTextAsync("A tale of salt");
        await Assertions.Expect(detailsNote).ToHaveCountAsync(0);
        await Assertions.Expect(packsNote).ToBeVisibleAsync();
        await Assertions.Expect(pack).ToBeCheckedAsync(new() { Checked = !ticked });

        // A link inside the app asks; staying keeps the page.
        await page.GetByTestId("section-cast").ClickAsync();
        await Assertions.Expect(page.GetByTestId("confirm-accept")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Keep editing" }).ClickAsync();
        Assert.EndsWith("/settings", page.Url);

        await page.GetByTestId("settings-packs-save").ClickAsync();
        await Assertions.Expect(packsNote).ToHaveCountAsync(0);
        await page.GetByTestId("section-cast").ClickAsync();
        await page.WaitForAddressAsync(url => url.EndsWith("/cast"));
    }

    [Fact]
    public async Task ASessionsUnsavedRecap_StaysWhenANoteIsAdded()
    {
        var (context, page) = await SignInAsync();
        await using var _ = context;
        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Recap Campaign", "srd5e");
        await E2EHelpers.GoToSectionAsync(page, campaignId, "sessions");
        await page.GetByTestId("new-session-title").FillAsync("Session one");
        await page.GetByTestId("new-session-add").ClickAsync();
        var link = page.GetByTestId("session-list").GetByRole(AriaRole.Link, new() { Name = "Session one" });
        await E2EHelpers.GotoInteractiveAsync(page, (await link.GetAttributeAsync("href"))!);
        var recap = page.GetByTestId("session-recap");

        await recap.FillAsync("The bell rang twice.");
        await page.GetByTestId("new-note").FillAsync("Ask about the rope");
        await page.GetByTestId("add-note").ClickAsync();

        await Assertions.Expect(page.GetByTestId("session-note")).ToHaveCountAsync(1);
        await Assertions.Expect(page.GetByTestId("new-note")).ToHaveValueAsync("");
        await Assertions.Expect(recap).ToHaveValueAsync("The bell rang twice.");

        // Still counted as unsaved, and the save stores it.
        await page.GetByTestId("session-save").ClickAsync();
        await E2EHelpers.ExpectStatusAsync(page, "Saved");
        await page.ReloadAsync();
        await E2EHelpers.WaitForInteractiveAsync(page);
        await Assertions.Expect(recap).ToHaveValueAsync("The bell rang twice.");

        // Filling the recap from the log takes the place of what is written, so it asks first.
        await page.GetByTestId("session-prefill").ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await Assertions.Expect(recap).ToHaveValueAsync("The bell rang twice.");
        await page.GetByTestId("session-prefill").ClickAsync();
        await page.GetByTestId("confirm-accept").ClickAsync();
        await Assertions.Expect(recap).Not.ToHaveValueAsync("The bell rang twice.");
    }

    [Fact]
    public async Task AiSettings_TypedWork_IsAskedAbout_ButLookingThroughTheServicesIsNot()
    {
        var (context, page) = await SignInAsync();
        await using var _ = context;
        var home = page.Locator(".breadcrumb-nav a[href='/']");
        var accept = page.GetByTestId("confirm-accept");

        await E2EHelpers.GotoInteractiveAsync(page, "/settings/ai");
        await E2EHelpers.PickAiServiceAsync(page, "anthropic", "Anthropic");
        await home.ClickAsync();
        await page.WaitForAddressAsync(url => new Uri(url).AbsolutePath == "/");

        // The model form: leaving asks, and so does opening another one in it.
        await E2EHelpers.GotoInteractiveAsync(page, "/settings/ai");
        await page.GetByTestId("ai-key").CommitAsync("sk-or-test");
        await page.GetByTestId("ai-purpose-image").ClickAsync();
        await Assertions.Expect(accept).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Keep editing" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("ai-key")).ToHaveValueAsync("sk-or-test");
        await home.ClickAsync();
        await Assertions.Expect(accept).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Keep editing" }).ClickAsync();
        await page.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("ai-provider-list")).ToBeVisibleAsync();

        // An address without http(s) is refused, though "localhost:11434" reads as one.
        await page.Locator("#ai-url").CommitAsync("localhost:11434/v1");
        await page.GetByTestId("ai-key").CommitAsync("sk-or-test");
        await page.GetByTestId("ai-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("ai-form-error")).ToContainTextAsync("base URL");
        await E2EHelpers.GotoInteractiveAsync(page, "/settings/ai");

        // The picture style has its own save, and is asked about on its own.
        await page.GetByTestId("ai-image-style-text").FillAsync("Ink and wash");
        await home.ClickAsync();
        await accept.ClickAsync();
        await page.WaitForAddressAsync(url => new Uri(url).AbsolutePath == "/");
        await E2EHelpers.GotoInteractiveAsync(page, "/settings/ai");
        await Assertions.Expect(page.GetByTestId("ai-image-style-text")).ToHaveValueAsync("");
    }
}
