using Codex.Core;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Codex.Core.AI;
using Codex.Rules;
using Codex.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// A page whose connection drops keeps its place on the server for half an hour, not the default three minutes: a phone
// locked mid-entry comes back to the same page with what was typed, instead of a reload (D9).
builder.Services.AddRazorComponents().AddInteractiveServerComponents(options =>
    options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(30))
    .AddHubOptions(Codex.Web.CircuitLimits.Apply);
builder.Services.AddSingleton<Codex.Localization.Localizer>();
builder.Services.AddCascadingAuthenticationState();

// Authentication: a local cookie scheme plus whichever external providers are configured.
var authBuilder = builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
})
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.LogoutPath = "/logout";
        // An account waiting for approval is signed in but may use nothing else (ServerAccess, the fallback policy below).
        options.AccessDeniedPath = Codex.Web.ServerAccess.WaitingPath;
        options.Events.OnValidatePrincipal = Codex.Web.AccountCheck.ValidateAsync;
    })
    .AddCookie("External", options =>
    {
        options.Cookie.Name = "ExternalAuthCookie";
        options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
    });

var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrEmpty(googleClientId) && !string.IsNullOrEmpty(googleClientSecret))
{
    authBuilder.AddGoogle(options =>
    {
        options.ClientId = googleClientId;
        options.ClientSecret = googleClientSecret;
        options.SignInScheme = "External";
        // Surface Google's own verification flag as a claim so the callback can decide
        // whether it's safe to auto-link this login to an existing local account by email.
        options.ClaimActions.MapJsonKey("email_verified", "email_verified");
    });
}

var appleClientId = builder.Configuration["Authentication:Apple:ClientId"];
var appleTeamId = builder.Configuration["Authentication:Apple:TeamId"];
var appleKeyId = builder.Configuration["Authentication:Apple:KeyId"];
var applePrivateKey = builder.Configuration["Authentication:Apple:PrivateKey"];
if (!string.IsNullOrEmpty(appleClientId) && !string.IsNullOrEmpty(appleTeamId) && !string.IsNullOrEmpty(appleKeyId) && !string.IsNullOrEmpty(applePrivateKey))
{
    authBuilder.AddApple(options =>
    {
        options.ClientId = appleClientId;
        options.KeyId = appleKeyId;
        options.TeamId = appleTeamId;

        if (System.IO.File.Exists(applePrivateKey))
        {
            options.UsePrivateKey(
                (keyId) => new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.GetDirectoryName(applePrivateKey) ?? ".").GetFileInfo(Path.GetFileName(applePrivateKey))
            );
        }
        else if (applePrivateKey.Contains("-----BEGIN") || applePrivateKey.Contains("-----END"))
        {
            // PEM content: hand it to the Apple handler in memory so the key never touches disk.
            options.UsePrivateKey(
                (keyId) => new Codex.Web.InMemoryPemFileInfo(applePrivateKey, $"apple_key_{keyId}.p8")
            );
        }

        options.SignInScheme = "External";
    });
}

builder.Services.AddAuthorization(options =>
{
    // Everything requires a signed-in user unless a page opts out with [AllowAnonymous].
    // Authorisation inside a campaign is per-campaign membership (CampaignAccess), not a role.
    // An account waiting for approval is signed in and may reach only the waiting page (docs/SERVER_ACCESS_AND_VAULT.md 3).
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireAssertion(context => !Codex.Web.ServerAccess.IsWaiting(context.User))
        .Build();
    options.AddPolicy(Codex.Web.ServerAccess.SignedIn, policy => policy.RequireAuthenticatedUser());
});
builder.Services.AddSingleton<Codex.Web.AccountCheck>();
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider, Codex.Web.AccountRevalidation>();
builder.Services.AddHttpContextAccessor();
// The pages that tell a visitor whether a password or an invite code is right get a ration per address. Always, not only
// when open to the internet (R13): on a LAN server the sign-in form is plain HTTP, and anyone on the network can reach it.
// This computer itself is not rationed; open to the internet, Funnel's visitors carry their own address (forwarded headers).
// A proxy the server was not told about hides its visitors' addresses, so they share one ration (ExposurePolicy.GuessBucket).
builder.Services.AddSingleton<LoginAttempts>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Identity.IPasswordHasher<Codex.Runtime.UserDocument>, Microsoft.AspNetCore.Identity.PasswordHasher<Codex.Runtime.UserDocument>>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(context =>
        Codex.Web.ExposurePolicy.IsGuessable(context.Request.Path) && Codex.Web.ExposurePolicy.GuessBucket(context) is { } bucket
            ? System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                bucket,
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                {
                    PermitLimit = Codex.Web.ExposurePolicy.GuessesPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                })
            : System.Threading.RateLimiting.RateLimitPartition.GetNoLimiter("open"));
});

