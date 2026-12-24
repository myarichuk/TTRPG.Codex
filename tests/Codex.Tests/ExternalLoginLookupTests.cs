using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Tests;

/// <summary>Every sign-in with another service starts by looking its account up in the database; the other tests of that flow use an in-memory stand-in, which
/// cannot tell that the database refuses the query.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class ExternalLoginLookupTests(RavenDbFixture fixture) : IClassFixture<RavenDbFixture>
{
    [Fact]
    public async Task AnAccountIsFound_ByItsServiceAndKeyTogether()
    {
        using var db = fixture.Open("external-" + Guid.NewGuid().ToString("N")[..8]);
        var users = new RavenUserRepository(db);
        // The same key at two services is two people; so is one person's key at a service another of their logins names.
        await users.CreateUserAsync(new UserDocument { Id = "g", Username = "g", ExternalLogins = { new ExternalLogin { Provider = "Google", ProviderKey = "42" }, new ExternalLogin { Provider = "Discord", ProviderKey = "7" } } });
        await users.CreateUserAsync(new UserDocument { Id = "d", Username = "d", ExternalLogins = { new ExternalLogin { Provider = "Discord", ProviderKey = "42" } } });
        Assert.True(await users.AnyUsersExistAsync()); // waits for the index the sign-ups are read through

        Assert.Equal("g", (await users.GetUserByExternalLoginAsync("Google", "42"))?.Id);
        Assert.Equal("d", (await users.GetUserByExternalLoginAsync("Discord", "42"))?.Id);
        Assert.Null(await users.GetUserByExternalLoginAsync("Google", "7"));
        Assert.Null(await users.GetUserByExternalLoginAsync("Google", "unknown"));
    }
}
