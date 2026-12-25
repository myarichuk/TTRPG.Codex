using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using Codex.Persistence;
using Codex.Web.Services;
using Microsoft.Extensions.AI;
using OpenAI;
using Xunit;

namespace Codex.Tests;

/// <summary>How propose_changes reads what a model sends, broken calls included (seen from Claude Haiku 5.5 through OpenRouter, 2026-12-24).</summary>
public class ProposalToolTests
{
    private const string Varr = """[{"ref": "t", "kind": "wiki", "name": "Varr", "text": "A town."}]""";

    private static ProposalInput Read(string json) => ProposalTool.Read(JsonSerializer.Deserialize<Dictionary<string, object?>>(json)!);

    [Fact]
    public void TheParametersAreTheProposalsOwnFields()
    {
        var schema = new ProposalTool("propose_changes", "", _ => Task.FromResult("")).JsonSchema;

        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.Equal(new[] { "add", "summary", "region", "regionKind", "entries" }, schema.GetProperty("properties").EnumerateObject().Select(p => p.Name));
    }

    public static TheoryData<string> Shapes => new()
    {
        $$"""{"region": "The Coast", "entries": {{Varr}}}""",
        "{\"proposal\": {\"region\": \"The Coast\", \"entries\": " + Varr + "}}", // the shape before 2026-12-25, which stored chats show the model
        $$"""{"region": "The Coast", "entries": {{JsonSerializer.Serialize(Varr)}}}""",
        $$"""{"proposal": {{JsonSerializer.Serialize($$"""{"region": "The Coast", "entries": {{Varr}}}""")}}}"""
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void EveryReadableShape_GivesTheSameProposal(string arguments)
    {
        var read = Read(arguments);

        Assert.Equal("The Coast", read.Region);
        Assert.Equal("Varr", Assert.Single(read.Entries!).Name);
        Assert.Null(read.Add);
    }

    [Fact]
    public void AddBesideTheOldOuterObject_IsNotLost() => // lost, it would replace the waiting proposal
        Assert.True(Read("{\"add\": true, \"proposal\": {\"entries\": " + Varr + "}}").Add);

    [Fact]
    public void EntriesAsAStringThatIsNotJson_SaysSo() =>
        Assert.Contains("\"entries\" was sent as a string", Assert.Throws<InvalidOperationException>(() => Read("""{"entries": "[{"}""")).Message);

    // The start of each broken call as it came over the wire, and its ending.
    [Theory]
    [InlineData("{\"proposal\": \n<parameter name=\"entries\">[{\"ref\":\"t\",\"kind\":\"wiki\",\"name\":\"Varr\"}]}]}")]
    [InlineData("{\"proposal\": \n<parameter name=\"summary\">Adds a tavern., \"region\": \"The Coast\", \"entries\": \"[\\n{\\\"ref\\\":\\\"t\\\"}\\n]\"}")]
    public async Task ACallThatIsNotJson_IsAnsweredWithWhatIsWrong_AndTheNextOneStands(string broken)
    {
        var wire = new Wire(Call("c1", broken), Call("c2", $$"""{"region": "The Coast", "entries": {{Varr}}}"""), Say("Varr is ready to review."));
        var client = new OpenAIClient(new ApiKeyCredential("none"), new OpenAIClientOptions { Endpoint = new Uri("http://test.invalid/v1"), Transport = new HttpClientPipelineTransport(new HttpClient(wire)) });
        var chat = new WorldChat(WorldBuilderTests.ServiceWithPages(Array.Empty<WikiPageDocument>()).Service, () => Task.FromResult(client.GetChatClient("m").AsIChatClient()), WorldBuilderTests.Campaign, WorldBuilderTests.Dm);

        await chat.SendAsync("A town, please.", _ => { }, CancellationToken.None);

        Assert.Equal(3, wire.Sent.Count);
        var answer = JsonDocument.Parse(wire.Sent[1]).RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("content").ToString();
        Assert.Contains("not valid JSON", answer);
        Assert.Contains("'<' is an invalid start of a value", answer);
        Assert.DoesNotContain("missing a value for the required parameter", answer);
        Assert.Equal("Varr", Assert.Single(chat.Proposal!.Drafts).Name);
    }

    private static string Call(string id, string arguments) => Chunk(new { tool_calls = new[] { new { index = 0, id, type = "function", function = new { name = "propose_changes", arguments } } } }, "tool_calls");

    private static string Say(string text) => Chunk(new { content = text }, "stop");

    private static string Chunk(object delta, string finish)
    {
        static string Line(object d, string? f) => "data: " + JsonSerializer.Serialize(new { id = "x", @object = "chat.completion.chunk", created = 1, model = "m", choices = new[] { new { index = 0, delta = d, finish_reason = f } } }) + "\n\n";
        return Line(delta, null) + Line(new { }, finish) + "data: [DONE]\n\n";
    }

    private sealed class Wire(params string[] replies) : HttpMessageHandler
    {
        public List<string> Sent { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(replies[Sent.Count - 1], Encoding.UTF8, "text/event-stream") };
        }
    }
}
