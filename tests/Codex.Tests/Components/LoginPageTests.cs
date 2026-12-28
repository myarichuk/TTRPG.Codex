using System.Net;
using Bunit;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web;
using Codex.Web.Components.Pages;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>The sign-in form, which anyone who can reach the server may post to.</summary>
public sealed class LoginPageTests : ComponentTestBase
{
    private readonly IUserRepository users = Substitute.For<IUserRepository>();
    private readonly LoginAttempts attempts = new();
    private readonly IPasswordHasher<UserDocument> hasher = Substitute.For<IPasswordHasher<UserDocument>>();

    public LoginPageTests()
    {
        Services.AddSingleton(users);
        Services.AddSingleton(Substitute.For<ICampaignRepository>());
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Codex:AdminUsername"] = "dm" }).Build());
        Services.AddSingleton(Substitute.For<IAuthenticationSchemeProvider>());
        Services.AddSingleton<IServerSettingsStore>(new InMemoryServerSettings(new ServerSettingsDocument()));
        Services.AddSingleton(attempts);
        Services.AddSingleton(hasher);
    }

    private IRenderedComponent<Login> SignIn(string username, string password)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.66");
        var page = Render<Login>(p => p.AddCascadingValue<HttpContext>(http));
        page.Find("#username").Change(username);
        page.Find("#password").Change(password);
        page.Find("form").Submit();
        return page;
    }

    [Fact]
    public void SomeoneWithAnInvite_IsToldSo_AndOfferedAnAccountThatLeadsBackToIt()
    {
        const string invite = "/campaigns/join/kew5qpcf4sydq5h7ztoa7tjnwi";
        Services.GetRequiredService<NavigationManager>().NavigateTo("/login?returnUrl=" + Uri.EscapeDataString(invite));

        var page = Render<Login>(p => p.AddCascadingValue<HttpContext>(new DefaultHttpContext()));

        Assert.Contains("invited", page.Find(Id("login-invited")).TextContent);
        Assert.Equal("/register?returnUrl=" + Uri.EscapeDataString(invite), page.Find(Id("login-create-invited")).GetAttribute("href"));

        Services.GetRequiredService<NavigationManager>().NavigateTo("/login");
        Assert.Empty(Render<Login>(p => p.AddCascadingValue<HttpContext>(new DefaultHttpContext())).FindAll(Id("login-invited")));
    }

    [Fact]
    public void ANameNoAccountCouldHave_IsNeitherLookedUpNorCounted()
    {
        var name = new string('a', 100_000);
        for (var i = 0; i < LoginAttempts.MaxFailures + 1; i++)
        {
            var page = SignIn(name, "whatever");
            Assert.Single(page.FindAll(".status-error"));
        }

        users.DidNotReceiveWithAnyArgs().GetUserByUsernameAsync(default!);
        Assert.True(attempts.Allows(LoginAttempts.Key(name, "192.168.1.66")));
    }

    [Fact]
    public void AnAccountWithALongNameFromBeforeTheLimit_StillSignsInOrFailsAsUsual()
    {
        var name = new string('a', 200);
        SignIn(name, "whatever");

        users.Received(1).GetUserByUsernameAsync(name);
    }

    /// <summary>A name nobody has must cost the same password check as a name somebody has, or the time taken tells which names exist.</summary>
    [Fact]
    public void ANameNobodyHas_StillHasItsPasswordChecked()
    {
        var real = new PasswordHasher<UserDocument>();
        hasher.HashPassword(Arg.Any<UserDocument>(), Arg.Any<string>()).Returns(call => real.HashPassword(call.Arg<UserDocument>(), call.ArgAt<string>(1)));

        var page = SignIn("nobody", "Passw0rdOk");

        hasher.Received(1).VerifyHashedPassword(Arg.Any<UserDocument>(), Arg.Is<string>(hash => hash.Length > 0), "Passw0rdOk");
        Assert.Single(page.FindAll(".status-error"));
    }

    /// <summary>An account that signs in only with another service has no password; it must not answer faster either.</summary>
    [Fact]
    public void AnAccountWithNoPassword_CannotSignInWithOne_AndCostsTheSameCheck()
    {
        var real = new PasswordHasher<UserDocument>();
        hasher.HashPassword(Arg.Any<UserDocument>(), Arg.Any<string>()).Returns(call => real.HashPassword(call.Arg<UserDocument>(), call.ArgAt<string>(1)));
        hasher.VerifyHashedPassword(Arg.Any<UserDocument>(), Arg.Any<string>(), Arg.Any<string>()).Returns(PasswordVerificationResult.Success);
        users.GetUserByUsernameAsync("elsewhere").Returns(new UserDocument { Id = "u1", Username = "elsewhere" });

        var page = SignIn("elsewhere", "Passw0rdOk");

        hasher.Received(1).VerifyHashedPassword(Arg.Any<UserDocument>(), Arg.Is<string>(hash => hash.Length > 0), "Passw0rdOk");
        Assert.Single(page.FindAll(".status-error"));
    }
}
