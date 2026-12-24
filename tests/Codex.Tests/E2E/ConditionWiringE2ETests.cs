using System.Net.Http.Json;
using System.Text.Json;

namespace Codex.Tests.E2E;

/// <summary>CC3 of docs/CAMPAIGN_CONDITIONS_DESIGN.md, through the real app: the container hands the Library, the consistency checker and the world builder the one
/// <c>CampaignConditionsService</c> (their optional constructor parameter is filled, not left at the catalog fallback), and the table starts with the host's delegate.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class ConditionWiringE2ETests : IClassFixture<AppFixture>
{
    private readonly AppFixture _app;

    public ConditionWiringE2ETests(AppFixture app) => _app = app;

    [Fact]
    public async Task TheHosts_AreWiredToTheConditionsService_NotTheCatalogFallback_Async()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var wired = await _app.Http.GetFromJsonAsync<JsonElement>("/test/diagnostics/condition-wiring", cancel.Token);

        Assert.True(wired.GetProperty("library").GetBoolean());
        Assert.True(wired.GetProperty("consistency").GetBoolean());
        Assert.True(wired.GetProperty("worldBuilder").GetBoolean());
        Assert.True(wired.GetProperty("runtimeDefinitions").GetBoolean());
    }
}