// Persistence
// One absolute data folder and key ring for every way the server is started (DataFolders); older builds' data is brought
// across first, before anything creates the new folders.
var configuredDataDir = builder.Configuration["Codex:DataDirectory"];
var dataFolders = Codex.Web.DataFolders.Resolve(configuredDataDir, builder.Configuration["Codex:KeysDirectory"], builder.Environment.ContentRootPath);
var dataDir = dataFolders.Data;
IReadOnlyList<string> migrated;
try
{
    migrated = Codex.Web.LegacyDataMigration.Run(
        Codex.Web.LegacyDataMigration.Find(configuredDataDir, dataFolders, builder.Environment.ContentRootPath,
            Directory.GetCurrentDirectory(), Path.Combine(AppContext.BaseDirectory, "RavenDBServer")),
        dataFolders);
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("CODEX_STARTUP_ERROR: Could not move older data into '" + dataDir + "' (" + ex.Message + "). Shutting down.");
    Environment.Exit(1);
    return;
}

// The data folder is checked before anything writes to it (the Data Protection key folder below is made while services
// are registered): a read-only folder then stops the server with its plain message for the launcher, not a stack trace.
if (RavenDbService.CheckWritable(dataDir, dataFolders.Keys) is { } unwritable)
{
    // The launcher shows this line to the user (ServerController.StartupProblemPrefix).
    Console.Error.WriteLine("CODEX_STARTUP_ERROR: " + unwritable + " Shutting down.");
    Environment.Exit(1);
}

