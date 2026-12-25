using System.Text.Json;
using Codex.Core.AI;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using static Codex.Tests.WorldBuilderTests;

namespace Codex.Tests;

public class WorldChatGearCostTests
{
    [Fact]
    public async Task ATurnCountsTheCallsThatPickGear_TheOneWithNoUsableAnswerToo()
    {
        // The DM's own model, which only the gear picks reach here: the answer for Bram cannot be read, but was paid for.
        var asked = 0;
        await using var server = WebApplication.CreateSlimBuilder().Build();
        server.Urls.Add("http://127.0.0.1:0");
        server.MapPost("/v1/chat/completions", async (HttpRequest request) =>
        {
            var body = await new StreamReader(request.Body).ReadToEndAsync();
            Interlocked.Increment(ref asked);
            var content = body.Contains("Bram") ? "A hammer, I think." : """{"equipment": [{"id": "hammer", "quantity": 1, "equipped": true}]}""";
            return Results.Json(new
            {
                id = "x", @object = "chat.completion", created = 1, model = "m",
                choices = new[] { new { index = 0, message = new { role = "assistant", content }, finish_reason = "stop" } },
                usage = new { prompt_tokens = 1000, completion_tokens = 10, total_tokens = 1010, prompt_tokens_details = new { cached_tokens = 400 } }
            });
        });
        await server.StartAsync();

        var users = Substitute.For<IUserRepository>();
        var configuration = new ConfigurationBuilder().Build();
        var providers = new AiProviderService(new EphemeralDataProtectionProvider(), users, new AIConfiguration(), new AIImageConfiguration(),
            Substitute.For<IHttpClientFactory>(), NullLogger<AiProviderService>.Instance, configuration, new ServerAiUsage(configuration, NullLogger<ServerAiUsage>.Instance));
        users.GetUserByIdAsync(Dm.UserId).Returns(new UserDocument
        {
            Id = Dm.UserId,
            AiProviders = { new AiProviderConfig { Id = "p", Name = "mine", Kind = "openai", BaseUrl = server.Urls.First() + "/v1", ModelId = "m", ProtectedApiKey = providers.Protect(Dm.UserId, "none") } }
        });

        var registry = new ContentRegistry();
        registry.RegisterEntry(new ContentEntry { SystemId = "srd5e", Type = "equipment", Id = "hammer", Name = "Hammer" }, 0);
        var system = new SystemDefinition { Id = "srd5e", SheetRules = new SheetRules { Inventory = new InventoryRules() } };
        const string two = """{"entries": [{"ref": "n", "kind": "npc", "name": "Ilse", "text": "A smith.", "cast": true}, {"ref": "m", "kind": "npc", "name": "Bram", "text": "An innkeeper.", "cast": true}]}""";
        var model = new ScriptedModel(_ => Calls("c1", "propose_changes", two), _ => new ChatMessage(ChatRole.Assistant, "Ready."))
        {
            Usage = new UsageDetails { InputTokenCount = 5000, OutputTokenCount = 100 }
        };
        var chat = new WorldChat(ServiceWithModel(system, registry, providers).Service, () => Task.FromResult<IChatClient>(model), Campaign, Dm);

        await chat.SendAsync("A smith and an innkeeper.", _ => { }, CancellationToken.None);

        Assert.Equal("Hammer", Assert.Single(chat.Proposal!.Find("n")!.Gear!).Name);
        Assert.Empty(chat.Proposal.Find("m")!.Gear!);
        Assert.Equal(2, asked);
        var usage = chat.Lines[^1].Usage!;
        Assert.Equal(2 + 2, usage.Rounds);
        Assert.Equal((2 * 5000) + (2 * 1000), usage.InputTokens);
        Assert.Equal((2 * 100) + (2 * 10), usage.OutputTokens);
        Assert.Equal(2 * 400, usage.CacheReadTokens);
    }
}
