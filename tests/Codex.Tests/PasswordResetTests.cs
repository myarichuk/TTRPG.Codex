using Codex.Persistence;
using Codex.Runtime;
using Codex.Web;
using Codex.Web.Services;
using Microsoft.Extensions.Configuration;

namespace Codex.Tests;

/// <summary>One-time password reset links (docs/SERVER_ACCESS_AND_VAULT.md 17), against the database.</summary>
public class PasswordResetTests(RavenDbFixture fixture) : IClassFixture<RavenDbFixture>
{
    private static readonly DateTime Now = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
    private readonly RavenUserRepository users = new(fixture.Open(fixture.DbName));

    private async Task<string> UserAsync()
    {
        var user = new UserDocument { Id = Guid.NewGuid().ToString(), Username = "u" + Guid.NewGuid().ToString("N")[..10], PasswordHash = "old", Roles = [UserRoles.Player] };
        await users.CreateUserAsync(user);
        return user.Id;
    }

    [Fact]
    public async Task ALink_SetsThePasswordOnce_AndIsStoredOnlyAsAHash()
    {
        var id = await UserAsync();
        var code = await PasswordResets.IssueAsync(users, id, Now);

        var waiting = await users.GetUserByIdAsync(id);
        Assert.Equal("old", waiting!.PasswordHash);
        Assert.NotEqual(code, waiting.PasswordReset!.CodeHash);

        Assert.Null(await PasswordResets.RedeemAsync(users, id, "wrong", "stolen", Now));
        Assert.Null(await PasswordResets.RedeemAsync(users, id, null, "stolen", Now));
        Assert.Equal("new", (await PasswordResets.RedeemAsync(users, id, code, "new", Now))!.PasswordHash);
        Assert.Null(await PasswordResets.RedeemAsync(users, id, code, "again", Now));
        Assert.Equal("new", (await users.GetUserByIdAsync(id))!.PasswordHash);
    }

    [Fact]
    public async Task OfTwoUsesAtOnce_OneWins()
    {
        var id = await UserAsync();
        var code = await PasswordResets.IssueAsync(users, id, Now);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => PasswordResets.RedeemAsync(users, id, code, "new" + i, Now)));
        var winner = Assert.Single(results, r => r != null);
        Assert.Equal(winner!.PasswordHash, (await users.GetUserByIdAsync(id))!.PasswordHash);
    }

    [Fact]
    public async Task AnOldLink_AReplacedLink_AndAnotherAccountsLink_DoNothing()
    {
        var (id, other) = (await UserAsync(), await UserAsync());
        var first = await PasswordResets.IssueAsync(users, id, Now);
        var second = await PasswordResets.IssueAsync(users, id, Now);
        Assert.Null(await PasswordResets.RedeemAsync(users, id, first, "x", Now));
        Assert.Null(await PasswordResets.RedeemAsync(users, other, second, "x", Now));
        Assert.Null(await PasswordResets.RedeemAsync(users, id, second, "x", Now + PasswordResets.Lifetime));
        Assert.NotNull(await PasswordResets.RedeemAsync(users, id, second, "x", Now + PasswordResets.Lifetime - TimeSpan.FromMinutes(1)));
        Assert.Null(await PasswordResets.IssueAsync(users, "nobody", Now));
    }

    [Fact]
    public async Task AReset_EndsTheSessionsSignedInBefore_ButMakingALinkDoesNot()
    {
        var id = await UserAsync();
        var before = UserPrincipal.For((await users.GetUserByIdAsync(id))!);
        var code = await PasswordResets.IssueAsync(users, id, Now);
        Assert.False(ServerAccess.IsStale(before, (await users.GetUserByIdAsync(id))!));

        var after = (await PasswordResets.RedeemAsync(users, id, code, "new", Now))!;
        Assert.True(ServerAccess.IsStale(before, after));
        Assert.False(ServerAccess.IsStale(UserPrincipal.For(after), after));
    }

    [Fact]
    public async Task TheLauncher_ListsTheAccounts_AndGetsALinkForTheOneItNames()
    {
        var memory = new Authentication.MockUserRepository();
        Task<string?> Ask(string line, bool local = true) => LauncherCommands.AnswerAsync(line, memory,
            new ConfigurationBuilder().AddInMemoryCollection([new("Authentication:EnableLocalLogin", local.ToString())]).Build());
        await memory.CreateUserAsync(new UserDocument { Id = "p", Username = "аня", Roles = [UserRoles.Player], Status = AccountStatus.Disabled });
        await memory.CreateUserAsync(new UserDocument { Id = "a", Username = "zed", Roles = [UserRoles.Player, UserRoles.ServerAdmin] });

        var list = (await Ask("1 list-accounts"))!;
        Assert.All(list, c => Assert.True(char.IsAscii(c)));
        Assert.Equal([new("a", "zed", true, false), new("p", "аня", false, true)],
            System.Text.Json.JsonSerializer.Deserialize<List<Codex.Launcher.LauncherAccount>>(list["CODEX_ANSWER: 1 ".Length..])!);

        Assert.StartsWith("CODEX_ANSWER: 2 /reset-password?user=p&code=", await Ask("2 reset-password p"));
        Assert.Equal("CODEX_ANSWER: 3 ", await Ask("3 reset-password nobody"));
        Assert.Equal("CODEX_ANSWER: 4 []", await Ask("4 list-accounts", local: false));
        Assert.Equal("CODEX_ANSWER: 5 ", await Ask("5 reset-password a", local: false));
        foreach (var other in new[] { "", "reset-password a", "6 delete a", "7 reset-password" }) Assert.Null(await Ask(other));
    }

    [Fact]
    public void TheLink_UsesTheAddressPlayersReach()
    {
        Assert.Equal("https://codex.example/reset-password?user=u%2F1&code=abc", InviteLinks.BuildPasswordReset("http://localhost:5183/", "https://codex.example/", "u/1", "abc"));
        Assert.Equal("http://localhost:5183/reset-password?user=u1&code=abc", InviteLinks.BuildPasswordReset("http://localhost:5183/", null, "u1", "abc"));
    }

    [Fact]
    public void AReset_ForgetsTheWrongGuesses()
    {
        var attempts = new LoginAttempts();
        var key = LoginAttempts.Key("ann", "10.0.0.2");
        for (var i = 0; i < LoginAttempts.MaxFailures; i++) attempts.Failed(key);
        Assert.False(attempts.Allows(key));
        attempts.Clear(key);
        Assert.True(attempts.Allows(key));
    }
}