builder.Services.AddSingleton(sp => new RavenDbService(dataDir, logger: sp.GetRequiredService<ILogger<RavenDbService>>()));
builder.Services.AddSingleton<CampaignLifecycleHooks>();
builder.Services.AddSingleton<ICampaignRepository, CampaignRepository>();
builder.Services.AddSingleton<IActorRepository, ActorRepository>();
builder.Services.AddSingleton<IVaultRepository, RavenVaultRepository>();
builder.Services.AddSingleton<IUserRepository, RavenUserRepository>();
builder.Services.AddSingleton<AccountDeletion>();
// Scoped: the characters played elsewhere are read with the mentions, which are.
builder.Services.AddScoped<PersonalExport>();
builder.Services.AddScoped<PlayedCharacters>();
builder.Services.AddScoped<IPlayedCharacters>(sp => sp.GetRequiredService<PlayedCharacters>());
builder.Services.AddSingleton<IServerSettingsStore, RavenServerSettingsStore>();
builder.Services.AddSingleton<ISessionRepository, RavenSessionRepository>();
builder.Services.AddSingleton<INoteRepository, RavenNoteRepository>();
builder.Services.AddSingleton<IRegionRepository, RegionRepository>();
builder.Services.AddSingleton<IMapRepository>(sp => new RavenMapRepository(sp.GetRequiredService<RavenDbService>(), sp.GetRequiredService<StorageQuota>()));
builder.Services.AddSingleton<IFactRepository, FactRepository>();
builder.Services.AddSingleton<IEncounterRepository, RavenEncounterRepository>();
builder.Services.AddSingleton<IPreparedEncounterRepository, RavenPreparedEncounterRepository>();
// One instance under both names: the vault's accept raises the same HomebrewChanged the interface exposes.
builder.Services.AddSingleton<RavenHomebrewRepository>();
builder.Services.AddSingleton<IHomebrewRepository>(sp => sp.GetRequiredService<RavenHomebrewRepository>());
builder.Services.AddSingleton<IWikiRepository, RavenWikiRepository>();
builder.Services.AddSingleton<ITemplateRepository, RavenTemplateRepository>();
builder.Services.AddSingleton<ICampaignObjectsRepository, RavenCampaignObjectsRepository>();
builder.Services.AddSingleton<IConsistencyDismissalRepository, RavenConsistencyDismissalRepository>();
builder.Services.AddSingleton<IJournalRepository, RavenJournalRepository>();
builder.Services.AddSingleton<IWorldChatRepository, RavenWorldChatRepository>();
builder.Services.AddSingleton<StorageQuota>();
builder.Services.AddSingleton<IMediaStore, RavenMediaStore>();
builder.Services.AddSingleton<CampaignExportService>();
builder.Services.AddSingleton<BookSourceReader>();
// Pictures are decoded in a separate process (Codex.ImageWorker, built beside the server): a file that crashes the native decoder ends that
// process, not this one. Without the worker file the book keeps pictures as they are.
builder.Services.AddSingleton<IBookImageDecoder>(_ => new BookImageWorkerPool(BookImageWorkerLaunch.Beside(AppContext.BaseDirectory)));
builder.Services.AddSingleton(sp => new BookImageScaler(sp.GetRequiredService<IBookImageDecoder>()));
builder.Services.AddSingleton<BookArtReader>();
builder.Services.AddSingleton<IBookBuildRepository, RavenBookBuildRepository>();
builder.Services.AddSingleton<IBookArtRepository, RavenBookArtRepository>();
builder.Services.AddSingleton<IBookDraftRepository, RavenBookDraftRepository>();
builder.Services.AddScoped<Codex.Web.Book.BookArtService>();
builder.Services.AddScoped<Codex.Web.Book.BookDrafts>();
builder.Services.AddScoped<Codex.Web.Book.BookDraftAi>();
builder.Services.AddScoped<Codex.Web.Book.BookDraftMerges>();
// The server's copies of the web addresses a book's stylesheet names (docs/BOOK_EXPORT.md 41.14): its own client, public addresses only.
Codex.Web.Book.BookWebFetcher.Register(builder.Services);
builder.Services.AddSingleton<Codex.Web.Book.BookDraftWebs>();
builder.Services.AddSingleton<Codex.Web.Book.BookThemeCatalog>();
builder.Services.Configure<Codex.Web.Book.BookPdfOptions>(builder.Configuration.GetSection(Codex.Web.Book.BookPdfOptions.Section));
builder.Services.AddSingleton<Codex.Web.Book.BookPdf>();
builder.Services.AddSingleton<Codex.Web.Book.IBookModels, Codex.Web.Book.AiBookModels>();
builder.Services.AddSingleton<Codex.Web.Book.IBookImages, Codex.Web.Book.AiBookImages>();
// A singleton that must read a campaign's roles afresh for each request: it asks the (scoped) resolver through a scope of its own.
builder.Services.AddSingleton<Codex.Web.Book.BookGate>();
Func<string, string, Task<CampaignAccess?>> BookResolver(IServiceProvider sp) => async (campaignId, userId) =>
{
    using var scope = sp.CreateScope();
    return await scope.ServiceProvider.GetRequiredService<ICampaignAccessResolver>().ResolveAsync(campaignId, userId);
};
builder.Services.AddSingleton(sp => new Codex.Web.Book.BookArtDirection(
    sp.GetRequiredService<BookSourceReader>(), sp.GetRequiredService<IBookArtRepository>(), sp.GetRequiredService<Codex.Web.Book.IBookModels>(),
    BookResolver(sp), sp.GetRequiredService<Codex.Web.Book.BookGate>(), log: sp.GetRequiredService<ILoggerFactory>().CreateLogger<Codex.Web.Book.BookArtDirection>()));
builder.Services.AddSingleton(sp => new Codex.Web.Book.BookArtDrawing(
    sp.GetRequiredService<BookSourceReader>(), sp.GetRequiredService<IBookArtRepository>(), sp.GetRequiredService<Codex.Web.Book.IBookImages>(),
    BookResolver(sp), sp.GetRequiredService<Codex.Web.Book.BookGate>(), quota: sp.GetRequiredService<StorageQuota>()));
builder.Services.AddScoped<ICampaignAccessResolver, CampaignAccessResolver>();
builder.Services.AddScoped<ViewerClock>();

