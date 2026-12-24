using System.IO.Compression;
using System.Text;
using Codex.Runtime;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>
/// Overhaul step 10, in the browser: the server's admin installs a system from a zip on About, a campaign is made on it, a newer
/// version replaces it (the plan says one campaign uses it), the GM sees what changed until <i>Got it</i>, and removing it leaves
/// the campaign read-only. The app this class starts installs into its own data folder, so no other test sees the system.
/// </summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class SystemInstallE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public SystemInstallE2ETests(AppFixture app) => _app = app;

    private static FilePayload Archive(string id, string version, string more = "")
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry($"{id}/system.yaml").Open(), new UTF8Encoding(false));
            writer.Write($"id: {id}\nname: Rooftop Rules\nversion: {version}\nattributes:\n  - {{ key: BODY, label: Body, default: 5 }}\n{more}");
        }

        return new FilePayload { Name = $"system-{id}-{version}.zip", MimeType = "application/zip", Buffer = buffer.ToArray() };
    }

    private static async Task UploadAsync(IPage page, FilePayload archive)
    {
        await E2EHelpers.GotoInteractiveAsync(page, "/about");
        await page.GetByTestId("install-system").Locator("input[type=file]").PickFileAsync(archive);
        await page.GetByTestId("install-plan").WaitForAsync();
    }

    [Fact]
    public async Task InstallReplaceAndRemove_AsTheAdmin_Async()
    {
        const string password = "Correct-Horse-1";
        var adminId = "install-admin-" + Guid.NewGuid();
        var systemId = "rooftop-" + Guid.NewGuid().ToString("N")[..6];
        await _app.SeedUserAsync(adminId, "admin_" + adminId, password, UserRoles.ServerAdmin, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "admin_" + adminId, password);
        var listed = page.GetByTestId("about-system").Filter(new() { HasText = "Rooftop Rules" });

        // ---- 1. Install: the plan names the system, and installing puts it on About. ----
        await UploadAsync(page, Archive(systemId, "1.0.0"));
        await Assertions.Expect(page.GetByTestId("install-plan")).ToContainTextAsync(systemId);
        await Assertions.Expect(page.GetByTestId("install-replaces")).ToHaveCountAsync(0);
        await page.GetByTestId("install-confirm").ClickAsync();
        await Assertions.Expect(listed.GetByTestId("about-system-version")).ToContainTextAsync("1.0.0");

        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Rooftop Campaign", systemId);

        // ---- 2. Replace: the plan says what it replaces, what changed and how many campaigns use it. ----
        await UploadAsync(page, Archive(systemId, "1.1.0"));
        var replaces = page.GetByTestId("install-replaces");
        await Assertions.Expect(replaces).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("install-plan")).ToContainTextAsync("1.1.0");
        await page.GetByTestId("install-confirm").ClickAsync();
        await Assertions.Expect(listed.GetByTestId("about-system-version")).ToContainTextAsync("1.1.0");

        // ---- 3. The GM sees the change on the campaign until they acknowledge it. ----
        await E2EHelpers.GotoInteractiveAsync(page, $"/campaigns/{campaignId}");
        await Assertions.Expect(page.GetByTestId("campaign-system-changes")).ToContainTextAsync("1.1.0");
        await page.GetByTestId("campaign-system-accept").ClickAsync();
        await Assertions.Expect(page.GetByTestId("campaign-system-changed")).ToHaveCountAsync(0);
        await E2EHelpers.GotoInteractiveAsync(page, $"/campaigns/{campaignId}");
        await Assertions.Expect(page.GetByTestId("campaign-title")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("campaign-system-changed")).ToHaveCountAsync(0);

        // ---- 4. Remove: asked first; afterwards the campaign is read-only, saying its system is missing. ----
        await E2EHelpers.GotoInteractiveAsync(page, "/about");
        await listed.GetByTestId("remove-system").ClickAsync();
        await page.GetByTestId("confirm-accept").ClickAsync();
        await Assertions.Expect(listed).ToHaveCountAsync(0);
        await E2EHelpers.GotoInteractiveAsync(page, $"/campaigns/{campaignId}");
        await Assertions.Expect(page.GetByTestId("campaign-system-missing")).ToBeVisibleAsync();
    }

    /// <summary>A system that lists no creation steps gets them from its rules, the app's own steps in the app's words.</summary>
    [Fact]
    public async Task AnInstalledSystemWithRules_WalksANewCharacterThroughThem_Async()
    {
        const string password = "Correct-Horse-1";
        var adminId = "install-admin-" + Guid.NewGuid();
        var systemId = "derived-" + Guid.NewGuid().ToString("N")[..6];
        await _app.SeedUserAsync(adminId, "admin_" + adminId, password, UserRoles.ServerAdmin, "Player");
        await using var context = await _app.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _app.BaseUrl });
        var page = await context.NewPageAsync();
        await E2EHelpers.LoginAsync(page, "admin_" + adminId, password);
        await UploadAsync(page, Archive(systemId, "1.0.0", """
            actorFields:
              - { key: level, label: Level, type: Number, defaultValue: 1 }
              - { key: trade, label: Trade, type: EntityReference, targetEntityType: trade, description: What you do for a living. }
              - { key: motto, label: Motto, type: Text }
            entityTypes:
              - { type: trade, label: Trade }
              - { type: trick, label: Trick }
            sheetRules:
              attributes: { methods: [point-buy], default: point-buy, pointBuy: { budget: 5, min: 1, max: 9 } }
              lists:
                - { key: tricks, label: Tricks, targetEntityType: trick }

            """));
        await page.GetByTestId("install-confirm").ClickAsync();
        await Assertions.Expect(page.GetByTestId("about-system").Filter(new() { HasText = "Rooftop Rules" }).First).ToBeVisibleAsync();

        var campaignId = await E2EHelpers.CreateCampaignAsync(page, "Guided Campaign", systemId);
        await E2EHelpers.GoToSectionAsync(page, campaignId, "cast");
        await page.GetByTestId("create-character").ClickAsync();
        await page.GetByTestId("create-character-kind").SelectOptionAsync("PlayerCharacter");
        await page.GetByTestId("create-character-name").FillAsync("Aria");
        await page.GetByTestId("create-character-guided").ClickAsync();

        var guide = page.GetByTestId("creation-guide");
        await Assertions.Expect(guide).ToContainTextAsync("What you do for a living.");
        foreach (var name in new[] { "Trade", "Attributes", "Picks", "Story", "Review" })
        {
            await Assertions.Expect(page.GetByTestId("guide-title")).ToHaveTextAsync(name);
            if (name != "Review") await page.GetByTestId("guide-next").ClickAsync();
        }

        await page.GetByTestId("guide-finish").ClickAsync();
        await Assertions.Expect(guide).ToHaveCountAsync(0);
    }
}
