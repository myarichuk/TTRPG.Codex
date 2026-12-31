using System.Text.Json;
using Codex.Core.WorldBuilder;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.AI;

namespace Codex.Tests;

/// <summary>A class and its subclasses made in one proposal: a subclass names its class by the entry beside it, and a character of the class is offered it once both are saved.</summary>
public class WorldBuilderSubclassTests
{
    private static readonly CampaignAccess Dm = WorldBuilderTests.Dm;

    public static TheoryData<string, string, string> Systems => new() { { "srd5e", "monk", "Monk" }, { "bfrd", "cleric", "Cleric" }, { "four-degrees", "bard-class", "Bard" } };

    private static CampaignDocument Campaign(string systemId) => new() { Id = WorldBuilderTests.Campaign.Id, OwnerId = WorldBuilderTests.Campaign.OwnerId, Name = "Salt and Ash", SystemId = systemId };

    private static async Task<(WorldBuilderTests.Saving Saving, SystemDefinition System, ContentRegistry Content)> ServiceAsync(string systemId, params HomebrewEntryDocument[] existing)
    {
        var (loader, content) = await AbilityScriptsTests.Shipped.Value;
        var system = loader.GetDefinition(systemId)!;
        return (WorldBuilderTests.ServiceFor(system, content, null, existing), system, content);
    }

    private static string Json(params object[] entries) => JsonSerializer.Serialize(new { entries });

    private static object Class(string name = "Tidecaller", string @ref = "c") => new { @ref, kind = "homebrew", type = "class", name, text = "Sea magic.", properties = new { hitDie = "d8" } };

    private static object Subclass(object? @class, string name = "Path of Brine", string @ref = "s") =>
        new { @ref, kind = "homebrew", type = "subclass", name, text = "Salt.", properties = @class == null ? (object)new { features = Array.Empty<object>() } : new { @class } };

    private static HomebrewEntryDocument Orphan() => new() { Id = "hb-o", Type = "subclass", EntryId = "path-of-brine", Name = "Path of Brine", SystemId = "srd5e", Description = "Salt." };

    [Theory]
    [InlineData("srd5e", "c")]
    [InlineData("srd5e", "Tidecaller")]
    [InlineData("srd5e", "tidecaller")]
    [InlineData("bfrd", "c")]
    [InlineData("four-degrees", "c")]
    public async Task ASubclassOfANewClass_IsOfferedToItsCharacters_WhicheverComesFirst(string systemId, string named)
    {
        foreach (var classFirst in new[] { true, false })
        {
            var (saving, system, content) = await ServiceAsync(systemId);
            var check = await saving.Service.CheckAsync(Campaign(systemId), Dm, classFirst ? Json(Class(), Subclass(named)) : Json(Subclass(named), Class()));
            Assert.Empty(check.Errors);
            Assert.DoesNotContain(check.Warnings, w => w.Contains("class"));

            await saving.Service.SaveAsync(Campaign(systemId), Dm, check.Bundle);

            Assert.Equal("tidecaller", saving.Entries.Single(e => e.Type == "subclass").Properties["class"]);
            var library = new AbilityScriptsTests.Library(content, systemId, saving.Entries.Select(e => e.ToEntry()).ToArray());
            var evaluation = new SheetRuleEngine(system, library).Recompute(new Dictionary<string, object> { ["kind"] = "character", ["class"] = "tidecaller", ["level"] = 3L, ["subclass"] = "path-of-brine" });
            Assert.DoesNotContain(evaluation.Violations, v => v.FieldKey == "subclass");
        }
    }

    [Theory, MemberData(nameof(Systems))]
    public async Task ASubclassOfABookClass_NamesItAsBefore_AlsoAsTheSearchListsIt(string systemId, string id, string name)
    {
        foreach (var written in new[] { id, name, $"class/{id}" })
        {
            var (saving, _, _) = await ServiceAsync(systemId);
            var check = await saving.Service.CheckAsync(Campaign(systemId), Dm, Json(Subclass(written)));
            Assert.Equal(id, check.Bundle.Drafts.Single().Properties["class"]);
        }
    }