// Game systems and content
builder.Services.AddSingleton<ComponentRegistry>();
builder.Services.AddSingleton<ISystemCatalog>(sp => sp.GetRequiredService<PluginLoader>());
builder.Services.AddSingleton<IContentRegistry, ContentRegistry>();
builder.Services.AddSingleton<IContentPackLoader, YamlContentPackLoader>();
builder.Services.AddSingleton<PluginLoader>();
builder.Services.AddSingleton(sp => new SystemInstaller(sp.GetRequiredService<PluginLoader>(), sp.GetRequiredService<ICampaignRepository>(),
    builder.Configuration, sp.GetRequiredService<ILogger<SystemInstaller>>(),
    SystemInstaller.ResolveRoot(builder.Configuration, dataFolders, builder.Environment.ContentRootPath), sp.GetRequiredService<IUserRepository>()));
builder.Services.AddSingleton<ContentPackExporter>();
// It holds the (scoped) access resolver through a scope of its own, as BookGate's callers do: who holds a condition is asked of the campaign's owner, as its GM.
builder.Services.AddSingleton(sp => new CampaignConditionsService(sp.GetRequiredService<ISystemCatalog>(), sp.GetRequiredService<IHomebrewRepository>(),
    sp.GetRequiredService<ILogger<CampaignConditionsService>>(), sp.GetRequiredService<IActorRepository>(),
    async (campaignId, userId) =>
    {
        using var scope = sp.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICampaignAccessResolver>().ResolveAsync(campaignId, userId);
    },
    sp.GetRequiredService<ComponentRegistry>(), sp.GetRequiredService<CampaignRuntimeManager>(),
    sp.GetRequiredService<IRegionRepository>(), sp.GetRequiredService<IPreparedEncounterRepository>()));
builder.Services.AddSingleton<CampaignLibrary>();
builder.Services.AddScoped<MentionSources>();
builder.Services.AddScoped<TableNoteDrafts>();
builder.Services.AddScoped<PartyCardSource>();
builder.Services.AddScoped<VaultService>();
builder.Services.AddScoped<WorldChatSessions>();
builder.Services.AddSingleton<Codex.Runtime.CampaignRuntimeManager>();
builder.Services.AddHostedService<IdleRuntimeEvictionService>();
builder.Services.AddHostedService<SystemsWatchService>();
builder.Services.AddSingleton<JsonBackups>();
builder.Services.AddSingleton<BackupRestore>();
builder.Services.AddSingleton(new BackupStatus
{
    Folder = dataFolders.Backups,
    Enabled = builder.Configuration.GetValue("Codex:Backups:Enabled", true),
    Keep = Math.Max(1, builder.Configuration.GetValue("Codex:Backups:Keep", 7))
});
// One instance: the hosted daily run, and the About page's "Back up now".
builder.Services.AddSingleton<BackupService>();
builder.Services.AddHostedService(services => services.GetRequiredService<BackupService>());

// AI: the "AI" configuration section is the server-wide fallback provider; users set up their
// own OpenAI-compatible providers (OpenRouter by default) under /settings/ai, keys protected by
// Data Protection. Nothing is sent to a model unless someone clicks an AI button.
var aiConfig = new AIConfiguration();
builder.Configuration.GetSection("AI").Bind(aiConfig);
builder.Services.AddSingleton(aiConfig);
var aiImageConfig = new AIImageConfiguration();
builder.Configuration.GetSection("AIImage").Bind(aiImageConfig);
builder.Services.AddSingleton(aiImageConfig);
// The key ring sits beside the database (DataFolders), so cookies and stored AI keys stay readable whatever folder the
// server is started from (D12).
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(Codex.Web.DataProtectionKeys.Directory(dataFolders.Keys))
    .SetApplicationName(Codex.Web.DataProtectionKeys.ApplicationName);
