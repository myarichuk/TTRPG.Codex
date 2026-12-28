using System.IO.Compression;
using System.Net;
using System.Security.Claims;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>What the server knows about newer versions: of the app (asked once a day, given up on without internet) and of the systems it has
/// installed, told by their files and not only by a version nobody raised; and putting an older copy back from a file.</summary>
public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "codex-updates-" + Guid.NewGuid().ToString("N")[..8]);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_scratch, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static readonly ClaimsPrincipal Admin =
        new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "admin"), new Claim(ClaimTypes.Role, UserRoles.ServerAdmin) }, "test"));

    private async Task<SystemInstaller> InstallerAsync()
    {
        var repository = Substitute.For<ICampaignRepository>();
        repository.GetAllAsync().Returns(Array.Empty<CampaignDocument>());
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(new ContentRegistry()));
        var installer = new SystemInstaller(loader, repository, new ConfigurationBuilder().Build(), NullLogger<SystemInstaller>.Instance, Path.Combine(_scratch, "Systems"));
        installer.Prepare();
        await loader.LoadAndInitializeAsync(installer.Root);
        return installer;
    }

    /// <summary>The folder of a system "street" at <paramref name="version"/> whose one entry is <paramref name="entry"/>.</summary>
    private string Street(string version, string entry)
    {
        var folder = Path.Combine(_scratch, $"street-{version}-{entry}");
        Directory.CreateDirectory(Path.Combine(folder, "packs", "core", "callings"));
        File.WriteAllText(Path.Combine(folder, "system.yaml"), $"id: street\nname: Street\nversion: {version}\nsetting: {{ summary: A test world., enemies: [a rival] }}\nentityTypes:\n  - {{ type: calling, label: Calling, folder: callings }}\n");
        File.WriteAllText(Path.Combine(folder, "packs", "core", "manifest.yaml"), "id: street-core\nname: Street core\nversion: 1.0.0\nsystemId: street\n");
        File.WriteAllText(Path.Combine(folder, "packs", "core", "callings", "callings.yaml"), $"- id: {entry}\n  name: {entry}\n");
        return folder;
    }

    private static byte[] Pack(string folder)
    {
        using var stream = new MemoryStream();
        Assert.Empty(SystemArchive.Write(folder, stream));
        return stream.ToArray();
    }

    /// <summary>A release's own list with the one system in <paramref name="folder"/>, as the packing tool writes it.</summary>
    private string ListOf(string folder, bool withHash = true)
    {
        var archive = Path.Combine(_scratch, Guid.NewGuid().ToString("N") + ".zip");
        File.WriteAllBytes(archive, Pack(folder));
        var system = SystemDefinitionLoader.Load(Path.Combine(folder, "system.yaml"));
        var list = Path.Combine(_scratch, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(list, SystemCatalogFile.Write([SystemCatalogFile.EntryFor(system, archive, false, contentHash: withHash ? SystemArchive.ContentHash(SystemArchive.AllFiles(folder, system.Version)) : null)]));
        return list;
    }

    private static async Task<SystemInstallPlan> InstallAsync(SystemInstaller installer, string folder)
    {
        var plan = (await installer.CheckAsync(new MemoryStream(Pack(folder)), Admin))!;
        var result = await installer.InstallAsync(plan.Token, Admin);
        Assert.True(result.Succeeded, result.Error);
        return plan;
    }

    private static HttpResponseMessage Latest(string tag) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://github.com/myarichuk/TTRPG.Codex/releases/tag/" + tag) } };

    // ---- Installed systems ----

    [Fact]
    public async Task ASystemWithTheSameVersionAndOtherContent_IsOffered_WithoutInternet_UntilItIsInstalled()
    {
        var installer = await InstallerAsync();
        await InstallAsync(installer, Street("1.0.0", "fixer"));
        var released = Street("1.0.0", "netrunner");
        var updates = new TestUpdates(installer, ownList: ListOf(released));

        Assert.Equal("street", Assert.Single(await updates.Service.SystemsAsync()).Id);

        var plan = await InstallAsync(installer, released);
        Assert.True(plan.IsSameVersion);
        Assert.False(plan.IsOlder);
        // The entry is in a content pack, which a campaign's own record of its system leaves out.
        Assert.Equal("packs/core/callings/callings.yaml", Assert.Single(plan.Changes).File);
        Assert.Empty(await updates.Service.SystemsAsync());
        Assert.Empty(updates.Requests);
    }

    [Fact]
    public async Task AClosedNotice_StaysClosed_UntilAReleaseHasAnotherCopy()
    {
        var installer = await InstallerAsync();
        await InstallAsync(installer, Street("1.0.0", "fixer"));
        var updates = new TestUpdates(installer, ownList: ListOf(Street("1.0.0", "netrunner")));

        await updates.Service.CloseSystemsAsync(await updates.Service.SystemsAsync());

        Assert.Empty(await updates.Service.SystemsAsync());
        var next = new TestUpdates(installer, updates.Settings, "2.9.0", ListOf(Street("1.0.0", "nomad")));
        Assert.Single(await next.Service.SystemsAsync());
    }

    [Fact]
    public async Task AnOlderCopyFromAFile_Replaces_SaysItIsOlder_AndIsNotOfferedAnUpdateRightAway()
    {
        var installer = await InstallerAsync();
        var released = Street("1.1.0", "netrunner");
        await InstallAsync(installer, released);
        var updates = new TestUpdates(installer, ownList: ListOf(released));

        var plan = await InstallAsync(installer, Street("1.0.0", "fixer"));
        await updates.Service.KeepChosenAsync("street");

        Assert.True(plan.IsOlder);
        Assert.Equal("1.0.0", installer.InstalledVersion("street"));
        Assert.Empty(await updates.Service.SystemsAsync());
        // The systems page still has it, for whoever changes their mind.
        Assert.Equal(CatalogState.Update, installer.StateOf(Assert.Single((await updates.Catalog.ListAsync())!.Systems)));
    }

    [Fact]
    public async Task ANewerCopyThanTheReleases_IsNotCalledOld_AndAListWithoutHashesGoesByTheVersion()
    {
        var installer = await InstallerAsync();
        await InstallAsync(installer, Street("1.2.0", "fixer"));

        var older = new TestUpdates(installer, ownList: ListOf(Street("1.1.0", "netrunner")));
        Assert.Empty(await older.Service.SystemsAsync());
        Assert.Equal(CatalogState.Newer, installer.StateOf((await older.Catalog.ListAsync())!.Systems[0]));

        var plain = new TestUpdates(installer, ownList: ListOf(Street("1.2.0", "netrunner"), withHash: false));
        Assert.Equal(CatalogState.Installed, installer.StateOf((await plain.Catalog.ListAsync())!.Systems[0]));
    }

    [Fact]
    public void AFolder_ItsArchive_AndAWindowsCheckout_AreTheSameContent()
    {
        var folder = Street("1.0.0", "fixer");
        var hash = SystemArchive.ContentHash(SystemArchive.AllFiles(folder, "1.0.0"));

        var unpacked = Path.Combine(_scratch, "unpacked");
        ZipFile.ExtractToDirectory(new MemoryStream(Pack(folder)), unpacked);
        var yaml = Path.Combine(unpacked, "system.yaml");
        File.WriteAllText(yaml, File.ReadAllText(yaml).Replace("\n", "\r\n"));
        File.WriteAllText(Path.Combine(unpacked, ".DS_Store"), "left by a file manager");

        Assert.Equal(hash, SystemArchive.ContentHash(SystemArchive.AllFiles(unpacked, "1.0.0")));
        File.AppendAllText(Path.Combine(unpacked, "packs", "core", "callings", "callings.yaml"), "- id: extra\n  name: Extra\n");
        Assert.NotEqual(hash, SystemArchive.ContentHash(SystemArchive.AllFiles(unpacked, "1.0.0")));
    }

    // ---- The app itself ----

    [Fact]
    public async Task TheApp_AsksOnceADay_AndSaysNothingAboutTheServer()
    {
        var clock = new Clock();
        var updates = new TestUpdates(await InstallerAsync(), clock: clock) { Respond = _ => Latest("v2.9.0") };

        await updates.Service.CheckIfDueAsync();
        await updates.Service.CheckIfDueAsync();

        var request = Assert.Single(updates.Requests);
        Assert.Equal(UpdateService.LatestUrl, request.RequestUri!.ToString());
        Assert.Equal("TTRPG.Codex/2.8.0", Assert.Single(request.Headers).Value.Single());
        Assert.Equal("2.9.0", (await updates.Service.NewsAsync()).NewVersion);

        clock.Now += TimeSpan.FromHours(25);
        await updates.Service.CheckIfDueAsync();
        Assert.Equal(2, updates.Requests.Count);
    }

    [Theory]
    [InlineData("v2.8.0")]
    [InlineData("v2.7.9")]
    [InlineData("v3.0.0-beta.1")]
    [InlineData("v9.9.9/../../../elsewhere")]
    public async Task WhatIsNotALaterRelease_IsNoNews(string tag)
    {
        var updates = new TestUpdates(await InstallerAsync()) { Respond = _ => Latest(tag) };

        await updates.Service.CheckNowAsync();

        Assert.Null((await updates.Service.NewsAsync()).NewVersion);
    }

    [Fact]
    public async Task AClosedVersion_IsNotMentionedAgain_ButTheNextOneIs()
    {
        var updates = new TestUpdates(await InstallerAsync()) { Respond = _ => Latest("v2.9.0") };
        await updates.Service.CheckNowAsync();

        await updates.Service.CloseVersionAsync("2.9.0");
        await updates.Service.CheckNowAsync();
        Assert.Null((await updates.Service.NewsAsync()).NewVersion);

        updates.Respond = _ => Latest("v2.10.0");
        await updates.Service.CheckNowAsync();
        Assert.Equal("2.10.0", (await updates.Service.NewsAsync()).NewVersion);
    }

    [Fact]
    public async Task WithNoInternet_ItGivesUpAfterThreeDays_SaysSoOnce_AndTryAgainStartsOver()
    {
        var clock = new Clock();
        var updates = new TestUpdates(await InstallerAsync(), clock: clock);
        for (var day = 1; day <= 6; day++)
        {
            await updates.Service.CheckIfDueAsync();
            Assert.Equal(day >= 3, (await updates.Service.NewsAsync()).FailedAt != null);
            clock.Now += TimeSpan.FromDays(1);
        }

        Assert.Equal(3, updates.Requests.Count);
        await updates.Service.CloseFailureAsync();
        Assert.Null((await updates.Service.NewsAsync()).FailedAt);

        updates.Respond = _ => Latest("v2.9.0");
        Assert.True(await updates.Service.CheckNowAsync());
        clock.Now += TimeSpan.FromDays(2);
        await updates.Service.CheckIfDueAsync();
        Assert.Equal(5, updates.Requests.Count);
    }

    [Fact]
    public async Task ItNeverAsks_BeforeTheServerIsSetUp_OrWhenTurnedOff_OrInABuildThatIsNoRelease()
    {
        var installer = await InstallerAsync();
        var fresh = new TestUpdates(installer, new InMemoryServerSettings());
        var off = new TestUpdates(installer, new InMemoryServerSettings(new ServerSettingsDocument
        {
            SetupDone = true, CheckForUpdates = false, Updates = new UpdateState { Latest = "9.0.0", Failures = 3, AskedAt = DateTime.UtcNow }
        }));
        var local = new TestUpdates(installer, checks: null);

        foreach (var updates in new[] { fresh, off, local })
        {
            await updates.Service.CheckIfDueAsync();
            Assert.Empty(updates.Requests);
            Assert.Equal(new UpdateNews(null, null), await updates.Service.NewsAsync());
        }
    }
}
