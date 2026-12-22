using Codex.Runtime;
using Raven.Client.Documents;
using Raven.Client.Documents.Operations.CompareExchange;

namespace Codex.Persistence;

public class RavenUserRepository(RavenDbService dbService) : IUserRepository
{
    public async Task<UserDocument?> GetUserByUsernameAsync(string username)
    {
        using var session = dbService.Store.OpenAsyncSession();
        return await session.Query<UserDocument>().FirstOrDefaultAsync(u => u.Username == username);
    }

    public async Task<UserDocument?> GetUserByEmailAsync(string email)
    {
        using var session = dbService.Store.OpenAsyncSession();
        return await session.Query<UserDocument>().FirstOrDefaultAsync(u => u.Email == email);
    }

    public async Task<UserDocument?> GetUserByExternalLoginAsync(string provider, string providerKey)
    {
        using var session = dbService.Store.OpenAsyncSession();
        // By the key alone, the service compared here: the database refuses a query on two fields of one list entry.
        var withKey = await session.Query<UserDocument>().Where(u => u.ExternalLogins.Any(e => e.ProviderKey == providerKey)).ToListAsync();
        return withKey.FirstOrDefault(u => u.ExternalLogins.Any(e => e.Provider == provider && e.ProviderKey == providerKey));
    }

    public async Task<UserDocument?> GetUserByIdAsync(string id)
    {
        using var session = dbService.Store.OpenAsyncSession();
        return await session.LoadAsync<UserDocument>(id);
    }

    public async Task CreateUserAsync(UserDocument user)
    {
        using var session = dbService.Store.OpenAsyncSession();
        await session.StoreAsync(user);
        await session.SaveChangesAsync();
        dbService.SigningUp.TryRemove(user.Id, out _);
    }

    public Task<UserDocument?> UpdateUserAsync(string userId, Action<UserDocument> mutate) =>
        RavenUpdate.RunAsync(dbService, userId, mutate);

    public async Task<bool> AnyUsersExistAsync()
    {
        using var session = dbService.Store.OpenAsyncSession();
        return await session.Query<UserDocument>()
            .Customize(x => x.WaitForNonStaleResults())
            .AnyAsync();
    }

    public async Task<bool> TryClaimFirstAdminAsync(string userId)
    {
        using (var lookup = dbService.Store.OpenAsyncSession())
        {
            var adminExists = await lookup.Query<UserDocument>()
                .Customize(x => x.WaitForNonStaleResults())
                .AnyAsync(u => u.Roles.Contains(UserRoles.ServerAdmin));
            if (adminExists)
            {
                return false;
            }
        }

        return await ClaimAsync(FirstAdminKey, userId);
    }

    public Task<bool> TryReserveUsernameAsync(string username, string userId) => ClaimAsync(UsernameKey(username), userId);

    private const string FirstAdminKey = "server/first-admin";

    private static string UsernameKey(string username) => $"usernames/{username.Trim().ToLowerInvariant()}";

    // How long a sign-up may take between its first claim and its account. It takes moments; this only bounds what is remembered of one that never ended.
    private static readonly TimeSpan SignUpTime = TimeSpan.FromMinutes(10);

    /// <summary>Takes a compare-exchange key for an account about to be made. One someone holds is refused, unless its holder has no account and is not making
    /// one now: a sign-up that a crash cut short. That one is replaced at the index it was read at, so of two who find it only one takes it.</summary>
    private async Task<bool> ClaimAsync(string key, string userId)
    {
        // Remembered before the key is taken: whoever sees the key must see that its holder is still signing up. This server is the database's only client.
        var now = DateTime.UtcNow;
        foreach (var (id, since) in dbService.SigningUp)
        {
            if (now - since > SignUpTime) dbService.SigningUp.TryRemove(id, out _);
        }

        dbService.SigningUp[userId] = now;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var held = await dbService.Store.Operations.SendAsync(new GetCompareExchangeValueOperation<string>(key));
            if (held is { Value: { } holder } && await HasOrMakesAccountAsync(holder)) return false;
            var put = await dbService.Store.Operations.SendAsync(new PutCompareExchangeValueOperation<string>(key, userId, held?.Index ?? 0));
            if (put.Successful) return true;
        }

        return false;
    }

    // Asked in this order: an account is stored before its sign-up is forgotten, so one of the two always says so.
    private async Task<bool> HasOrMakesAccountAsync(string userId) =>
        dbService.SigningUp.ContainsKey(userId) || await GetUserByIdAsync(userId) != null;

    public async Task ReleaseSignUpAsync(string username, string userId)
    {
        // A save that failed on its way back may still have stored the account: its name is then its own.
        if (await GetUserByIdAsync(userId) == null)
        {
            await ReleaseAsync(UsernameKey(username), userId);
            await ReleaseAsync(FirstAdminKey, userId);
        }

        dbService.SigningUp.TryRemove(userId, out _);
    }

    private async Task ReleaseAsync(string key, string userId)
    {
        var held = await dbService.Store.Operations.SendAsync(new GetCompareExchangeValueOperation<string>(key));
        if (held != null && held.Value == userId)
        {
            await dbService.Store.Operations.SendAsync(new DeleteCompareExchangeValueOperation<string>(key, held.Index));
        }
    }

    public async Task<IReadOnlyList<UserDocument>> ListAsync()
    {
        using var session = dbService.Store.OpenAsyncSession();
        var all = new List<UserDocument>();
        await using var stream = await session.Advanced.StreamAsync(session.Query<UserDocument>());
        while (await stream.MoveNextAsync()) all.Add(stream.Current.Document);
        return all
            .OrderBy(u => u.Status == AccountStatus.Pending ? 0 : 1)
            .ThenBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<int> CountPendingAsync()
    {
        using var session = dbService.Store.OpenAsyncSession();
        return await session.Query<UserDocument>().CountAsync(u => u.Status == AccountStatus.Pending);
    }

    public async Task<bool> DeleteAsync(string userId)
    {
        string username;
        using (var session = dbService.Store.OpenAsyncSession())
        {
            var user = await session.LoadAsync<UserDocument>(userId);
            if (user == null) return false;
            username = user.Username;
            session.Delete(user);
            await session.SaveChangesAsync();
        }

        // The name is held by a compare-exchange value (TryReserveUsernameAsync); without this it stays taken for good.
        await ReleaseAsync(UsernameKey(username), userId);
        return true;
    }
}