    [Fact]
    public async Task ARenamedClass_AndOneWhoseNameIsTaken_KeepTheirSubclasses()
    {
        var taken = new HomebrewEntryDocument { Id = "hb-t", Type = "class", EntryId = "stormcaller", Name = "Stormcaller", SystemId = "srd5e" };
        var (saving, _, _) = await ServiceAsync("srd5e", taken);
        var bundle = (await saving.Service.CheckAsync(Campaign("srd5e"), Dm, Json(Class(), Subclass("c")))).Bundle;
        bundle.Find("c")!.Name = "Stormcaller";

        await saving.Service.SaveAsync(Campaign("srd5e"), Dm, bundle);

        Assert.Equal("stormcaller-2", saving.Entries.Single(e => e.Type == "class").EntryId);
        Assert.Equal("stormcaller-2", saving.Entries.Single(e => e.Type == "subclass").Properties["class"]);
    }

    [Fact]
    public async Task ASubclassAppliedAfterItsClassWasStored_StillGetsIt()
    {
        var stored = new HomebrewEntryDocument { Id = "hb-c", Type = "class", EntryId = "tidecaller-7", Name = "Tidecaller", SystemId = "srd5e" };
        var (saving, _, _) = await ServiceAsync("srd5e", stored);
        var bundle = (await saving.Service.CheckAsync(Campaign("srd5e"), Dm, Json(Class(), Subclass("c")))).Bundle;
        bundle.Find("c")!.SavedAs["homebrew"] = "hb-c"; // the first attempt got this far

        await saving.Service.SaveAsync(Campaign("srd5e"), Dm, bundle);

        Assert.Equal("tidecaller-7", Assert.Single(saving.Entries).Properties["class"]);
    }

    [Fact]
    public async Task LeavingOutTheClass_LeavesOutItsSubclasses_AndTickingOneBringsItBack()
    {
        var (saving, _, _) = await ServiceAsync("srd5e");
        var bundle = (await saving.Service.CheckAsync(Campaign("srd5e"), Dm, Json(Class(), Subclass("c"), Subclass("monk", "Way of Foam", "m")))).Bundle;

        Assert.Equal(new[] { "s" }, bundle.Skip(bundle.Find("c")!).Select(d => d.Ref));
        Assert.True(bundle.Find("m")!.Selected);
        Assert.Equal(new[] { "c" }, bundle.Select(bundle.Find("s")!).Select(d => d.Ref));
        Assert.True(bundle.Find("c")!.Selected);
    }

    [Theory]
    [InlineData(null, "has no class, so no character is ever offered it")]
    [InlineData("Nobody", "class 'Nobody' is neither a class in the Library nor the ref of a class entry in this proposal")]
    public async Task ASubclassWithNoClass_IsSaid(string? named, string expected)
    {
        var (saving, _, _) = await ServiceAsync("srd5e");
        var check = await saving.Service.CheckAsync(Campaign("srd5e"), Dm, Json(Subclass(named)));

        Assert.Empty(check.Errors);
        Assert.Contains(check.Warnings, w => w.Contains(expected));
        Assert.False(check.Bundle.Drafts.Single().Properties.ContainsKey("class"));
    }

    [Fact]
    public async Task AnEdit_GivesAnOrphanedSubclassItsNewClass_AndOneThatNamesNothingIsRefused()
    {
        object Edit(string named) => new { @ref = "e", kind = "edit", target = "existing:homebrew:subclass/path-of-brine", properties = new { @class = named } };
        var orphan = Orphan();
        var (saving, _, _) = await ServiceAsync("srd5e", orphan);

        Assert.Contains((await saving.Service.CheckAsync(Campaign("srd5e"), Dm, Json(Edit("Nobody")))).Errors, e => e.Contains("the edit changes nothing"));

        var check = await saving.Service.CheckAsync(Campaign("srd5e"), Dm, Json(Edit("c"), Class()));
        Assert.Empty(check.Errors);
        await saving.Service.SaveAsync(Campaign("srd5e"), Dm, check.Bundle);
        Assert.Equal("tidecaller", orphan.Properties["class"]);
    }

