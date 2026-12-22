using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Web;

/// <summary>The Playwright suites' seeding endpoints (<see cref="TestSeedUser"/>, <see cref="TestSeedActor"/>). Mapped only when
/// <c>Codex:EnableTestSeedEndpoint</c> is on: they write accounts and campaigns for anyone who calls them.</summary>
public static class TestSeedEndpoints
{
    // A list (feats, inventory) arrives as a JSON array and is stored as the sheet keeps lists, not as its JSON text.
    private static object SheetValue(System.Text.Json.JsonElement element) => element.ValueKind switch
    {
        System.Text.Json.JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
        System.Text.Json.JsonValueKind.True => true,
        System.Text.Json.JsonValueKind.False => false,
        System.Text.Json.JsonValueKind.Array => element.EnumerateArray().Select(SheetValue).ToList(),
        System.Text.Json.JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => SheetValue(p.Value)),
        _ => element.ToString()
    };

    public static void MapTestSeeding(this WebApplication app)
    {
        if (ExposurePolicy.IsExposed(app.Configuration))
        {
            app.Logger.LogWarning("Codex:EnableTestSeedEndpoint is on, but the server is open to the internet: the test seeding endpoints are not mapped.");
            return;
        }

        app.Logger.LogWarning("Codex:EnableTestSeedEndpoint is on: anyone who can reach this server can write accounts and campaigns. It is for tests only.");

        // Whether the hosts of the campaign conditions (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.7) were handed the one service by the container, not the catalog fallback.
        app.MapGet("/test/diagnostics/condition-wiring", (Codex.Web.Services.CampaignLibrary library, Codex.Web.Services.ConsistencyService consistency,
            Codex.Web.Services.WorldBuilderService builder, Codex.Web.Services.CampaignConditionsService conditions, CampaignRuntimeManager runtimes) => Results.Ok(new
        {
            library = ReferenceEquals(library.Conditions, conditions),
            consistency = ReferenceEquals(consistency.Conditions, conditions),
            worldBuilder = ReferenceEquals(builder.Conditions, conditions),
            runtimeDefinitions = runtimes.CampaignDefinitions != null
        })).AllowAnonymous();

        // How many pages and components listen for a change of the campaign's rules right now: a page that is closed must have let go of it.
        app.MapGet("/test/diagnostics/rules-listeners", (CampaignRuntimeManager runtimes) =>
            Results.Ok(new
            {
                count = typeof(CampaignRuntimeManager).GetField(nameof(CampaignRuntimeManager.RulesChanged), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .GetValue(runtimes) is Delegate listeners ? listeners.GetInvocationList().Length : 0
            })).AllowAnonymous();

        app.MapPost("/test/seed/users", async (List<Codex.Web.TestSeedUser> users, IUserRepository userRepository, IServerSettingsStore settings) =>
        {
            // A seeded server skips the first-time setup and lets anyone sign up and create campaigns, as servers did before
            // approval and roles; a test of those rules sets them with /test/seed/settings.
            if (!(await settings.GetAsync()).SetupDone)
            {
                await settings.UpdateAsync(s =>
                {
                    s.SetupDone = true;
                    s.SignUp = SignUpRule.Open;
                    s.CampaignCreation = CampaignCreationRule.Anyone;
                    s.WebFetch = WebFetchRule.AnyPublic;
                });
            }

            foreach (var seed in users)
            {
                var user = new UserDocument { Id = seed.Id, Username = seed.Username, Roles = seed.Roles };
                user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<UserDocument>().HashPassword(user, seed.Password);
                await userRepository.TryReserveUsernameAsync(seed.Username, seed.Id);
                await userRepository.CreateUserAsync(user);
            }

            return Results.Ok();
        }).AllowAnonymous();

        app.MapPost("/test/seed/settings", async (ServerSettingsDocument wanted, IServerSettingsStore settings) =>
        {
            await settings.UpdateAsync(s =>
            {
                s.SetupDone = wanted.SetupDone;
                s.SignUp = wanted.SignUp;
                s.CampaignCreation = wanted.CampaignCreation;
                s.ServerAi = wanted.ServerAi;
                s.WebFetch = wanted.WebFetch;
                s.FetchSites = wanted.FetchSites.ToList();
            });
            return Results.Ok();
        }).AllowAnonymous();

        app.MapPost("/test/seed/actors", async (List<Codex.Web.TestSeedActor> actors, IActorRepository actorRepository, ICampaignRepository campaignRepository, ComponentRegistry componentRegistry, ISystemCatalog catalog) =>
        {
            foreach (var seed in actors)
            {
                var campaign = await campaignRepository.GetAsync(seed.CampaignId);
                var system = campaign != null ? catalog.GetDefinition(campaign.SystemId) : seed.SystemId != null ? catalog.GetDefinition(seed.SystemId) : null;
                var actor = new ActorDocument
                {
                    Id = seed.Id,
                    CampaignId = seed.CampaignId,
                    Kind = seed.Kind,
                    OwnerUserId = seed.OwnerUserId,
                    SystemId = seed.SystemId,
                    Carried = seed.Carried ?? new List<CarriedEntry>(),
                    Name = seed.Name,
                    Visibility = seed.Visibility,
                    PublicName = seed.PublicName,
                    PublicDescription = seed.PublicDescription,
                    Biography = seed.Biography,
                    HasPortrait = seed.HasPortrait,
                    PortraitVersion = seed.HasPortrait ? 1 : 0
                };

                foreach (var (key, value) in seed.Sheet ?? new Dictionary<string, object>())
                {
                    actor.Sheet[key] = value is System.Text.Json.JsonElement element ? SheetValue(element) : value;
                }

                foreach (var carried in actor.Carried)
                {
                    foreach (var key in carried.Properties.Keys.ToList())
                    {
                        if (carried.Properties[key] is System.Text.Json.JsonElement element) carried.Properties[key] = SheetValue(element);
                    }
                }

                var primary = SystemDefinition.PrimaryKeyOf(system);
                actor.Sheet[primary] = (long)seed.Hp;
                actor.Sheet[SystemDefinition.PoolMaxKey(system, primary)] = (long)seed.HpMax;
                ActorSheetSync.ApplySheetToState(actor, system, componentRegistry);
                await actorRepository.SaveAsync(actor);
            }

            return Results.Ok();
        }).AllowAnonymous();

        // A homebrew entry of a campaign (a campaign condition, say), saved as the campaign's owner would save it: through the repository, so its id and the merged definition's cache are as in the app.
        app.MapPost("/test/seed/homebrew", async (List<Codex.Web.TestSeedHomebrew> entries, ICampaignRepository campaignRepository, IHomebrewRepository homebrew, ICampaignAccessResolver resolver) =>
        {
            foreach (var seed in entries)
            {
                var campaign = await campaignRepository.GetAsync(seed.CampaignId);
                if (campaign == null) return Results.NotFound(seed.CampaignId);
                // An entry that is already there is changed, as the homebrew form would change it: this is how a test edits a condition while a page is open.
                var entry = (await homebrew.GetOfTypeForCampaignAsync(campaign.Id, seed.Type)).FirstOrDefault(e => e.EntryId == seed.EntryId) ?? new HomebrewEntryDocument();
                entry.CampaignId = campaign.Id;
                entry.SystemId = campaign.SystemId;
                entry.EntryId = seed.EntryId;
                entry.Type = seed.Type;
                entry.Name = seed.Name;
                entry.Description = seed.Description;
                entry.IsPublished = seed.IsPublished;
                entry.AuthorUserId = campaign.OwnerId;
                entry.Properties.Clear();
                foreach (var (key, value) in seed.Properties ?? new Dictionary<string, object>())
                {
                    entry.Properties[key] = value is System.Text.Json.JsonElement element ? SheetValue(element) : value;
                }

                if (await resolver.ResolveAsync(campaign.Id, campaign.OwnerId) is not { IsDm: true } owner || !await homebrew.TrySaveAsync(entry, owner)) return Results.BadRequest(seed.Name);
            }

            return Results.Ok();
        }).AllowAnonymous();

        // The session log isn't shown verbatim in any UI, so the e2e suite reads it back directly.
        app.MapGet("/test/inspect/session-events/{campaignId}", async (string campaignId, ICampaignRepository campaignRepository, ISessionRepository sessionRepository) =>
        {
            var campaign = await campaignRepository.GetAsync(campaignId);
            if (campaign?.CurrentSessionId == null)
            {
                return Results.Ok(Array.Empty<string>());
            }

            var session = await sessionRepository.GetAsync(campaign.CurrentSessionId);
            return Results.Ok(session?.Events.Select(e => e.Type).ToList() ?? new List<string>());
        }).AllowAnonymous();
    }
}
