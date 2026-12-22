using Codex.Runtime;
using Microsoft.Playwright;

namespace Codex.Tests.E2E;

/// <summary>The pages before sign-in, in a browser: the links between them, and a password reset from the admin page to signing in
/// (docs/SERVER_ACCESS_AND_VAULT.md 17).</summary>
[Collection("RavenDb")]
public class SignInPagesE2ETests(AppFixture app) : IClassFixture<AppFixture>
{
    private async Task<IPage> PageAsync()
    {
        var context = await app.Browser.NewContextAsync(new() { BaseURL = app.BaseUrl });
        return await context.NewPageAsync();
    }

    /// <summary>Blazor's enhanced navigation used to merge the next page into this one: the server's loading splash came back with it and
    /// covered the page, taking every click until a refresh. The chosen theme must stay too.</summary>
    [Fact]
    public async Task TheLinksBetweenSignInAndSignUp_LeaveAPageThatTakesClicks()
    {
        var page = await PageAsync();
        await page.AddInitScriptAsync("localStorage.setItem('codex-theme', 'light')");
        await page.GotoAsync("/login");
        await E2EHelpers.WaitForSplashGoneAsync(page);

        for (var round = 0; round < 2; round++)
        {
            await page.Locator("a[href^='/register']").ClickAsync(new() { Timeout = 15_000 });
            await Assertions.Expect(page.Locator("#confirmPassword")).ToBeVisibleAsync();
            // The real click below waits for the link to be uncovered, and fails if it never is.
            await page.Locator("a[href^='/login']").ClickAsync(new() { Timeout = 15_000 });
            await Assertions.Expect(page.Locator("#confirmPassword")).ToHaveCountAsync(0);
        }

        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("#confirmPassword")).ToBeVisibleAsync();
        Assert.Equal("light", await page.Locator("html").GetAttributeAsync("data-theme"));
        await page.Locator("#username").ClickAsync(new() { Timeout = 15_000 });
    }

    [Fact]
    public async Task AnAdminsResetLink_SetsANewPassword_AndEndsTheOldSession()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var (admin, player) = ("adm_" + tag, "pip_" + tag);
        await app.SeedUserAsync(admin, admin, "Admin-Pass-1", UserRoles.Player, UserRoles.ServerAdmin);
        await app.SeedUserAsync(player, player, "Old-Pass-1", UserRoles.Player);
        var (dm, pip, fresh) = (await PageAsync(), await PageAsync(), await PageAsync());
        await E2EHelpers.LoginAsync(pip, player, "Old-Pass-1");
        await E2EHelpers.LoginAsync(dm, admin, "Admin-Pass-1");

        await E2EHelpers.GotoInteractiveAsync(dm, "/admin");
        await dm.GetByTestId("account-" + player).GetByTestId("account-reset").ClickAsync();
        await Assertions.Expect(dm.GetByTestId("reset-link")).ToBeVisibleAsync();
        var link = await dm.GetByTestId("reset-link").InputValueAsync();

        // The link alone changes nothing.
        await pip.GotoAsync("/");
        Assert.DoesNotContain("/login", pip.Url);

        await fresh.GotoAsync(link);
        await E2EHelpers.WaitForSplashGoneAsync(fresh);
        await fresh.Locator("#password").FillAsync("New-Pass-1");
        await fresh.Locator("#confirmPassword").FillAsync("New-Pass-1");
        await fresh.GetByTestId("reset-save").ClickAsync();
        await Assertions.Expect(fresh.GetByTestId("login-password-reset")).ToBeVisibleAsync();
        await E2EHelpers.LoginAsync(fresh, player, "New-Pass-1");

        await pip.GotoAsync("/");
        await pip.WaitForURLAsync(url => url.Contains("/login"));
        await pip.GotoAsync(link);
        await Assertions.Expect(pip.GetByTestId("reset-invalid")).ToBeVisibleAsync();
    }
}