    [Fact]
    public async Task AListOfReferences_MixesNewAndBookEntries_AndDropsOneThatIsNotSaved()
    {
        var (saving, _, _) = await ServiceAsync("srd5e");
        object caster = new { @ref = "k", kind = "homebrew", type = "class", name = "Kelp Mage", text = "x", properties = new { spellLists = new[] { "wizard", "c" } } };
        var bundle = (await saving.Service.CheckAsync(Campaign("srd5e"), Dm, Json(caster, Class()))).Bundle;
        bundle.Find("c")!.Selected = false;

        await saving.Service.SaveAsync(Campaign("srd5e"), Dm, bundle);

        Assert.Equal(new object[] { "wizard" }, Assert.IsAssignableFrom<IEnumerable<object>>(Assert.Single(saving.Entries).Properties["spellLists"]));
    }

    [Theory]
    [InlineData("srd5e", 3)]
    [InlineData("bfrd", 3)]
    [InlineData("four-degrees", 1)]
    public async Task TheFieldsOfAClass_TellTheModelToWriteItsSubclasses(string systemId, int level)
    {
        var (saving, _, _) = await ServiceAsync(systemId);

        var fields = await saving.Service.HomebrewFieldsAsync(Campaign(systemId), Dm, "class");
        Assert.Contains($"of type \"subclass\" at level {level}", fields);
        Assert.Contains("write between 2 and 5 with every new class", fields);
        Assert.Contains("or the ref of a class entry in the same proposal", await saving.Service.HomebrewFieldsAsync(Campaign(systemId), Dm, "subclass"));
    }

    [Fact]
    public async Task FiveSubclasses_AddedToTheWaitingProposalInParts_AllKeepTheirClass()
    {
        static string Call(bool add, params object[] entries) => JsonSerializer.Serialize(new { proposal = new { add, entries } });
        var (saving, _, _) = await ServiceAsync("srd5e");
        var model = new WorldBuilderTests.ScriptedModel(
            _ => WorldBuilderTests.Calls("1", "propose_changes", Call(false, Class(), Subclass("c", "Brine", "s1"), Subclass("c", "Foam", "s2"))),
            _ => WorldBuilderTests.Calls("2", "propose_changes", Call(true, Subclass("c", "Kelp", "s3"), Subclass("c", "Storm", "s4"))),
            _ => WorldBuilderTests.Calls("3", "propose_changes", Call(true, Subclass("c", "Abyss", "s5"))),
            _ => new ChatMessage(ChatRole.Assistant, "Ready."));
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), Campaign("srd5e"), Dm);

        await chat.SendAsync("A sea mage class, please.", _ => { }, CancellationToken.None);
        await saving.Service.SaveAsync(Campaign("srd5e"), Dm, chat.Proposal!);

        var subclasses = saving.Entries.Where(e => e.Type == "subclass").ToList();
        Assert.Equal(5, subclasses.Count);
        Assert.All(subclasses, s => Assert.Equal("tidecaller", s.Properties["class"]));
    }

    [Fact]
    public async Task OnlyAFieldTheSheetMatches_MustBeFilled()
    {
        var (_, system, _) = await ServiceAsync("four-degrees");
        var none = new Dictionary<string, object>();

        Assert.Equal("class", Assert.Single(EntryOwners.Missing(system, "subclass", none)).Key);
        Assert.Empty(EntryOwners.Missing(system, "heritage", none)); // a versatile heritage names no ancestry
        Assert.Empty(EntryOwners.Missing(system, "class", none));
        Assert.Empty(EntryOwners.Missing(system, "subclass", new Dictionary<string, object> { ["class"] = "bard-class" }));
    }
}