builder.Services.AddSingleton<ServerAiUsage>();
// The model ids the AI settings page suggests: the bundled list, with an ai-models.json beside the data folder (or the
// file Codex:AiModelsFile names) merged over it. A mistake in that file is logged and the bundled list used, never fatal.
builder.Services.AddSingleton(sp =>
{
    var configured = builder.Configuration["Codex:AiModelsFile"];
    var path = string.IsNullOrWhiteSpace(configured)
        ? Path.Combine(Path.GetDirectoryName(dataFolders.Data) ?? dataFolders.Data, AiModelCatalog.FileName)
        : Path.GetFullPath(configured, builder.Environment.ContentRootPath);
    var catalog = AiModelCatalog.Load(path);
    if (catalog.Problem != null) sp.GetRequiredService<ILogger<AiModelCatalog>>().LogWarning("{Problem}", catalog.Problem);
    return catalog;
});
builder.Services.AddSingleton<OpenRouterModels>(sp => new OpenRouterModels(sp.GetRequiredService<IHttpClientFactory>(), log: sp.GetRequiredService<ILogger<OpenRouterModels>>(), baseUrl: builder.Configuration["Codex:OpenRouterModelsUrl"]));
builder.Services.AddSingleton<AiProviderService>();
builder.Services.AddSingleton<AiFeatures>();
builder.Services.AddSingleton<CharacterAssist>();
builder.Services.AddSingleton<CreationAdvisor>();
builder.Services.AddSingleton<RulesAdvisor>();
builder.Services.AddSingleton<WorldBuilderService>();
builder.Services.AddSingleton<ConsistencyService>();
builder.Services.AddSingleton<IssueRecheckLog>();
builder.Services.AddScoped<HomebrewImportService>();
builder.Services.AddSingleton<ArtService>();
builder.Services.AddSingleton<PlaceWikiSync>();
builder.Services.AddSingleton<CastService>();
builder.Services.AddSingleton<PreparedEncounterService>();

