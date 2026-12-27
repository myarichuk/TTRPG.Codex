using Codex.Core.AI;

namespace Codex.Tests;

public class AiPromptsTests
{
    [Theory]
    [InlineData(AiAudience.Players)]
    [InlineData(AiAudience.Dm)]
    public void ARecapInAnotherLanguage_KeepsTheLogsNames_AsTheLastWord(AiAudience audience)
    {
        var none = Array.Empty<string>();
        var (system, _) = AiPrompts.SessionSummary(new SessionSummaryRequest("Salt", "Test", "One", audience, none, none, none, Language: "ru"));
        Assert.Contains("Write the entire reply in Russian", system);
        Assert.EndsWith("never translated or respelled in another alphabet.", system);
    }

    [Fact]
    public void WikiPage_AboutAPerson_AsksForTheirHistory_AgreesWithTheCast_AndKeepsSecretsInDmBlocks()
    {
        var (system, user) = AiPrompts.WikiPage(new WikiPageRequest("Keeper Olm", "person", "Runs the lighthouse.", "",
            new[] { "Saltmere" }, new[] { "History of Keeper Olm (their character in the cast): Washed ashore as a child." }, "Saltmere Shadows"));

        Assert.Contains("their history", system);
        Assert.Contains(":::dm", system);
        Assert.Contains("never contradict", system);
        Assert.Contains("Washed ashore as a child.", user);
        Assert.Contains("[[Name]]", user);
        Assert.Contains("Saltmere", user);
    }

    [Fact]
    public void WikiPage_AboutAPlace_AsksForItsHistoryAndEncounters()
    {
        var (system, _) = AiPrompts.WikiPage(new WikiPageRequest("Lighthouse", "place", "", "", Array.Empty<string>(), Array.Empty<string>()));

        Assert.Contains("its history", system);
        Assert.Contains("encounters", system);
    }

    [Fact]
    public void WorldChat_WritesHistoriesAndKeepsSecretsInDmBlocks()
    {
        var prompt = AiPrompts.WorldChat(new WorldChatRequest("Fifth Edition", null, Array.Empty<string>()));

        Assert.Contains("their history", prompt);
        Assert.Contains("its history", prompt);
        Assert.Contains(":::dm", prompt);
    }

    [Fact]
    public void WorldChat_AsksAboutAWorldItKnowsNothingOf_Once_AndAvoidsStockNames()
    {
        var prompt = AiPrompts.WorldChat(new WorldChatRequest("Forged in the Dark", "fitd test", Array.Empty<string>()));

        Assert.Contains("do not invent the world alone", prompt);
        Assert.Contains("Ask this once", prompt);
        Assert.Contains("needs no such questions", prompt);
        Assert.Contains("nor a slight variation of one", prompt);
        Assert.Contains("name a published character, place or story, use it by its name", prompt); // the GM's own table: what they ask for is not refused
    }

    [Fact]
    public void WorldChat_KeepsWhatDiffersByCampaignAtTheEnd_SoTheStartIsTheSameForEveryCampaign()
    {
        // A provider's prompt cache reuses a prompt only as far as it is unchanged from the start; the instructions are long and the same
        // for every campaign, so what is particular to one (the game, the campaign's words, the outlines, the homebrew types) must come after them.
        var outline = Codex.Core.LiveTemplate.Sample("## Rumours\n- $rumour$");
        var one = AiPrompts.WorldChat(new WorldChatRequest("Fifth Edition", "Salt and Ash: a port.", new[] { "spell (Spell)" }, Creature: "monster", Outlines: new Dictionary<string, string> { ["place"] = outline }));
        var other = AiPrompts.WorldChat(new WorldChatRequest("Crews", "The Long Night.", Array.Empty<string>(), Creature: "foe"));

        var shared = 0;
        while (shared < Math.Min(one.Length, other.Length) && one[shared] == other[shared]) shared++;

        // Everything up to the instructions' last sentence is common; what differs is after it.
        var last = one.IndexOf("Do not fall back on the names", StringComparison.Ordinal);
        Assert.True(last > 5_000, "the instructions are the bulk of the prompt");
        Assert.True(shared > last, $"the prompts part at {shared}, inside the instructions that end at {last}");
        foreach (var particular in new[] { "Fifth Edition", "Salt and Ash", "Outline of a place", "Homebrew types", "generic monster" })
        {
            Assert.True(one.IndexOf(particular, StringComparison.Ordinal) > last, $"{particular} comes before the end of the instructions");
        }
    }

