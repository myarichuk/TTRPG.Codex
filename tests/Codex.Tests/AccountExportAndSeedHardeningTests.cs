using System.Security.Claims;
using Codex.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests;

public class AccountExportAndSeedHardeningTests
{
    private static DefaultHttpContext SignedIn(string id) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Name, id) }, "test")),
        RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        Response = { Body = new MemoryStream() }
    };

    private static int StatusOf(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode ?? 200;

    /// <summary>Each export builds a whole archive in a temporary file, so one account builds one at a time.</summary>
    [Fact]
    public async Task ASecondExport_WhileOneIsBeingBuilt_IsRefused()
    {
        var release = new TaskCompletionSource();
        var written = 0;
        Task Slow(string userId, string name, Stream output, CancellationToken ct)
        {
            written++;
            return release.Task;
        }

        var context = SignedIn("export-ann");
        var first = AccountEndpoints.ExportAsync(context, Slow);
        var second = AccountEndpoints.ExportAsync(SignedIn("export-ann"), Slow);
        var other = AccountEndpoints.ExportAsync(SignedIn("export-bob"), Slow);
        release.SetResult();

        Assert.Equal(StatusCodes.Status429TooManyRequests, StatusOf(await second));
        var sent = await first;
        Assert.Equal(200, StatusOf(sent));
        Assert.Equal(200, StatusOf(await other));
        Assert.Equal(2, written);

        // The place is free again once the response has been sent.
        await sent.ExecuteAsync(context);
        Assert.Equal(200, StatusOf(await AccountEndpoints.ExportAsync(SignedIn("export-ann"), Slow)));
    }

    [Fact]
    public async Task AFailedExport_FreesThePlace()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AccountEndpoints.ExportAsync(SignedIn("export-cat"), (_, _, _, _) => throw new InvalidOperationException()));

        Assert.Equal(200, StatusOf(await AccountEndpoints.ExportAsync(SignedIn("export-cat"), (_, _, _, _) => Task.CompletedTask)));
    }

    /// <summary>The seeding endpoints make accounts for anyone who calls them: never on a server open to the internet, whatever a
    /// stray setting says.</summary>
    [Theory]
    [InlineData("false", true)]
    [InlineData("true", false)]
    public async Task TheTestSeedEndpoints_AreNotMappedWhileOpenToTheInternet(string exposed, bool mapped)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration[ExposurePolicy.ConfigKey] = exposed;
        await using var app = builder.Build();

        app.MapTestSeeding();

        Assert.Equal(mapped, ((IEndpointRouteBuilder)app).DataSources.Count > 0);
    }
}
