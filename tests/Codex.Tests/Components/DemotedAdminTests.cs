using System.Reflection;
using System.Security.Claims;
using Bunit;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web;
using Codex.Web.Components.Pages;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>An admin who is demoted keeps their open tabs; nothing in one of those may still act as an admin.</summary>
public sealed class DemotedAdminTests : ComponentTestBase, IClassFixture<RavenDbFixture>
{
    private readonly RavenDbService db;
    private readonly RavenUserRepository users;

    public DemotedAdminTests(RavenDbFixture fixture)
    {
        db = fixture.Open(fixture.DbName);
        users = new RavenUserRepository(db);
    }

    private sealed class Signed(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }

    private async Task<UserDocument> AccountAsync(AccountStatus status, params string[] roles)
    {
        var user = new UserDocument { Id = "users/" + Guid.NewGuid().ToString("N"), Username = "u" + Guid.NewGuid().ToString("N")[..10], Status = status, Roles = roles.ToList() };
        await users.CreateUserAsync(user);
        return user;
    }

    private Task DemoteAsync(UserDocument user) => users.UpdateUserAsync(user.Id, s => s.Roles.Remove(UserRoles.ServerAdmin));

    private IServerSettingsStore Page(UserDocument actor, SystemInstaller? installer = null)
    {
        var settings = new InMemoryServerSettings(new ServerSettingsDocument { SignUp = SignUpRule.Open });
        var vault = new RavenVaultRepository(db);
        var campaigns = new CampaignRepository(db, new NoOpSystemCatalog(), new ActorRepository(db), new RavenSessionRepository(db), new RavenNoteRepository(db),
            new RegionRepository(db), new FactRepository(db), new RavenHomebrewRepository(db), new RavenEncounterRepository(db), vaultRepository: vault);
        Services.AddSingleton<IUserRepository>(users);
        Services.AddSingleton<IServerSettingsStore>(settings);
        Services.AddSingleton(new AccountCheck(users));
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton<AuthenticationStateProvider>(new Signed(UserPrincipal.For(actor)));
        Services.AddSingleton(new AccountDeletion(db, campaigns, vault, users));
        Services.AddSingleton(new StorageQuota(db, settings));
        Services.AddSingleton(installer ?? Installer(campaigns));
        return settings;
    }

    private PluginLoader? loader;

    private SystemInstaller Installer(ICampaignRepository campaigns) => new(
        loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(new ContentRegistry())),
        campaigns, new ConfigurationBuilder().Build(), NullLogger<SystemInstaller>.Instance,
        Path.Combine(Path.GetTempPath(), "codex-demoted-" + Guid.NewGuid().ToString("N")[..8]), users);

    [Fact]
    public async Task TheAdminPage_RefusesAnActionFromSomeoneWhoIsNoLongerAnAdmin()
    {
        var actor = await AccountAsync(AccountStatus.Approved, UserRoles.ServerAdmin);
        var waiting = await AccountAsync(AccountStatus.Pending, UserRoles.Player);
        Page(actor);
        var page = Render<Admin>();
        page.WaitForElement(Id("account-approve"), TimeSpan.FromSeconds(30));

        await DemoteAsync(actor);
        page.Find(Id("account-approve")).Click();
        await Task.Delay(2000);

        Assert.Equal(AccountStatus.Pending, (await users.GetUserByIdAsync(waiting.Id))!.Status);
    }

    [Fact]
    public async Task TheSetupSteps_SaveNothingForSomeoneWhoIsNoLongerAnAdmin()
    {
        var actor = await AccountAsync(AccountStatus.Approved, UserRoles.ServerAdmin);
        var settings = Page(actor);
        var page = Render<SetupServer>();
        page.WaitForElement(Id("setup-skip"), TimeSpan.FromSeconds(30));

        await DemoteAsync(actor);
        page.Find(Id("setup-skip")).Click();
        await Task.Delay(2000);

        Assert.False((await settings.GetAsync()).SetupDone);
    }

    [Fact]
    public async Task TheInstaller_AsksTheStoredAccount_NotTheOpenPagesRoles()
    {
        var actor = await AccountAsync(AccountStatus.Approved, UserRoles.ServerAdmin);
        var principal = UserPrincipal.For(actor);
        var installer = Installer(Substitute.For<ICampaignRepository>());
        installer.Prepare();
        await loader!.LoadAndInitializeAsync(installer.Root);
        Assert.True((await installer.ReloadAsync(principal)).Succeeded);

        await DemoteAsync(actor);

        Assert.False((await installer.ReloadAsync(principal)).Succeeded);
        Assert.False((await installer.ApplyScriptsSettingAsync(new ServerSettingsDocument { SystemScripts = false }, principal)).Succeeded);
        Assert.False((await installer.RemoveAsync("anything", principal)).Succeeded);
        using var zip = new MemoryStream();
        Assert.Null(await installer.CheckAsync(zip, principal));
    }

    private async Task<ClaimsPrincipal> RevalidateAsync(ClaimsPrincipal circuit)
    {
        using var provider = new AccountRevalidation(NullLoggerFactory.Instance, new AccountCheck(users));
        provider.SetAuthenticationState(Task.FromResult(new AuthenticationState(circuit)));
        var check = typeof(AccountRevalidation).GetMethod("ValidateAuthenticationStateAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var valid = await (Task<bool>)check.Invoke(provider, [await provider.GetAuthenticationStateAsync(), CancellationToken.None])!;
        // What the provider does with a "no": the circuit is signed out.
        return valid ? (await provider.GetAuthenticationStateAsync()).User : new ClaimsPrincipal(new ClaimsIdentity());
    }

    [Fact]
    public async Task AnOpenPage_PicksUpARoleThatWasTakenOrGiven()
    {
        var actor = await AccountAsync(AccountStatus.Approved, UserRoles.ServerAdmin);
        var circuit = UserPrincipal.For(actor);
        await DemoteAsync(actor);

        var after = await RevalidateAsync(circuit);
        Assert.False(after.IsInRole(UserRoles.ServerAdmin));
        // Still signed in: a role change is not a sign-out.
        Assert.True(after.Identity!.IsAuthenticated);

        await users.UpdateUserAsync(actor.Id, s => s.Roles.Add(UserRoles.GameMaster));
        Assert.True((await RevalidateAsync(after)).IsInRole(UserRoles.GameMaster));

        await users.UpdateUserAsync(actor.Id, s => s.Status = AccountStatus.Disabled);
        Assert.False((await RevalidateAsync(after)).Identity!.IsAuthenticated);
    }
}