    [Fact]
    public void WikiPage_AndWorldChat_FollowTheDmsOutline_WhenThereIsOne()
    {
        var outline = Codex.Core.LiveTemplate.Sample("## Rumours\n- $rumour$\n\n## Stock\n$stock$");
        var (_, user) = AiPrompts.WikiPage(new WikiPageRequest("Mira's shop", "place", "", "", Array.Empty<string>(), Array.Empty<string>(), Structure: outline));
        var (_, without) = AiPrompts.WikiPage(new WikiPageRequest("Mira's shop", "place", "", "", Array.Empty<string>(), Array.Empty<string>()));
        var chat = AiPrompts.WorldChat(new WorldChatRequest("Fifth Edition", null, Array.Empty<string>(), Outlines: new Dictionary<string, string> { ["place"] = outline }));

        Assert.Contains("## Rumours\n- ‹rumour›\n\n## Stock\n‹stock›", user);
        Assert.Contains("in this order", user);
        Assert.DoesNotContain("outline", without);
        Assert.Contains("Outline of a place page:\n## Rumours", chat);
        Assert.DoesNotContain("Outline of a", AiPrompts.WorldChat(new WorldChatRequest("Fifth Edition", null, Array.Empty<string>())));
    }

    [Fact]
    public void PlayersVersion_GivesTheSecretAsTheDmsOnly_AndRevisesTheVersionThereIs()
    {
        var (system, user) = AiPrompts.PlayersVersion(new PlayersVersionRequest("Saltmere", "place", "The keeper runs the smugglers.", "A quiet village.", "Lights at night.", "", Language: "ru"));
        user = user.ReplaceLineEndings("\n"); // the prompt's lines end as the platform's do

        Assert.Contains("without giving it away", system);
        Assert.Contains("Never write lines that start with \":::\"", system);
        Assert.Contains("Russian", system);
        Assert.Contains("The secret (the game master's only; never state it):\nThe keeper runs the smugglers.", user);
        Assert.Contains("What the players already read on the page:\nA quiet village.", user);
        Assert.Contains("revise it", user);
        Assert.DoesNotContain("revise it", AiPrompts.PlayersVersion(new PlayersVersionRequest("Saltmere", "place", "S", "", null, "")).User);
    }

    [Fact]
    public void Rewrite_OfATextWithDmBlocks_KeepsThem()
    {
        var (system, _) = AiPrompts.Rewrite(new RewriteRequest("Aria", "character", Array.Empty<string>(), "Born at sea.\n:::dm\nSecret.\n:::", "", AiAudience.Players));
        Assert.Contains("Keep every one of them", system);
        var (plain, _) = AiPrompts.Rewrite(new RewriteRequest("Aria", "character", Array.Empty<string>(), "Born at sea.", "", AiAudience.Players));
        Assert.DoesNotContain(":::", plain);
    }

    [Fact]
    public void SessionSummary_PlayerAudience_AsksForInWorldRecapAndForbidsSecrets()
    {
        var (system, user) = AiPrompts.SessionSummary(new SessionSummaryRequest(
            "Greyharbour", "SRD", "Session one", AiAudience.Players,
            new[] { "10:00 [Damage] Goblin takes 7" }, new[] { "p2: We found the key" }, Array.Empty<string>()));

        Assert.Contains("players will read", system);
        Assert.Contains("never reveal anything the log marks as secret", system);
        Assert.Contains("Goblin takes 7", user);
        Assert.Contains("We found the key", user);
        Assert.DoesNotContain("Dice rolls", user);
    }

    [Fact]
    public void SessionSummary_DmAudience_IncludesPreviousSummaryAndSecretHeading()
    {
        var (system, user) = AiPrompts.SessionSummary(new SessionSummaryRequest(
            "Greyharbour", "SRD", "", AiAudience.Dm,
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "The mayor is the villain."));

        Assert.Contains("Secrets still hidden", system);
        Assert.Contains("The mayor is the villain.", user);
        Assert.Contains("The log is empty", user);
    }

