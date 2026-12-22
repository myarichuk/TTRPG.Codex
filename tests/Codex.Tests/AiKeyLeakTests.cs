using System.Net;
using System.Text;
using Codex.Core.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Codex.Tests;

/// <summary>An AI service that repeats the key it was sent must not get it into the log or onto the screen (<see cref="AiKeyGuard"/>).</summary>
public class AiKeyLeakTests
{
    private const string Key = "sk-SECRET+SECRET/SECRET42";

    private sealed class Service(HttpStatusCode status, Func<string, string> body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var sent = request.Headers.Authorization?.Parameter ?? request.Headers.GetValues("x-api-key").Single();
            return Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request, Content = new StringContent(body(sent), Encoding.UTF8, "application/json") });
        }
    }

    private static string Json(string message) => System.Text.Json.JsonSerializer.Serialize(new { type = "error", error = new { type = "authentication_error", message } });

    private static async Task<Exception> FailAsync(string client, Func<string, string> body, HttpStatusCode status = HttpStatusCode.Unauthorized, string address = "https://ai.example/v1", string key = Key)
    {
        using var http = new HttpClient(new Service(status, body));
        var config = new AIConfiguration { Provider = client.Split(' ')[0], Endpoint = address, ModelId = "m", ApiKey = key, Http = http };
        return await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            if (client.EndsWith("image")) await AiImageGenerator.GenerateAsync(config, "x", ArtShape.Square, http);
            else if (client.EndsWith("stream")) await foreach (var _ in AIClientFactory.CreateClient(config)!.GetStreamingResponseAsync("hi")) { }
            else await AIClientFactory.CreateClient(config)!.GetResponseAsync("hi", new ChatOptions { Temperature = 0.5f });
        });
    }

    public static TheoryData<string> Clients => new() { "custom", "custom stream", "anthropic", "anthropic stream", "custom image", "openrouter image" };

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task AKeyTheServiceRepeats_IsNotInTheError_WhichStillSaysTheKeyWasRefused(string client)
    {
        // Plain, not JSON at all, and where a message is cut short: half a key is no better.
        foreach (var body in new Func<string, string>[] { k => Json("Bad key " + k), k => "Bad key " + k, k => Json(new string('x', 190) + k), k => Json(new string('x', 230) + k) })
        {
            var ex = await FailAsync(client, body);
            Assert.DoesNotContain("SECRET", ex.ToString());
            var failure = AiFailure.From(ex);
            Assert.Equal(AiFailureKind.Auth, failure.Kind);
            Assert.DoesNotContain("SECRET", failure.Detail);
        }

        Assert.Contains("Bad key [key hidden]", (await FailAsync(client, k => Json("Bad key " + k))).Message);
    }

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task AnErrorWithoutTheKey_IsTheServicesOwn(string client)
    {
        var ex = await FailAsync(client, _ => Json("No such model"), HttpStatusCode.NotFound);
        Assert.Contains("No such model", ex.Message);
        Assert.Equal(AiFailureKind.NotFound, AiFailure.From(ex).Kind);
        if (client.StartsWith("anthropic")) Assert.IsAssignableFrom<Anthropic.Exceptions.AnthropicApiException>(ex);
    }

    [Fact]
    public async Task AKeyInTheAddress_IsHidden_AndAStandInKeyGarblesNothing()
    {
        var ex = await FailAsync("anthropic", _ => Json("Bad key"), address: "https://ai.example/sk-SECRETSECRETSECRET42/v1", key: "none");
        Assert.DoesNotContain("SECRET", ex.ToString());
        Assert.Equal(AiFailureKind.Auth, AiFailure.From(ex).Kind);
        Assert.Contains("none of these", (await FailAsync("custom", _ => Json("none of these"), key: "none")).Message);
    }

    /// <summary>The factory's clients log each address they call, and a picture service's may hold the key.</summary>
    [Fact]
    public async Task ThePictureClient_DoesNotLogTheAddressesItCalls()
    {
        var lines = new List<string>();
        var services = new ServiceCollection().AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(new Lines(lines)));
        Codex.Web.Services.AiProviderService.AddImageClient(services).ConfigurePrimaryHttpMessageHandler(() => new Service(HttpStatusCode.OK, _ => "{}"));
        await using var provider = services.BuildServiceProvider();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://ai.example/sk-SECRETSECRETSECRET42/v1") { Headers = { { "x-api-key", Key } } };
        await provider.GetRequiredService<IHttpClientFactory>().CreateClient(Codex.Web.Services.AiProviderService.ImageClient).SendAsync(request);
        Assert.DoesNotContain(lines, l => l.Contains("SECRET"));
    }

    private sealed class Lines(List<string> lines) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string name) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<T>(T state) where T : notnull { lock (lines) lines.Add(state.ToString() ?? ""); return null; }
        public bool IsEnabled(LogLevel level) => true;
        public void Log<T>(LogLevel level, EventId id, T state, Exception? ex, Func<T, Exception?, string> text) { lock (lines) lines.Add(text(state, ex) + ex); }
    }
}
