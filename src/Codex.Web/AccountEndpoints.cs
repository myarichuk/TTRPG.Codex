using Codex.Persistence;
using Codex.Runtime;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Codex.Web;

/// <summary>Signing in and out, and the reader's language: the endpoints the sign-in pages post and link to.</summary>
public static class AccountEndpoints
{
    // Who has an export being built or sent: an archive of pictures is large, so one account gets one at a time.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Exporting = new(StringComparer.Ordinal);

    // The temporary file, whose closing (after the response, or after a failure) frees the account's place.
    private sealed class ExportFile(string userId) : FileStream(Path.GetTempFileName(), FileMode.Open, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous)
    {
        private bool freed;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!freed) Exporting.TryRemove(userId, out _);
            freed = true;
        }
    }

    /// <summary>The signed-in user's export, written by <paramref name="write"/> (user id, name, output).</summary>
    public static async Task<IResult> ExportAsync(HttpContext ctx, Func<string, string, Stream, CancellationToken, Task> write)
    {
        var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (userId == null) return Results.Unauthorized();
        var username = ctx.User.Identity?.Name ?? "account";
        if (!Exporting.TryAdd(userId, 0)) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        ExportFile file;
        try
        {
            file = new ExportFile(userId);
        }
        catch
        {
            Exporting.TryRemove(userId, out _);
            throw;
        }

        try
        {
            await write(userId, username, file, ctx.RequestAborted);
            file.Position = 0;
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }

        var name = string.Concat(username.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return Results.File(file, "application/zip", $"codex-{name}-{DateTime.UtcNow:yyyy-MM-dd}.zip");
    }

    public static void MapAccounts(this WebApplication app)
    {
        // Sign-out is a POST with an antiforgery token so a cross-site <img> can't log a user out.
        app.MapPost("/logout", async (HttpContext ctx, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
            }
            catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException)
            {
                return Results.BadRequest("Invalid antiforgery token.");
            }

            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/login");
        }).AllowAnonymous(); // an account waiting for approval must be able to sign out; the token still guards it

        // Changing language is harmless, so a plain GET (a link in the header and on the sign-in pages) is enough.
        // It sets the cookie, remembers the choice on the signed-in user, then returns to a local page.
        // Exporting your own data (docs/SERVER_ACCESS_AND_VAULT.md 15): built in a temporary file, since a zip of pictures can be large
        // and the response does not allow the zip writer's synchronous writes; the file goes when the response is done.
        app.MapGet("/account/export", (HttpContext ctx, PersonalExport export) =>
            ExportAsync(ctx, export.WriteAsync)).RequireAuthorization();

        // Deleting your own account (docs/SERVER_ACCESS_AND_VAULT.md 16): a form post, since only a request can clear the cookie. The
        // password says it is you (an account that signs in only elsewhere types its name), and every campaign you own goes to the
        // co-GM picked for it ("pass:<campaign id>").
        app.MapPost("/account/delete", async (HttpContext ctx, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, IUserRepository users,
            AccountDeletion deletion, AccountCheck check, IServerSettingsStore settings) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
            }
            catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException)
            {
                return Results.BadRequest("Invalid antiforgery token.");
            }

            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (userId == null || await users.GetUserByIdAsync(userId) is not { } user) return Results.Redirect("/login");
            var form = await ctx.Request.ReadFormAsync();
            if (!OwnDeletion.Confirms(user, form["confirm"].ToString())) return Results.LocalRedirect("/vault?delete=wrong");

            var result = await deletion.DeleteAsync(userId, null, OwnDeletion.NewOwnersFrom(form));
            check.Forget(userId);
            switch (result)
            {
                case AccountDeletionResult.Deleted:
                    await settings.LogAsync(new AdminLogDocument { ByUserId = userId, ByName = user.Username, Action = AdminAction.DeletedOwn, TargetName = user.Username });
                    await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return Results.LocalRedirect("/login?deleted=1");
                case AccountDeletionResult.LastAdmin:
                    return Results.LocalRedirect("/vault?delete=admin");
                case AccountDeletionResult.NotFound:
                    return Results.Redirect("/login");
                case AccountDeletionResult.StillOwns:
                    return Results.LocalRedirect("/vault?delete=meanwhile");
                default:
                    return Results.LocalRedirect("/vault?delete=owners");
            }
        }).RequireAuthorization();

        // Changing your own password (docs/SERVER_ACCESS_AND_VAULT.md 17): a form post, since only a request can give this browser the new
        // cookie that keeps it signed in while every other session ends.
        app.MapPost("/account/password", async (HttpContext ctx, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, IUserRepository users,
            AccountCheck check, LoginAttempts attempts) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
            }
            catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException)
            {
                return Results.BadRequest("Invalid antiforgery token.");
            }

            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (userId == null || await users.GetUserByIdAsync(userId) is not { } user) return Results.Redirect("/login");
            var form = await ctx.Request.ReadFormAsync();

            // The same count as the sign-in page's: a borrowed open browser is no way round it.
            var attempt = LoginAttempts.Key(user.Username, ExposurePolicy.ClientKey(ctx.Connection.RemoteIpAddress));
            if (!attempts.Allows(attempt)) return Results.LocalRedirect("/vault?password=many");

            var (result, changed) = await OwnPassword.ChangeAsync(users, user, form["current"], form["new"], form["repeat"]);
            if (result == OwnPassword.Wrong) attempts.Failed(attempt);
            if (changed != null)
            {
                check.Forget(userId);
                await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, UserPrincipal.For(changed));
            }

            return Results.LocalRedirect("/vault?password=" + result);
        }).RequireAuthorization();

        app.MapGet("/set-culture", async (string culture, string? returnUrl, HttpContext ctx, IUserRepository users) =>
        {
            var tag = Codex.Localization.SupportedCultures.Normalize(culture);
            Codex.Web.CultureCookie.Write(ctx, tag);

            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (userId is not null && await users.GetUserByIdAsync(userId) is { } user && user.Culture != tag)
            {
                await users.UpdateUserAsync(user.Id, stored => stored.Culture = tag);
            }

            return Results.LocalRedirect(Codex.Web.UrlHelper.IsLocalUrl(returnUrl) ? returnUrl! : "/");
        }).AllowAnonymous();

        app.MapGet("/login/external", async (string provider, string? returnUrl, Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider schemeProvider) =>
        {
            var registeredSchemes = (await schemeProvider.GetAllSchemesAsync()).Select(s => s.Name);
            if (!Codex.Web.ExternalLoginPolicy.IsRegisteredScheme(provider, registeredSchemes))
            {
                return Results.Redirect("/login?error=unknown-provider");
            }

            var properties = new Microsoft.AspNetCore.Authentication.AuthenticationProperties
            {
                RedirectUri = $"/login/external-callback?returnUrl={Uri.EscapeDataString(returnUrl ?? "/")}"
            };
            return Results.Challenge(properties, new[] { provider });
        }).AllowAnonymous();

        app.MapGet("/login/external-callback", async (HttpContext context, IUserRepository userRepository, ICampaignRepository campaignRepository, IConfiguration config, string? returnUrl) =>
        {
            var authenticateResult = await context.AuthenticateAsync("External");

            if (!authenticateResult.Succeeded || authenticateResult.Principal == null)
            {
                return Results.Redirect("/login?error=external-failed");
            }

            var principal = authenticateResult.Principal;
            var provider = Codex.Web.ExternalLoginPolicy.ProviderOf(authenticateResult.Properties, principal);
            var providerKey = principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                              ?? principal.FindFirst("sub")?.Value
                              ?? principal.FindFirst("id")?.Value;
            var email = principal.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;
            var name = principal.Identity?.Name ?? email;

            if (string.IsNullOrEmpty(provider) || string.IsNullOrEmpty(providerKey))
            {
                return Results.Redirect("/login?error=external-invalid");
            }

            var user = await userRepository.GetUserByExternalLoginAsync(provider, providerKey);

            // Only auto-link to an existing local account by email if the provider vouches the email is verified.
            if (user == null && !string.IsNullOrEmpty(email) && Codex.Web.ExternalLoginPolicy.IsEmailVerified(principal))
            {
                user = await userRepository.GetUserByEmailAsync(email);
                if (user != null)
                {
                    user = await userRepository.UpdateUserAsync(user.Id, stored =>
                    {
                        if (!stored.ExternalLogins.Any(e => e.Provider == provider && e.ProviderKey == providerKey))
                        {
                            stored.ExternalLogins.Add(new ExternalLogin { Provider = provider, ProviderKey = providerKey });
                        }
                    });
                }
            }

            var firstAdmin = false;
            if (user == null)
            {
                // The sign-up rule (docs/SERVER_ACCESS_AND_VAULT.md 3): open to the internet, only with a real invite.
                var exposed = Codex.Web.ExposurePolicy.IsExposed(config);
                var settingsStore = context.RequestServices.GetRequiredService<IServerSettingsStore>();
                var noAccounts = !await userRepository.AnyUsersExistAsync();
                var status = await Codex.Web.ServerAccess.NewAccountAsync(settingsStore, exposed, returnUrl, campaignRepository);
                // The very first account, made on this computer, is the admin's, whatever the rule says.
                var mayBeFirstAdmin = string.IsNullOrWhiteSpace(config["Codex:AdminUsername"]) && Codex.Web.ExposurePolicy.MayClaimFirstAdmin(exposed, context);
                // A server with no accounts takes only its admin's, from this computer; otherwise the rule decides.
                if (noAccounts ? !mayBeFirstAdmin : status == null)
                {
                    await context.SignOutAsync("External");
                    return Results.Redirect("/login?error=invite-only");
                }

                var baseUsername = !string.IsNullOrEmpty(name) ? name : ("User" + Guid.NewGuid().ToString().Substring(0, 8));
                user = new UserDocument
                {
                    Id = Guid.NewGuid().ToString(),
                    Username = baseUsername,
                    Email = email ?? "",
                    Roles = new List<string> { UserRoles.Player },
                    Status = status ?? AccountStatus.Pending,
                    CreatedAt = DateTime.UtcNow,
                    Culture = Codex.Localization.SupportedCultures.Normalize(System.Globalization.CultureInfo.CurrentUICulture.Name),
                    ExternalLogins = new List<ExternalLogin> { new ExternalLogin { Provider = provider, ProviderKey = providerKey } }
                };

                await using var claims = new SignUpClaims(userRepository, user); // given back below if no account is made
                var attempt = 0;
                while (!await userRepository.TryReserveUsernameAsync(user.Username, user.Id))
                {
                    attempt++;
                    user.Username = $"{baseUsername}_{Guid.NewGuid().ToString().Substring(0, 4)}";
                    if (attempt > 5)
                    {
                        return Results.Redirect("/login?error=no-username");
                    }
                }

                // The first account made on this computer runs the server, but never on an open one (R13). The name is the identity
                // provider's display name, which the person signing in chooses, so unlike the sign-up form it is never matched
                // against Codex:AdminUsername.
                if (mayBeFirstAdmin && await userRepository.TryClaimFirstAdminAsync(user.Id))
                {
                    user.Roles.Add(UserRoles.ServerAdmin);
                    user.Roles.Add(UserRoles.GameMaster);
                    user.Status = AccountStatus.Approved;
                    firstAdmin = !(await settingsStore.GetAsync()).SetupDone;
                }
                else if (status == null)
                {
                    // Someone else took the seat between the check and now.
                    await context.SignOutAsync("External");
                    return Results.Redirect("/login?error=invite-only");
                }

                await userRepository.CreateUserAsync(user);
            }
            else if (user.Status == AccountStatus.Disabled)
            {
                await context.SignOutAsync("External");
                return Results.Redirect("/login?error=disabled");
            }

            var newPrincipal = Codex.Web.UserPrincipal.For(user);

            await context.SignInAsync(Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme, newPrincipal);
            await context.SignOutAsync("External");
            if (user.Culture is not null)
                Codex.Web.CultureCookie.Write(context, user.Culture);

            if (!Codex.Web.UrlHelper.IsLocalUrl(returnUrl))
            {
                returnUrl = "/";
            }

            if (user.Status == AccountStatus.Pending && Codex.Web.ExposurePolicy.InviteCodeFrom(returnUrl) == null) return Results.Redirect(Codex.Web.ServerAccess.WaitingPath);
            if (firstAdmin) return Results.Redirect("/setup/server");
            return Results.LocalRedirect(returnUrl ?? "/");
        }).AllowAnonymous();
    }
}