    [Fact]
    public void Rewrite_PlayerAudience_KeepsSecretsOut()
    {
        var (system, user) = AiPrompts.Rewrite(new RewriteRequest("Aria", "player character", new[] { "Class: Fighter" }, "", "Make it grim", AiAudience.Players));

        Assert.Contains("read by the players", system);
        Assert.Contains("Class: Fighter", user);
        Assert.Contains("Make it grim", user);
        Assert.Contains("write it from the facts", user);
    }

    [Fact]
    public void LevelUp_ListsFeaturesAndSubclassChoices()
    {
        var (system, user) = AiPrompts.LevelUp(new LevelUpRequest("Aria", "SRD", "Fighter", null, 2, 3,
            new[] { "Strength: 16" }, new[] { "Fighter Subclass: choose one" }, Array.Empty<string>(), new[] { "Champion: crits on 19" }, null));

        Assert.Contains("level 2 to 3", system);
        Assert.Contains("Fighter Subclass", user);
        Assert.Contains("Champion", user);
    }

    [Fact]
    public void CreateCharacter_DescribesEveryFieldAndDemandsJson()
    {
        var (system, user) = AiPrompts.CreateCharacter(new CharacterConceptRequest(
            "A tired guard", "player character", "SRD",
            new[] { new FieldSpec("str", "Strength", "Number", null, 1, 30) },
            new[] { new FieldSpec("class", "Class", "EntityReference", new[] { "fighter (Fighter)" }, null, null) },
            "HP", "HP_Max"));

        Assert.Contains("ONE JSON object", system);
        Assert.Contains("str: Strength, 1-30", user);
        Assert.Contains("fighter (Fighter)", user);
        Assert.Contains("\"HP\"", user);
    }

    [Fact]
    public void CreateCharacter_AsksForAModifier_WhenTheAttributesAreModifiers_AndAScoreOtherwise()
    {
        var spec = new[] { new FieldSpec("str", "Strength", "Number", null, -5, 10) };
        CharacterConceptRequest Request(bool modifiers) => new("A tired guard", "player character", "demo", spec, Array.Empty<FieldSpec>(), "HP", "HP_Max", AttributesAreModifiers: modifiers);

        var (_, modifier) = AiPrompts.CreateCharacter(Request(true));
        Assert.Contains("str: Strength, -5 to +10", modifier);
        Assert.Contains("whole-number modifier (not a score", modifier);
        Assert.DoesNotContain("whole-number score", modifier);

        var (_, score) = AiPrompts.CreateCharacter(Request(false));
        Assert.Contains("str: Strength, -5-10", score);
        Assert.Contains("whole-number score", score);

        // A model that writes a score anyway is held to the range the sheet allows.
        using var doc = System.Text.Json.JsonDocument.Parse("14");
        Assert.Equal(10L, FieldCoercion.Coerce(doc.RootElement, spec[0]));
    }

    [Fact]
    public void Describe_PlayerAudience_StaysInWorldAndCarriesFacts()
    {
        var (system, user) = AiPrompts.Describe(new DescribeRequest("Bog Toad", "homebrew creature (Large beast)", "SRD 5.2.1",
            new[] { "Challenge Rating: 2", "Actions: Bite; Swallow" }, "", "", AiAudience.Players));

        Assert.Contains("Players will read this", system);
        Assert.Contains("SRD 5.2.1", system);
        Assert.Contains("Challenge Rating: 2", user);
        Assert.Contains("Write the description from the facts.", user);
    }

    [Fact]
    public void Describe_WithText_PolishesAndKeepsInstruction()
    {
        var (_, user) = AiPrompts.Describe(new DescribeRequest("Greyharbour", "place on the world map", "SRD", Array.Empty<string>(), "A grey port.", "mention the gulls", AiAudience.Dm));

        Assert.Contains("A grey port.", user);
        Assert.Contains("mention the gulls", user);
    }

    [Fact]
    public void Image_KeepsLetteringOutAndPicksAShot()
    {
        Assert.Contains("Full-figure portrait of Bog Toad", AiPrompts.Image("Bog Toad", "creature", "Warty and huge.", ArtShape.Tall));
        Assert.Contains("No text", AiPrompts.Image("Greyharbour", "place", null, ArtShape.Wide));
        Assert.StartsWith("Wide establishing view", AiPrompts.Image("Greyharbour", "place", null, ArtShape.Wide));
        Assert.StartsWith("Head-and-shoulders portrait", AiPrompts.Image("Aria Vell", "player character", null, ArtShape.Square));
    }
}
