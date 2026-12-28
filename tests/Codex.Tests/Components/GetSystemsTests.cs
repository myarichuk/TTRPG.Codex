using System.IO.Compression;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Bunit;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Pages;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>"Get more game systems": what the page lists and says for each state, what it says when the list cannot be had (with the
/// upload still there), who may open it, and that a download ends in the same plan an upload does. A fake server stands in for the
/// release; nothing reaches the internet.</summary>
public sealed class GetSystemsTests : ComponentTestBase, IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "codex-get-systems-" + Guid.NewGuid().ToString("N")[..8]);
    private Func<HttpRequestMessage, HttpResponseMessage> _respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

    public new void Dispose()
    {
        base.Dispose();
        try
        {
            Directory.Delete(_scratch, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class Server(GetSystemsTests owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(owner._respond(request));
    }

    private sealed class Signed(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }

    private static string Yaml(string id, string version) =>
        $"id: {id}\nname: {id} rules\nversion: {version}\nentityTypes:\n  - {{ type: calling, label: Calling, folder: callings }}\n";

    private static byte[] Zip(string id, string version)
    {
        var bytes = new MemoryStream();
        using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("system.yaml");
            entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero); // the clock's time would give two calls different checksums
            using var writer = new StreamWriter(entry.Open());
            writer.Write(Yaml(id, version));
        }

        return bytes.ToArray();
    }

    private static SystemCatalogEntry Entry(string id, string version, byte[]? archive = null, bool scripts = false)
    {
        archive ??= Zip(id, version);
        return new SystemCatalogEntry(id, $"{id} rules", version, $"About {id}.", "CC-BY-4.0", null, scripts, $"system-{id}-{version}.zip", archive.Length,
            Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant());
    }

    private static ClaimsPrincipal Admin() =>
        new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "admin"), new Claim(ClaimTypes.Role, UserRoles.ServerAdmin) }, "test"));

    private static ClaimsPrincipal Player() =>
        new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "player") }, "test"));

    /// <summary>Loads "street" and "newer" (1.0.0) from the install folder and "rock" from outside it, then renders the page.</summary>
    private async Task<IRenderedComponent<GetSystems>> OpenAsync(ClaimsPrincipal user, string? catalogUrl = null, IConfiguration? extra = null, bool release = true)
    {
        await PrepareAsync(user, catalogUrl, extra, release);
        return Render<GetSystems>();
    }

    private async Task PrepareAsync(ClaimsPrincipal user, string? catalogUrl = null, IConfiguration? extra = null, bool release = true, bool storeCopy = false)
    {
        var root = Path.Combine(_scratch, "Systems");
        foreach (var (folder, id) in new[] { (Path.Combine(root, "street"), "street"), (Path.Combine(root, "newer"), "newer"), (Path.Combine(_scratch, "content", "rock"), "rock") })
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "system.yaml"), Yaml(id, "1.0.0"));
        }

        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(new ContentRegistry()));
        await loader.LoadAndInitializeAsync(_scratch);
        var repository = Substitute.For<ICampaignRepository>();
        repository.GetAllAsync().Returns(Array.Empty<CampaignDocument>());
        var configuration = extra ?? new ConfigurationBuilder().Build();
        var installer = new SystemInstaller(loader, repository, configuration, NullLogger<SystemInstaller>.Instance, root);
        installer.Prepare();

        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(new Server(this), disposeHandler: false));
        var settings = new ConfigurationBuilder().AddInMemoryCollection(catalogUrl == null ? new Dictionary<string, string?>() : new() { [SystemCatalog.CatalogUrlKey] = catalogUrl }).Build();

        Services.AddSingleton(loader);
        Services.AddSingleton(installer);
        var catalog = new SystemCatalog(factory, settings, NullLogger<SystemCatalog>.Instance, "1.4.0", release);
        var stored = new InMemoryServerSettings(new ServerSettingsDocument { SetupDone = true });
        Services.AddSingleton(catalog);
        Services.AddSingleton<IServerSettingsStore>(stored);
        Services.AddSingleton(new ViewerClock());
        JSInterop.Setup<string>("codexTimeZone").SetResult("UTC");
        Services.AddSingleton(new UpdateService(factory, catalog, installer, stored,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [UpdateService.CheckKey] = "true", [UpdateService.StoreKey] = storeCopy.ToString() }).Build(), NullLogger<UpdateService>.Instance));
        Services.AddSingleton<AuthenticationStateProvider>(new Signed(user));
    }

    private HttpResponseMessage Listing(params SystemCatalogEntry[] entries) =>
        new(HttpStatusCode.OK) { Content = new StringContent(SystemCatalogFile.Write(entries), Encoding.UTF8, "application/json") };

    [Fact]
    public async Task EachSystem_ShowsItsDetails_AndItsState()
    {
        _respond = _ => Listing(Entry("fresh", "1.0.0", scripts: true), Entry("street", "1.0.0"), Entry("newer", "1.1.0"), Entry("rock", "1.0.0"));

        var cut = await OpenAsync(Admin());

        cut.WaitForAssertion(() => cut.Find(Id("catalog-fresh")));
        Assert.Contains("fresh rules", cut.Find(Id("catalog-fresh")).TextContent);
        Assert.Contains("v1.0.0", cut.Find(Id("catalog-fresh")).TextContent);
        Assert.Contains("About fresh.", cut.Find(Id("catalog-fresh")).TextContent);
        Assert.Contains("Licence: CC-BY-4.0", cut.Find(Id("catalog-fresh")).TextContent);
        Assert.Contains("Has scripts", cut.Find(Id("catalog-scripts-fresh")).TextContent);
        Assert.Empty(cut.FindAll(Id("catalog-scripts-street")));
        Assert.Equal("Install", cut.Find(Id("catalog-install-fresh")).TextContent.Trim());
        Assert.Contains("Installed", cut.Find(Id("catalog-state-street")).TextContent);
        Assert.Empty(cut.FindAll(Id("catalog-install-street")));
        Assert.Equal("Update to v1.1.0", cut.Find(Id("catalog-update-newer")).TextContent.Trim());
        Assert.Contains("Installed: v1.0.0", cut.Find(Id("catalog-state-newer")).TextContent);
        Assert.Contains("Bundled with the app", cut.Find(Id("catalog-state-rock")).TextContent);
        Assert.Empty(cut.FindAll(Id("catalog-install-rock")));
        Assert.NotEmpty(cut.FindAll(Id("install-system"))); // the upload is there too
    }

    [Fact]
    public async Task WhenTheListCannotBeHad_ThePageSaysSoPlainly_AndTheUploadStays()
    {
        _respond = _ => throw new HttpRequestException("offline");

        var cut = await OpenAsync(Admin());

        cut.WaitForAssertion(() => cut.Find(Id("systems-failed")));
        Assert.Equal("Couldn't reach the list of systems. You can still install a downloaded file.", cut.Find(Id("systems-failed")).QuerySelector("p")!.TextContent.Trim());
        Assert.Equal("alert", cut.Find(Id("systems-failed")).GetAttribute("role"));
        Assert.NotEmpty(cut.FindAll(Id("install-system")));
        Assert.Empty(cut.FindAll(Id("catalog-fresh")));
    }

    [Fact]
    public async Task WithTheListSwitchedOff_OnlyTheUploadIsOffered()
    {
        var cut = await OpenAsync(Admin(), catalogUrl: "");

        Assert.NotEmpty(cut.FindAll(Id("systems-off")));
        Assert.NotEmpty(cut.FindAll(Id("install-system")));
    }

    [Fact]
    public async Task ABuildWithNoReleaseVersion_SaysTheListIsTheLatestReleases()
    {
        _respond = _ => Listing();
        var cut = await OpenAsync(Admin(), release: false);

        cut.WaitForAssertion(() => cut.Find(Id("systems-empty")));
        Assert.Contains("latest release", cut.Find(Id("systems-from-latest")).TextContent);
    }

    [Fact]
    public async Task AReleasedBuild_SaysNothingAboutTheLatestRelease()
    {
        _respond = _ => Listing();
        var cut = await OpenAsync(Admin());

        cut.WaitForAssertion(() => cut.Find(Id("systems-empty")));
        Assert.Empty(cut.FindAll(Id("systems-from-latest")));
    }

    [Fact]
    public async Task SomeoneWhoMayNotInstall_IsSentHome_AndSeesNothing()
    {
        var cut = await OpenAsync(Player());

        Assert.Empty(cut.FindAll("h1"));
        Assert.Empty(cut.FindAll(Id("systems-list")));
        Assert.EndsWith("/", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task APlayerWhenGmInstallIsOn_MayOpenIt()
    {
        _respond = _ => Listing();
        var on = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [SystemInstaller.GmInstallKey] = "true" }).Build();

        var cut = await OpenAsync(Player(), extra: on);

        cut.WaitForAssertion(() => cut.Find("h1"));
        Assert.Equal("Get more game systems", cut.Find("h1").TextContent.Trim());
    }

    [Fact]
    public async Task Installing_DownloadsTheArchive_AndShowsTheSamePlanAnUploadShows()
    {
        var archive = Zip("fresh", "1.0.0");
        _respond = r => r.RequestUri!.AbsolutePath.EndsWith("systems.json", StringComparison.Ordinal)
            ? Listing(Entry("fresh", "1.0.0", archive))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) };
        var cut = await OpenAsync(Admin());
        cut.WaitForAssertion(() => cut.Find(Id("catalog-install-fresh")));

        cut.Find(Id("catalog-install-fresh")).Click();

        cut.WaitForAssertion(() => cut.Find(Id("install-plan")));
        Assert.Contains("fresh rules", cut.Find(Id("install-plan")).TextContent);
        Assert.NotEmpty(cut.FindAll(Id("install-confirm")));
        Assert.NotEmpty(cut.FindAll(Id("install-cancel")));
    }

    [Fact]
    public async Task WhileAPlanIsOpen_TheListButtonsAreOff_SoOnePlanIsNeverReplacedUnseen()
    {
        _respond = r => r.RequestUri!.AbsolutePath.EndsWith("systems.json", StringComparison.Ordinal)
            ? Listing(Entry("fresh", "1.0.0"), Entry("other", "1.0.0"))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Zip(r.RequestUri.AbsolutePath.Contains("other") ? "other" : "fresh", "1.0.0")) };
        var cut = await OpenAsync(Admin());
        cut.WaitForAssertion(() => cut.Find(Id("catalog-install-fresh")));

        cut.Find(Id("catalog-install-fresh")).Click();

        cut.WaitForAssertion(() => cut.Find(Id("install-plan")));
        Assert.True(cut.Find(Id("catalog-install-other")).HasAttribute("disabled"));
        Assert.True(cut.Find(Id("catalog-install-fresh")).HasAttribute("disabled"));
        cut.Find(Id("install-cancel")).Click();
        cut.WaitForAssertion(() => Assert.False(cut.Find(Id("catalog-install-other")).HasAttribute("disabled")));
    }

    [Fact]
    public async Task APreReleaseIsNeverOfferedAsAnUpdateOverItsFinalRelease_ButTheFinalIsOverThePreRelease()
    {
        _respond = _ => Listing(Entry("street", "1.0.0-beta.1"), Entry("newer", "1.0.1"), Entry("rock", "1.0.0-rc.1"));
        var cut = await OpenAsync(Admin());

        cut.WaitForAssertion(() => cut.Find(Id("catalog-street")));
        Assert.Empty(cut.FindAll(Id("catalog-update-street")));
        Assert.Contains("Installed", cut.Find(Id("catalog-state-street")).TextContent);
        Assert.NotEmpty(cut.FindAll(Id("catalog-update-newer")));
    }

    [Fact]
    public async Task AnArchiveForAnotherSystemThanTheListNamed_IsDiscarded_AndNothingIsOffered()
    {
        // The list says "fresh", the bytes (and their checksum) are of "swapped".
        var swapped = Zip("swapped", "1.0.0");
        _respond = r => r.RequestUri!.AbsolutePath.EndsWith("systems.json", StringComparison.Ordinal)
            ? Listing(Entry("fresh", "1.0.0", swapped))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(swapped) };
        var cut = await OpenAsync(Admin());
        cut.WaitForAssertion(() => cut.Find(Id("catalog-install-fresh")));

        cut.Find(Id("catalog-install-fresh")).Click();

        cut.WaitForAssertion(() => Assert.Contains("was not the one the list described", cut.Markup));
        Assert.Empty(cut.FindAll(Id("install-plan")));
    }

    [Fact]
    public async Task ADownloadThatIsNotWhatTheListDescribed_InstallsNothing_AndSaysSo()
    {
        var archive = Zip("fresh", "1.0.0");
        _respond = r => r.RequestUri!.AbsolutePath.EndsWith("systems.json", StringComparison.Ordinal)
            ? Listing(Entry("fresh", "1.0.0", archive))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Zip("fresh", "9.9.9")) };
        var cut = await OpenAsync(Admin());
        cut.WaitForAssertion(() => cut.Find(Id("catalog-install-fresh")));

        cut.Find(Id("catalog-install-fresh")).Click();

        cut.WaitForAssertion(() => Assert.Contains("was not the one the list described", cut.Markup));
        Assert.Empty(cut.FindAll(Id("install-plan")));
    }

    // ---- Updates, and going back ----

    private static SystemCatalogEntry Hashed(SystemCatalogEntry entry, string hash) => entry with { ContentHash = hash };

    [Fact]
    public async Task TheSameVersionWithOtherFiles_IsAnUpdate_AndALaterInstalledVersion_CanGoBack()
    {
        _respond = _ => Listing(Hashed(Entry("street", "1.0.0"), new string('0', 64)), Entry("newer", "0.9.0"));
        var cut = await OpenAsync(Admin());

        cut.WaitForAssertion(() => Assert.Equal("Update", cut.Find(Id("catalog-update-street")).TextContent.Trim()));
        Assert.Contains("same version number", cut.Find(Id("catalog-state-street")).TextContent);
        Assert.Equal("Go back to v0.9.0", cut.Find(Id("catalog-back-newer")).TextContent.Trim());
    }

    [Fact]
    public async Task AnOlderFile_SaysItIsOlder_AndNotThisReleases_InstallsAnyway_AndTheCampaignsPageLeavesItAlone()
    {
        _respond = _ => Listing(Hashed(Entry("street", "1.0.0"), new string('0', 64)));
        var cut = await OpenAsync(Admin());
        cut.WaitForAssertion(() => cut.Find(Id("catalog-update-street")));
        var notices = Render<UpdateNotices>();
        notices.WaitForAssertion(() => Assert.Contains("street rules", notices.Find(Id("update-systems")).TextContent));

        cut.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromBinary(Zip("street", "0.8.0"), "street.zip"));

        cut.WaitForAssertion(() => Assert.Contains("older version", cut.Find(Id("install-older")).TextContent));
        cut.WaitForAssertion(() => Assert.Contains("not the copy released with your version", cut.Find(Id("install-made-for")).TextContent));
        cut.Find(Id("install-confirm")).Click();
        cut.WaitForAssertion(() => Assert.Contains("v0.8.0", cut.Find(Id("catalog-state-street")).TextContent));
        Assert.NotEmpty(cut.FindAll(Id("catalog-update-street")));
        Assert.Empty(await Services.GetRequiredService<UpdateService>().SystemsAsync());
    }

    [Fact]
    public async Task TheNotices_TellTheAdminOfANewVersion_AndCanBeClosed()
    {
        _respond = r => r.RequestUri!.ToString() == UpdateService.LatestUrl
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://github.com/myarichuk/TTRPG.Codex/releases/tag/v1.5.0") } }
            : Listing();
        await PrepareAsync(Admin());
        var cut = Render<UpdateNotices>(p => p.Add(n => n.WithCheck, true));
        Assert.Empty(cut.FindAll(Id("update-app")));

        cut.Find(Id("update-check-now")).Click();

        cut.WaitForAssertion(() => Assert.Contains("TTRPG.Codex 1.5.0 is out. This server runs 1.4.0.", cut.Find(Id("update-app")).TextContent));
        Assert.EndsWith("/releases/tag/v1.5.0", cut.Find(Id("update-app-notes")).GetAttribute("href"));
        Assert.EndsWith("/install/", cut.Find(Id("update-app-download")).GetAttribute("href"));
        cut.Find(Id("update-app-close")).Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(Id("update-app"))));
        Assert.Empty(Render<UpdateNotices>().FindAll(Id("update-app")));
    }

    [Fact]
    public async Task ACopyFromTheStore_LeavesTheAppToTheStore_AndStillTellsOfNewerSystems()
    {
        var asked = 0;
        _respond = r => r.RequestUri!.ToString() == UpdateService.LatestUrl ? throw new HttpRequestException($"asked {++asked}") : Listing(Entry("street", "1.1.0"));
        await PrepareAsync(Admin(), storeCopy: true);
        // Left by an ordinary copy that used the same data folder before.
        await Services.GetRequiredService<IServerSettingsStore>().UpdateAsync(s => { s.CheckForUpdates = true; s.Updates.Latest = "1.5.0"; });

        var cut = Render<UpdateNotices>(p => p.Add(n => n.WithCheck, true));

        cut.WaitForAssertion(() => Assert.Contains("came from the Microsoft Store", cut.Find(Id("update-from-store")).TextContent));
        Assert.Empty(cut.FindAll(Id("update-check-now")));
        Assert.Empty(cut.FindAll(Id("update-app")));
        await Services.GetRequiredService<UpdateService>().CheckIfDueAsync();
        Assert.Equal(0, asked);
        Assert.NotEmpty(await Services.GetRequiredService<UpdateService>().SystemsAsync());
    }

    [Fact]
    public async Task TheNotices_WhenTheServerGaveUp_SaySo()
    {
        _respond = r => r.RequestUri!.ToString() == UpdateService.LatestUrl ? throw new HttpRequestException("offline") : Listing(Entry("newer", "1.1.0"));
        await PrepareAsync(Admin());
        var updates = Services.GetRequiredService<UpdateService>();
        for (var i = 0; i < UpdateService.GiveUpAfter; i++) await updates.CheckNowAsync();

        var cut = Render<UpdateNotices>();
        cut.WaitForAssertion(() => Assert.Contains("stopped trying", cut.Find(Id("update-failed")).TextContent));
        cut.Find(Id("update-failed-retry")).Click();
        cut.WaitForAssertion(() => Assert.Contains("No answer", cut.Find(Id("update-said")).TextContent));
    }

    [Fact]
    public async Task APlayer_SeesNoNotices()
    {
        _respond = _ => Listing(Entry("newer", "1.1.0"));
        await PrepareAsync(Player());
        await Services.GetRequiredService<UpdateService>().CheckNowAsync();

        var cut = Render<UpdateNotices>(p => p.Add(n => n.WithCheck, true));

        await Task.Delay(300);
        Assert.Empty(cut.FindAll("button, a, [role=note]"));
    }

    // ---- The same systems offered where somebody looks for them: the New campaign dialog, the Library, the first setup (SystemOffers) ----

    [Fact]
    public async Task TheOffer_ListsOnlyWhatIsNotThere_AndInstallsItOnTheSpot()
    {
        var archive = Zip("fresh", "1.0.0");
        _respond = request => request.RequestUri!.AbsolutePath.EndsWith(".zip", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) }
            : Listing(Entry("fresh", "1.0.0", archive), Entry("street", "1.0.0"), Entry("rock", "2.0.0"));
        await PrepareAsync(Admin());
        string? added = null;

        var cut = Render<SystemOffers>(p => p.Add(o => o.OnInstalled, id => added = id));
        cut.WaitForAssertion(() => cut.Find(Id("offer-fresh")));
        Assert.Empty(cut.FindAll(Id("offer-street")));
        Assert.Empty(cut.FindAll(Id("offer-rock")));
        Assert.Empty(cut.FindAll(Id("system-offers-ask")));

        cut.Find(Id("offer-install-fresh")).Click();
        cut.WaitForAssertion(() => cut.Find(Id("install-confirm")));
        Assert.Null(added); // nothing is installed before the plan is read
        cut.Find(Id("install-confirm")).Click();
        cut.WaitForAssertion(() => Assert.Equal("fresh", added));
        cut.WaitForAssertion(() => Assert.Contains("fresh rules", cut.Find(Id("system-offers-installed")).TextContent));
        Assert.Empty(cut.FindAll(Id("offer-fresh")));
    }

    [Fact]
    public async Task TheOffer_ToSomebodyWhoMayNotInstall_NamesTheSystems_AndSaysWhomToAsk()
    {
        _respond = _ => Listing(Entry("fresh", "1.0.0"));
        await PrepareAsync(Player());

        var cut = Render<SystemOffers>();

        cut.WaitForAssertion(() => Assert.Contains("fresh rules", cut.Find(Id("offer-fresh")).TextContent));
        Assert.Empty(cut.FindAll("button"));
        Assert.Empty(cut.FindAll(Id("system-offers-file")));
        Assert.Contains("ask your server admin", cut.Find(Id("system-offers-ask")).TextContent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOffer_WithNoListToBeHad_LeavesOnlyTheFile_ForWhoMayInstall(bool admin)
    {
        var asked = 0;
        _respond = _ => { asked++; throw new HttpRequestException("offline"); };
        await PrepareAsync(admin ? Admin() : Player());

        var cut = Render<SystemOffers>();

        cut.WaitForAssertion(() => Assert.True(asked > 0));
        Assert.Equal(admin ? 1 : 0, cut.FindAll(Id("system-offers-file")).Count);
        Assert.Empty(cut.FindAll("li"));
        Assert.Empty(cut.FindAll("[role=alert]"));
    }

    [Fact]
    public async Task TheOffer_RefusesAFileThatIsAnotherSystem()
    {
        var other = Zip("other", "1.0.0");
        _respond = request => request.RequestUri!.AbsolutePath.EndsWith(".zip", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(other) }
            : Listing(Entry("fresh", "1.0.0", other));
        await PrepareAsync(Admin());

        var cut = Render<SystemOffers>();
        cut.WaitForAssertion(() => cut.Find(Id("offer-install-fresh")));
        cut.Find(Id("offer-install-fresh")).Click();

        cut.WaitForAssertion(() => Assert.Contains("not the one the list described", cut.Find(Id("system-offers-error")).TextContent));
        Assert.Empty(cut.FindAll(Id("install-confirm")));
    }
}
