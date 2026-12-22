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

    public LoginPageTests()
    {
        Services.AddSingleton(users);
        Services.AddSingleton(Substitute.For<ICampaignRepository>());
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Codex:AdminUsername"] = "dm" }).Build());
        Services.AddSingleton(Substitute.For<IAuthenticationSchemeProvider>());
        Services.AddSingleton<IServerSettingsStore>(new InMemoryServerSettings(new ServerSettingsDocument()));
        Services.AddSingleton(attempts);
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
}