/// <summary>Changing your own password while signed in (docs/SERVER_ACCESS_AND_VAULT.md 17).</summary>
public static class OwnPassword
{
    public const string Changed = "changed";
    public const string Wrong = "wrong";

    /// <summary>Stores the new password when <paramref name="current"/> is the account's and the new one will do, ending every session
    /// signed in before and any unused reset link. Returns the code the page explains (<see cref="MessageKey"/>), and the stored
    /// account when it changed.</summary>
    public static async Task<(string Result, UserDocument? User)> ChangeAsync(IUserRepository users, UserDocument user, string? current, string? password, string? repeat)
    {
        // An account that signs in only with another service has no password to say it is you.
        if (!OwnDeletion.HasPassword(user) || !OwnDeletion.Confirms(user, current)) return (Wrong, null);
        switch (PasswordRules.Problem(user.Username, password, repeat))
        {
            case null: break;
            case "Page.Register.Mismatch": return ("mismatch", null);
            case "Page.Register.TooShort": return ("short", null);
            default: return ("weak", null);
        }

        var verified = user.PasswordHash;
        var hash = new Microsoft.AspNetCore.Identity.PasswordHasher<UserDocument>().HashPassword(user, password!);
        var done = false;
        var stored = await users.UpdateUserAsync(user.Id, s =>
        {
            // Reset or changed since it was checked: the current password given is no longer the current one.
            done = s.PasswordHash == verified;
            if (!done) return;
            s.PasswordHash = hash;
            s.PasswordReset = null;
            s.SignInStamp = Guid.NewGuid().ToString("N");
        });
        return done && stored != null ? (Changed, stored) : (Wrong, null);
    }

