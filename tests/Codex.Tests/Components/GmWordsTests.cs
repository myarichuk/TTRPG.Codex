using Bunit;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>What the GM recommends or puts off limits (docs/CHARACTER_CREATION_DESIGN.md): stored on the campaign, said in every picker of a character's sheet.</summary>
public class GmWordsTests : ComponentTestBase
{
    private static readonly ContentEntry[] Classes = new[] { "bard", "cleric", "wizard" }
        .Select(id => new ContentEntry { Id = id, Type = "class", SystemId = "demo", PackId = "base", Name = char.ToUpperInvariant(id[0]) + id[1..] }).ToArray();

    private static CampaignDocument Campaign()
    {
        var campaign = new CampaignDocument { Id = "c1", SystemId = "demo", CharacterNote = "Low magic." };
        campaign.SetWord("class", "Bard", new EntryWord(true, "  too\n loud "));
        campaign.SetWord("class", "wizard", new EntryWord(false, " "));
        return campaign;
    }

    private void UseRegistry()
    {
        var registry = new ContentRegistry();
        foreach (var entry in Classes) registry.RegisterEntry(entry, 0);
        Services.AddSingleton<IContentRegistry>(registry);
    }

    [Fact]
    public void AWord_IsOneShortLine_FoundWhateverTheCase_KeptByABackup_AndTakenBack()
    {
        var campaign = CampaignExportService.Deserialize(CampaignExportService.Serialize(new CampaignBundle { Campaign = Campaign() }))!.Campaign!;
        Assert.Equal("Low magic.", campaign.CharacterNote);
        Assert.Equal(new EntryWord(true, "too loud"), campaign.WordOn("CLASS", "bard"));
        Assert.Equal(new EntryWord(false), campaign.WordOn("class", "wizard"));

        campaign.SetWord("class", "wizard", new EntryWord(false, new string('x', 500)));
        Assert.Equal(EntryWord.MaxReason, campaign.WordOn("class", "wizard")!.Reason!.Length);
        campaign.SetWord("class", "wizard", null);
        Assert.Null(campaign.WordOn("class", "wizard"));
        Assert.Null(campaign.WordOn(null, "wizard"));
    }

    [Fact]
    public void ADraftedCharacter_IsNotOfferedWhatIsOffLimits_ButKeepsWhatItHolds()
    {
        var inner = Substitute.For<IEntryResolver>();
        inner.Candidates("class").Returns(Classes);
        inner.Resolve("class", "bard").Returns(Classes[0]);
        var entries = new WithoutOffLimits(inner, Campaign());

        Assert.Equal(["cleric", "wizard"], entries.Candidates("class").Select(e => e.Id));
        Assert.Same(Classes[0], entries.Resolve("class", "bard"));
    }

    [Theory]
    [InlineData(false, null, true)]
    [InlineData(false, "bard", false)] // a character who already has it keeps it
    [InlineData(true, null, false)] // the GM may still pick it
    public void Cards_PutTheRecommendedFirst_AndWhatIsOffLimitsLast(bool isGm, string? picked, bool refused)
    {
        UseRegistry();
        var cut = Render<EntryCards>(p => p.Add(x => x.GmWords, new GmWords(Campaign(), isGm)).Add(x => x.Field, new FieldDefinition("class", "Class", FieldType.EntityReference) { TargetEntityType = "class" })
            .Add(x => x.Options, Classes).Add(x => x.Picked, picked));

        Assert.Equal(["wizard", "cleric", "bard"], cut.FindAll(".entry-card").Select(c => c.GetAttribute("data-option")));
        Assert.Equal(refused, cut.Find(Id("entry-pick-bard")).HasAttribute("disabled"));
        Assert.False(cut.Find(Id("entry-pick-wizard")).HasAttribute("disabled"));
        Assert.Contains("too loud", cut.Find("[data-option=bard]").TextContent);
        Assert.Empty(cut.FindAll("[data-option=cleric] " + Id("entry-word")));
    }

