using Codex.Runtime;

namespace Codex.Persistence;

/// <summary>
/// What a sign-up claims (its name, perhaps the first admin's seat) before its account exists. Dispose it when the sign-up is over, however it ended: if no
/// account was made, refused half way or failed, the claims are given back, so the name is not taken for good by nobody.
/// </summary>
public sealed class SignUpClaims(IUserRepository users, UserDocument user) : IAsyncDisposable
{
    // The name as it is at the end: a taken one may have been replaced by another meanwhile.
    public async ValueTask DisposeAsync() => await users.ReleaseSignUpAsync(user.Username, user.Id);
}