    /// <summary>What a result code says, or null for one this server never sends.</summary>
    public static string? MessageKey(string? result) => result switch
    {
        Changed => "Vault.Password.Changed",
        Wrong => "Vault.Password.Wrong",
        "many" => "Page.Login.TooMany",
        "mismatch" => "Page.Register.Mismatch",
        "short" => "Page.Register.TooShort",
        "weak" => "Page.Register.Weak",
        _ => null
    };
}

/// <summary>What deleting your own account asks (docs/SERVER_ACCESS_AND_VAULT.md 16).</summary>
public static class OwnDeletion
{
    /// <summary>The form field naming who takes a campaign: this, then the campaign's id.</summary>
    public const string PassPrefix = "pass:";

    /// <summary>Whether <paramref name="typed"/> says it is <paramref name="user"/>: their password, or for an account with none (it signs
    /// in only with another service) their name.</summary>
    public static bool Confirms(UserDocument user, string? typed)
    {
        if (string.IsNullOrEmpty(typed)) return false;
        if (!HasPassword(user)) return string.Equals(typed.Trim(), user.Username, StringComparison.OrdinalIgnoreCase);
        var result = new Microsoft.AspNetCore.Identity.PasswordHasher<UserDocument>().VerifyHashedPassword(user, user.PasswordHash, typed);
        return result is Microsoft.AspNetCore.Identity.PasswordVerificationResult.Success or Microsoft.AspNetCore.Identity.PasswordVerificationResult.SuccessRehashNeeded;
    }

    public static bool HasPassword(UserDocument user) => !string.IsNullOrEmpty(user.PasswordHash);

    /// <summary>Who takes each campaign, from the form's <c>pass:&lt;campaign id&gt;</c> fields: campaign id to co-GM id.</summary>
    public static IReadOnlyDictionary<string, string> NewOwnersFrom(IEnumerable<KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues>> form) =>
        form.Where(f => f.Key.StartsWith(PassPrefix, StringComparison.Ordinal) && f.Key.Length > PassPrefix.Length && !string.IsNullOrEmpty(f.Value.ToString()))
            .ToDictionary(f => f.Key[PassPrefix.Length..], f => f.Value.ToString(), StringComparer.Ordinal);
}