    [Fact]
    public void AListToAddFrom_SaysTheWord_AndAPlayerCantAddWhatIsOffLimits()
    {
        UseRegistry();
        var cut = Render<EntryBrowser>(p => p.Add(x => x.GmWords, new GmWords(Campaign(), false)).Add(x => x.Options, Classes));
        Assert.Equal(["wizard", "cleric", "bard"], cut.FindAll("[data-option]").Select(c => c.GetAttribute("data-option")));
        Assert.True(cut.Find("[data-option=bard] button").HasAttribute("disabled"));

        // Outside a character's sheet nothing is said, and the order is the caller's.
        var plain = Render<EntryBrowser>(p => p.Add(x => x.Options, Classes));
        Assert.Equal(["bard", "cleric", "wizard"], plain.FindAll("[data-option]").Select(c => c.GetAttribute("data-option")));
        Assert.Empty(plain.FindAll(Id("entry-word")));
    }

    [Fact]
    public void ADropdown_SaysTheWordInTheName()
    {
        var schema = new UISchema("actor", PreferredEditor.Form, new List<FieldDefinition> { new FieldDefinition("class", "Class", FieldType.EntityReference) { TargetEntityType = "class" } });
        var options = new Dictionary<string, IReadOnlyList<(string Id, string Name)>> { ["class"] = Classes.Select(c => (c.Id, c.Name)).ToList() };
        var cut = Render<SchemaForm>(p => p.Add(x => x.GmWords, new GmWords(Campaign(), false)).Add(x => x.Schema, schema).Add(x => x.Values, new Dictionary<string, object>()).Add(x => x.ReferenceOptions, options));

        Assert.Equal(["Wizard (recommended)", "Cleric", "Bard (off limits)"], cut.FindAll("select option").Skip(1).Select(o => o.TextContent));
        Assert.True(cut.Find("option[value=bard]").HasAttribute("disabled"));
    }

    [Fact]
    public void AChoiceOverEntries_SaysTheWordToo()
    {
        var choice = new PendingChoice("k", "Student", "Student", 1, Array.Empty<string>(), Classes.Select(c => new ChoiceOption(c.Id, c.Name)).ToList(), null, "classes", false, false,
            new ActiveFeature("Student", null, Classes[0], null, new Dictionary<string, object>(), null, Array.Empty<FeatureModifier>(), Array.Empty<FeatureAdd>(), null));
        var cut = Render<ChoicePicker>(p => p.Add(x => x.GmWords, new GmWords(Campaign(), false)).Add(x => x.Choice, choice).Add(x => x.Entries, new EntryChoiceContext { EntityTypeOf = _ => "class" }));
        Assert.Equal(["wizard", "cleric", "bard"], cut.FindAll("[data-option]").Select(c => c.GetAttribute("data-option")));
        Assert.True(cut.Find(Id("choice-pick-bard")).HasAttribute("disabled"));
    }

    [Fact]
    public void TheGm_MarksAnEntry_AndSaysWhy_WhereAPlayerOnlyReadsIt()
    {
        EntryWord? said = null;
        var cut = Render<EntryWordPanel>(p => p.Add(x => x.CanEdit, true).Add(x => x.OnChange, word => said = word));
        Assert.Empty(cut.FindAll(Id("entry-word-reason")));
        cut.Find(Id("entry-word-off")).Click();
        Assert.Equal(new EntryWord(true), said);

        cut.Render(p => p.Add(x => x.Word, said));
        Assert.Equal("true", cut.Find(Id("entry-word-off")).GetAttribute("aria-pressed"));
        cut.Find(Id("entry-word-reason")).Change("too loud");
        Assert.Equal(new EntryWord(true, "too loud"), said);
        cut.Find(Id("entry-word-none")).Click();
        Assert.Null(said);

        cut.Render(p => p.Add(x => x.CanEdit, false).Add(x => x.Word, new EntryWord(false, "heals")));
        Assert.Empty(cut.FindAll("button, input"));
        Assert.Contains("heals", cut.Markup);
    }
}
