using Codex.Persistence;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>A systems list and an update check against a fake server: no test reaches the internet.</summary>
public sealed class TestUpdates : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = new();

    /// <summary>What the server answers; by default there is no internet.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => throw new HttpRequestException("offline");

    public SystemCatalog Catalog { get; }
    public UpdateService Service { get; }
    public IServerSettingsStore Settings { get; }

    public TestUpdates(SystemInstaller installer, IServerSettingsStore? settings = null, string version = "2.8.0", string? ownList = null, bool? checks = true, TimeProvider? clock = null)
    {
        var http = Substitute.For<IHttpClientFactory>();
        http.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(this, disposeHandler: false));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(checks == null ? new Dictionary<string, string?>() : new() { [UpdateService.CheckKey] = checks.ToString() }).Build();
        Settings = settings ?? new InMemoryServerSettings(new ServerSettingsDocument { SetupDone = true });
        Catalog = new SystemCatalog(http, configuration, NullLogger<SystemCatalog>.Instance, version, isRelease: true, clock, ownList);
        Service = new UpdateService(http, Catalog, installer, Settings, configuration, NullLogger<UpdateService>.Instance, clock);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(Respond(request));
    }
}
