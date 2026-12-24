using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Raven.Client.Documents.Operations.CompareExchange;

namespace Codex.Tests;

/// <summary>A sign-up claims its name, and perhaps the first admin's seat, before its account exists. One that ends without an account must not keep them: nobody
/// could ever have that name, or, with the seat, no server without a configured admin could ever get one. But a claim whose sign-up is still under way is not free.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class SignUpClaimsTests(RavenDbFixture fixture) : IClassFixture<RavenDbFixture>
{
    private readonly string _name = "claims-" + Guid.NewGuid().ToString("N")[..8];

    /// <summary>The database as a server opens it. Opening it again is a restart: what the earlier process had under way is known to no one.</summary>
    private RavenDbService Start() => fixture.Open(_name);

    private static UserDocument User(string id, string name, params string[] roles) => new() { Id = id, Username = name, Roles = [UserRoles.Player, .. roles] };

    [Fact]
    public async Task ASignUpThatFails_LeavesItsNameAndTheSeatFree()
    {
        using var db = Start();
        var users = new RavenUserRepository(db);
        await Assert.ThrowsAsync<IOException>(async () =>
        {
            var user = User("u-1", "First choice");
            await using var claims = new SignUpClaims(users, user);
            user.Username = "Vex"; // as when the first choice was taken
            Assert.True(await users.TryReserveUsernameAsync(user.Username, user.Id));
            Assert.True(await users.TryClaimFirstAdminAsync(user.Id));
            throw new IOException("the disk is full");
        });

        Assert.True(await users.TryReserveUsernameAsync("vex", "u-2"));
        Assert.True(await users.TryClaimFirstAdminAsync("u-2"));
    }

    [Fact]
    public async Task ASignUpThatSucceeds_KeepsThem()
    {
        using var db = Start();
        var users = new RavenUserRepository(db);
        var user = User("u-1", "Vex", UserRoles.ServerAdmin);
        await using (new SignUpClaims(users, user))
        {
            Assert.True(await users.TryReserveUsernameAsync(user.Username, user.Id));
            Assert.True(await users.TryClaimFirstAdminAsync(user.Id));
            await users.CreateUserAsync(user);
        }

        Assert.False(await users.TryReserveUsernameAsync("vex", "u-2"));
        Assert.False(await users.TryClaimFirstAdminAsync("u-2"));
    }

    [Fact]
    public async Task Releasing_NeverTakesAnotherSignUpsClaims()
    {
        using var db = Start();
        var users = new RavenUserRepository(db);
        Assert.True(await users.TryReserveUsernameAsync("Vex", "u-1"));
        Assert.True(await users.TryClaimFirstAdminAsync("u-1"));

        await users.ReleaseSignUpAsync("Vex", "u-2");

        Assert.False(await users.TryReserveUsernameAsync("Vex", "u-2"));
        Assert.False(await users.TryClaimFirstAdminAsync("u-2"));
    }

    [Fact]
    public async Task ClaimsLeftByACrash_AreTakenOver_ByExactlyOneOfTwo()
    {
        using (var before = Start())
        {
            var crashed = new RavenUserRepository(before);
            Assert.True(await crashed.TryReserveUsernameAsync("Vex", "crashed"));
            Assert.True(await crashed.TryClaimFirstAdminAsync("crashed"));
        }

        using var db = Start();
        var users = new RavenUserRepository(db);
        var seats = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(() => users.TryClaimFirstAdminAsync("u-" + i))));
        var names = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(() => users.TryReserveUsernameAsync("vex", "u-" + i))));

        Assert.Single(seats, won => won);
        Assert.Single(names, won => won);
    }

    [Fact]
    public async Task AClaimOfASignUpStillUnderWay_IsNotFree()
    {
        using var db = Start();
        Assert.True(await new RavenUserRepository(db).TryClaimFirstAdminAsync("slow"));
        Assert.True(await new RavenUserRepository(db).TryReserveUsernameAsync("Vex", "slow"));

        // Its account is not stored yet, which is also what a crash leaves; taking it over here would make two admins, and two accounts of one name.
        Assert.False(await new RavenUserRepository(db).TryClaimFirstAdminAsync("fast"));
        Assert.False(await new RavenUserRepository(db).TryReserveUsernameAsync("vex", "fast"));
    }

    /// <summary>Signing in with another service, through the real endpoint: the seat is free when it looks, and someone else takes it before it asks.</summary>
    [Fact]
    public async Task AnExternalSignInRefusedAfterItsNameWasReserved_LeavesTheNameFree()
    {
        using var db = Start();
        var users = new RavenUserRepository(db);
        var settings = Substitute.For<IServerSettingsStore>();
        settings.GetAsync().Returns(new ServerSettingsDocument { SignUp = SignUpRule.InviteOnly });
        Assert.True(await users.TryClaimFirstAdminAsync("someone-else"));

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication("External").AddScheme<AuthenticationSchemeOptions, SignedInElsewhere>("External", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton<IUserRepository>(users);
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton(Substitute.For<ICampaignRepository>());
        // Only named by the other endpoints; never made here.
        builder.Services.AddSingleton<PersonalExport>();
        builder.Services.AddSingleton<AccountDeletion>();
        builder.Services.AddSingleton<AccountCheck>();
        await using var app = builder.Build();
        app.MapAccounts();
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });

        var answer = await http.GetAsync(app.Urls.First() + "/login/external-callback");

        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal("/login?error=invite-only", answer.Headers.Location!.ToString());
        Assert.Null((await db.Store.Operations.SendAsync(new GetCompareExchangeValueOperation<string>("usernames/vex")))?.Value);
        Assert.True(await users.TryReserveUsernameAsync("Vex", "u-2"));
        await app.StopAsync();
    }

    private sealed class SignedInElsewhere(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory log, UrlEncoder encoder)
        : SignInAuthenticationHandler<AuthenticationSchemeOptions>(options, log, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "ext-1"), new Claim(ClaimTypes.Name, "Vex")], "Google");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "External")));
        }

        protected override Task HandleSignInAsync(ClaimsPrincipal user, AuthenticationProperties? properties) => Task.CompletedTask;
        protected override Task HandleSignOutAsync(AuthenticationProperties? properties) => Task.CompletedTask;
    }
}