builder.Services.AddSignalR();
builder.Services.AddHttpClient();
AiProviderService.AddImageClient(builder.Services);
// The list of released systems: redirects are followed by SystemCatalog itself, and only to the hosts a release is served from.
builder.Services.AddHttpClient(SystemCatalog.ClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddSingleton(sp => new SystemCatalog(sp.GetRequiredService<IHttpClientFactory>(), builder.Configuration,
    sp.GetRequiredService<ILogger<SystemCatalog>>(), SystemCatalog.CurrentAppVersion(), SystemCatalog.IsReleaseBuild(),
    ownList: Path.Combine(AppContext.BaseDirectory, Codex.Rules.Systems.SystemCatalogFile.FileName)));
builder.Services.AddSingleton<UpdateService>();
builder.Services.AddHostedService(services => services.GetRequiredService<UpdateService>());

var app = builder.Build();

// A table running a system with sheet kinds reads the campaign's library (an item a handler names, a class a track's maximum
// reads), loaded once when the table starts.
{
    var library = app.Services.GetRequiredService<CampaignLibrary>();
    var runtimes = app.Services.GetRequiredService<Codex.Runtime.CampaignRuntimeManager>();
    runtimes.EntryResolvers = async (campaign, access, system) => await CachedEntryResolver.LoadAsync(library, campaign, access, system);
    // A running table reads the library again when the campaign's homebrew changes, so a corrected ability or script does not wait for the next session.
    app.Services.GetRequiredService<IHomebrewRepository>().HomebrewChanged += (campaignId, type) => _ = runtimes.RefreshEntriesAsync(campaignId);
    // The rules a table starts with are the campaign's: the system with the campaign's own conditions merged in.
    var conditions = app.Services.GetRequiredService<CampaignConditionsService>();
    runtimes.CampaignDefinitions = (campaign, baseDefinition) => conditions.MergedAsync(campaign, baseDefinition);
}

var logger = app.Services.GetRequiredService<ILogger<Program>>();
logger.LogInformation("Data folder: {DataFolder}; key ring: {KeyFolder}.", dataFolders.Data, dataFolders.Keys);
foreach (var line in migrated) logger.LogWarning("{Migration}", line);

app.Lifetime.ApplicationStarted.Register(() =>
{
    var addresses = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
        .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses;
    logger.LogInformation("Server running at: {Addresses}", addresses is { Count: > 0 } ? string.Join(", ", addresses) : "(unknown)");
});

// The tray launcher keeps this process's stdin open and closes it to ask for a clean stop (there is
// no portable signal for that on Windows); a line on it is a request (LauncherCommands). It also stops the server if the launcher itself dies.
if (app.Configuration.GetValue<bool>("Codex:StopOnStdinClose"))
{
    _ = Task.Run(async () =>
    {
        try
        {
            // Reading goes on whatever a request does, and while a backup is written: the end of stdin is what stops the server.
            while (await Console.In.ReadLineAsync() is { } line) _ = AnswerLauncherAsync(line);
        }
        catch (IOException)
        {
        }

        logger.LogInformation("Stdin closed: stopping.");
        app.Lifetime.StopApplication();
    });

    async Task AnswerLauncherAsync(string line)
    {
        try
        {
            var answer = await Codex.Web.LauncherCommands.AnswerAsync(line, app.Services.GetRequiredService<IUserRepository>(), app.Configuration,
                app.Services.GetRequiredService<CampaignRuntimeManager>(), app.Services.GetRequiredService<BackupService>());
            if (answer != null) Console.Out.WriteLine(answer);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The launcher's request failed.");
        }
    }
}

// The database is the app: without it nothing works, and a half-alive server that answers every request
// with a stack trace is worse than a clear failure. Check the folders and open the store now, before anything
// below reads from it, and stop with a message in the log (the launcher shows it) when that fails.
void StopIf((string? Problem, Exception? Error) failed)
{
    if (failed.Problem is not { } problem) return;
    logger.LogCritical(failed.Error, "{Problem} Shutting down.", problem);
    Console.Error.WriteLine(Codex.Web.StartupCheck.Line(problem));
    Environment.Exit(1);
}

ServerSettingsDocument? storedSettings = null;
StopIf(await Codex.Web.StartupCheck.RunAsync(
    () => RavenDbService.CheckWritable(dataDir, dataFolders.Keys),
    () => _ = app.Services.GetRequiredService<RavenDbService>().Store,
    async () => storedSettings = await app.Services.GetRequiredService<IServerSettingsStore>().GetAsync()));

// Load systems (compiled plugins and system.yaml files) and content packs once at startup.
using (var scope = app.Services.CreateScope())
{
    var loader = scope.ServiceProvider.GetRequiredService<PluginLoader>();
    var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
    // Systems installed from the app live in their own folder, read after the shipped and configured ones (overhaul step 10).
    var installer = scope.ServiceProvider.GetRequiredService<SystemInstaller>();
    installer.Prepare();
    var roots = ContentRoots.Resolve(app.Configuration, env.ContentRootPath).Append(installer.Root).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    logger.LogInformation("Loading systems and content packs from: {Roots}", string.Join(", ", roots));
    loader.ScriptsAllowed = SystemInstaller.ScriptsOn(app.Configuration, storedSettings!);
    await loader.LoadAndInitializeAsync(roots);
    logger.LogInformation("Loaded systems: {Systems}", string.Join(", ", loader.LoadedSystemIds));

    // One-time upgrades of stored documents; some need the systems, so they run after loading them.
    var store = scope.ServiceProvider.GetRequiredService<RavenDbService>().Store;
    StopIf(await Codex.Web.StartupCheck.RunAsync(() => null, () => { }, () =>
    {
        foreach (var line in Codex.Persistence.DatabaseUpgrades.Run(store, loader.GetDefinition)) logger.LogWarning("{Upgrade}", line);
        return Task.CompletedTask;
    }));
}

if (Codex.Web.ExposurePolicy.IsExposed(app.Configuration))
{
    // Open to the internet through Tailscale Funnel: its proxy runs on this machine and passes the visitor's
    // address and scheme in X-Forwarded-*. The default trusts only loopback, so nobody else can set them.
    app.UseForwardedHeaders(new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
    {
        ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
    });
}

app.UseRateLimiter();

// An address no page answers to gets the "not found" page, still as a 404, rather than the browser's own blank error. Only for someone
// opening a page: a picture, a script or an API call that is missing keeps its plain empty answer.
app.UseWhen(context => HttpMethods.IsGet(context.Request.Method) && context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase),
    pages => pages.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

// The launcher serves the DM on plain loopback HTTP beside the players' HTTPS address, so it turns the redirect off.
if (app.Configuration.GetValue("Codex:HttpsRedirect", true)) app.UseHttpsRedirection();

// Language: the culture cookie (set by /set-culture) wins; then the install-wide default the launcher
// passes as Codex:DefaultCulture; only without one does the browser's Accept-Language decide.
var configuredCulture = app.Configuration["Codex:DefaultCulture"];
var requestCultures = new RequestLocalizationOptions()
    .SetDefaultCulture(Codex.Localization.SupportedCultures.Normalize(configuredCulture))
    .AddSupportedCultures(Codex.Localization.SupportedCultures.Tags.ToArray())
    .AddSupportedUICultures(Codex.Localization.SupportedCultures.Tags.ToArray());
requestCultures.RequestCultureProviders.Clear();
requestCultures.RequestCultureProviders.Add(new CookieRequestCultureProvider());
if (string.IsNullOrWhiteSpace(configuredCulture))
    requestCultures.RequestCultureProviders.Add(new AcceptLanguageHeaderRequestCultureProvider());
app.UseRequestLocalization(requestCultures);

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Test-only seeding endpoints for the Playwright suites: opt-in via config, off by default, so a
// stray "Codex:EnableTestSeedEndpoint=true" can never leak into a real deployment's route table.
if (app.Configuration.GetValue<bool>("Codex:EnableTestSeedEndpoint"))
{
    Codex.Web.TestSeedEndpoints.MapTestSeeding(app);
}

Codex.Web.AccountEndpoints.MapAccounts(app);
Codex.Web.MediaEndpoints.MapMedia(app);
Codex.Web.PreviewEndpoints.MapPreviews(app);
Codex.Web.BookEndpoints.MapBooks(app);

// wwwroot under fingerprinted URLs (app.<hash>.css, through @Assets[...]) that the browser keeps for good: a new build is a new URL,
// so an update is never drawn with the previous styles or scripts (F28). Open to anyone: the sign-in page needs its styles.
app.MapStaticAssets().AllowAnonymous();
app.MapRazorComponents<Codex.Web.Components.App>().AddInteractiveServerRenderMode();

// A server made before approval and roles keeps its accounts approved and its campaign owners as Game Masters
// (docs/SERVER_ACCESS_AND_VAULT.md 3). Once; a new server has no accounts yet and starts with the setup.
if (await app.Services.GetRequiredService<IServerSettingsStore>().MoveExistingServerAsync())
{
    app.Logger.LogInformation("Existing accounts kept approved; campaign owners are Game Masters; sign-up now needs approval.");
}

// A forgotten password with no admin able to sign in (docs/SERVER_ACCESS_AND_VAULT.md 17): whoever can start the server with
// Codex:ResetPassword=<name> gets a one-time link in its log. Never a page that trusts "this computer": a proxy on it, or a web site
// open in its browser, can look the same.
if (app.Configuration["Codex:ResetPassword"] is { } resetName && !string.IsNullOrWhiteSpace(resetName))
{
    var users = app.Services.GetRequiredService<IUserRepository>();
    if (await users.GetUserByUsernameAsync(resetName.Trim()) is { } forgetful
        && await PasswordResets.IssueAsync(users, forgetful.Id, DateTime.UtcNow) is { } resetCode)
    {
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            // A wildcard address is no link; this computer reaches those as localhost.
            var address = app.Urls.FirstOrDefault() is { } url ? BindingAddress.Parse(url) : null;
            var host = address == null ? "http://localhost"
                : $"{address.Scheme}://{(address.Host is "*" or "+" or "0.0.0.0" or "[::]" ? "localhost" : address.Host)}:{address.Port}";
            app.Logger.LogWarning("Set a new password for {Username} here, once, within {Hours} hours: {Link}", forgetful.Username,
                PasswordResets.Lifetime.TotalHours, InviteLinks.BuildPasswordReset(host, null, forgetful.Id, resetCode));
        });
    }
    else
    {
        app.Logger.LogWarning("Codex:ResetPassword names {Username}, but there is no such account.", resetName);
    }
}

// Daily RavenDB backup into the data dir, beside the server's own JSON backups (BackupService). Best-effort: a backup that
// can't be configured must never keep the table from starting. The free RavenDB licence refuses it; that is expected, and
// the About page says so (D11).
var backupStatus = app.Services.GetRequiredService<BackupStatus>();
try
{
    using var backupScope = app.Services.CreateScope();
    await backupScope.ServiceProvider.GetRequiredService<RavenDbService>().EnsureScheduledBackupAsync(backupStatus.Folder);
    backupStatus.Database = DatabaseBackups.On;
}
catch (Exception ex) when (Codex.Web.Services.BackupFailures.IsLicenceRefusal(ex))
{
    backupStatus.Database = DatabaseBackups.NotLicensed;
    app.Logger.LogInformation("The RavenDB licence does not allow database backups; the daily JSON backup in {Folder} covers them.", backupStatus.Folder);
}
catch (Exception ex)
{
    backupStatus.Database = DatabaseBackups.Failed;
    app.Logger.LogError(ex, "Scheduled backup configuration failed; continuing without it.");
}

app.Run();
