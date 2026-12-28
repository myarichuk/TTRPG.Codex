using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.AI;
using NSubstitute;

namespace Codex.Tests;

/// <summary>The quick lookup's "Ask the AI": what the model can read, for whom, and what the answer says was read.</summary>
public class RulesAdvisorTests
{
    private static readonly SystemDefinition Demo = Codex.Rules.Systems.SystemDefinitionLoader.Parse("""
        id: demo
        name: Demo
        entityTypes:
          - type: rule
            label: Rule
            folder: rules
            playerFacing: true
          - type: monster
            label: Creature
            folder: monsters
            playerFacing: false
        """);

    private static readonly CampaignDocument Campaign = new() { Id = "camp-1", SystemId = "demo" };

    private static CampaignAccess As(CampaignRole role) => new("camp-1", "user-1", role);

    private static RulesAdvisor Advisor()
    {
        var registry = new ContentRegistry();
        void Add(string type, string id, string name, string text) =>
            registry.RegisterEntry(new ContentEntry { Id = id, Type = type, SystemId = "demo", PackId = "base", Name = name, Description = text }, 0);
        Add("rule", "cover", "Cover", "Half cover gives +2 to AC.");
        Add("rule", "death-saving-throw", "Death Saving Throw", "Three successes and you are stable.");
        Add("rule", "saving-throw", "Saving Throw", "Roll a d20.");
        Add("monster", "lurker", "Lurker", "It hides behind cover.");
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("demo").Returns(Demo);
        catalog.GetDisplayName("demo").Returns("Demo");
        var homebrew = Substitute.For<IHomebrewRepository>();
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns([]);
        return new RulesAdvisor(new CampaignLibrary(registry, homebrew, catalog), catalog);
    }

    [Fact]
    public async Task TheAnswer_ListsTheEntriesThatWereRead_Once()
    {
        var model = new ScriptedModel(
            ScriptedModel.Call("search_library", "query", "cover"),
            ScriptedModel.Call("get_entry", "entry", "rule/cover"),
            ScriptedModel.Call("get_entry", "entry", "rule/cover"),
            ScriptedModel.Call("get_entry", "entry", "rule/no-such"),
            ScriptedModel.Say(" Half cover gives +2 to AC. "));

        var answer = await Advisor().AskAsync(Campaign, As(CampaignRole.DM), model, "What does half cover do?", "en", default);

        Assert.Equal("Half cover gives +2 to AC.", answer.Text);
        Assert.Equal(["cover"], answer.Read.Select(r => r.Entry.Id));
        Assert.Contains("monster/lurker", model.Results[0]);
        Assert.Contains("Half cover gives +2 to AC.", model.Results[1]);
        Assert.Contains("no Library entry rule/no-such", model.Results[3]);
    }

    [Fact]
    public async Task APlayersQuestion_ReadsOnlyWhatThePlayerMay()
    {
        var model = new ScriptedModel(
            ScriptedModel.Call("search_library", "query", "cover"),
            ScriptedModel.Call("get_entry", "entry", "monster/lurker"),
            ScriptedModel.Say("I can't say."));

        var answer = await Advisor().AskAsync(Campaign, As(CampaignRole.Player), model, "What hides behind cover?", "en", default);

        Assert.Empty(answer.Read);
        Assert.DoesNotContain("lurker", model.Results[0]);
        Assert.Contains("no Library entry monster/lurker", model.Results[1]);
        Assert.DoesNotContain("hides", model.Results[1]);
    }

    [Fact]
    public async Task WordsThatAreNowhereTogether_AreLookedForOneByOne_BestMatchFirst()
    {
        var found = (await Advisor().SearchAsync(Campaign, As(CampaignRole.DM), "death throws saving", null)).Split('\n');
        Assert.StartsWith("rule/death-saving-throw:", found[0]);
        Assert.Contains(found, l => l.StartsWith("rule/saving-throw:"));
        Assert.StartsWith("No Library entry matches", await Advisor().SearchAsync(Campaign, As(CampaignRole.DM), "zzz", null));
    }

    /// <summary>With the packs that ship: what Claude Haiku 5.5 got wrong when it was tried, because it was never shown the rule.</summary>
    [Fact]
    public async Task TheShippedLibrary_GivesTheModelWhatItMissed()
    {
        var registry = new ContentRegistry();
        var loader = new PluginLoader(Microsoft.Extensions.Logging.Abstractions.NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);
        var catalog = Substitute.For<ISystemCatalog>();
        catalog.GetDefinition("srd5e").Returns(loader.GetDefinition("srd5e"));
        catalog.GetDisplayName("srd5e").Returns("5E");
        var homebrew = Substitute.For<IHomebrewRepository>();
        homebrew.GetVisibleForCampaignAsync(Arg.Any<CampaignAccess>()).Returns([]);
        var advisor = new RulesAdvisor(new CampaignLibrary(registry, homebrew, catalog), catalog);
        var campaign = new CampaignDocument { Id = "camp-1", SystemId = "srd5e" };

        foreach (var words in new[] { "grapple", "grappled", "escape grapple" })
        {
            Assert.Contains("rule/grappling:", await advisor.SearchAsync(campaign, As(CampaignRole.DM), words, "en"));
        }

        foreach (var words in new[] { "spell slot", "one spell per turn", "bonus action spell" })
        {
            Assert.Contains("rule/one-spell-with-a-spell-slot-per-turn:", await advisor.SearchAsync(campaign, As(CampaignRole.DM), words, "en"));
        }

        foreach (var words in new[] { "casting time", "bonus action", "cast two spells" })
        {
            var found = await advisor.SearchAsync(campaign, As(CampaignRole.DM), words, "en");
            Assert.True(found.Contains("rule/casting-time:") || found.Contains("rule/one-spell-with-a-spell-slot-per-turn:"), words + "\n" + found);
        }

        var model = new ScriptedModel(ScriptedModel.Call("get_entry", "entry", "class/rogue"), ScriptedModel.Call("get_entry", "entry", "class/rogue"), ScriptedModel.Say("Half."));
        await advisor.AskAsync(campaign, As(CampaignRole.DM), model, "What does evasion do?", "en", default);
        Assert.Contains("Evasion", model.Results[0]);
        Assert.Contains("Stroke of Luck", model.Results[0]);

        var hebrew = new ScriptedModel(ScriptedModel.Call("get_entry", "entry", "class/rogue"), ScriptedModel.Say("x"));
        await advisor.AskAsync(campaign, As(CampaignRole.DM), hebrew, "?", "he", default);
        Assert.DoesNotContain("\\u05", hebrew.Results[0]);
    }

    /// <summary>A model that says what it is told to, turn by turn, and keeps what its tools gave back.</summary>
    private sealed class ScriptedModel(params ChatMessage[] turns) : IChatClient
    {
        private int next;

        public List<string> Results { get; } = new();

        public static ChatMessage Call(string tool, string argument, string value) =>
            new(ChatRole.Assistant, [new FunctionCallContent(Guid.NewGuid().ToString("N"), tool, new Dictionary<string, object?> { [argument] = value })]);

        public static ChatMessage Say(string text) => new(ChatRole.Assistant, text);

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (messages.Last().Contents.OfType<FunctionResultContent>().LastOrDefault() is { } result) Results.Add(result.Result?.ToString() ?? string.Empty);
            return Task.FromResult(new ChatResponse(turns[next++]));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
