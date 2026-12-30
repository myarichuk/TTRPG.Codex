using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Codex.Core.Book;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Book;
using NSubstitute;
using Xunit;

namespace Codex.Tests;

/// <summary>The one-shot (docs/BOOK_EXPORT.md 60): what is going on, the scenes in a table, then the scenes with the numbers of what is fought there.</summary>
public class BookOneShotTests
{
    private static readonly SystemDefinition Srd = new BookTestCatalog().GetDefinition("srd5e")!;

    private static ContentEntry Goblin(bool translated = false) => new()
    {
        Id = "goblin", Type = "monster", SystemId = "srd5e", PackId = "srd", Name = translated ? "Гоблин" : "Goblin",
        Description = translated ? "*Маленькая фея*\n\n**КД** 15\n\n#### Действия\n\n**Скимитар.** Попадание: 5 {урона}." : "PROSE_COPY of the stat block.",
        Properties = translated
            ? new() { ["armorClass"] = 15, [ContentEntry.TranslationSourceKey] = "srd-ru" }
            : new()
            {
                ["size"] = "Small", ["armorClass"] = 15, ["hitPoints"] = 10,
                ["actions"] = new List<object> { new Dictionary<string, object> { ["name"] = "Scimitar", ["description"] = "Hit: 5." } }
            }
    };

    private static ActorDocument Npc(string id, string name, string biography, ActorVisibility visibility = ActorVisibility.Known) =>
        new() { Id = id, Name = name, Kind = ActorKind.NonPlayerCharacter, Visibility = visibility, Biography = biography };

    private static PreparedEncounterDocument Fight(string id, string name, string? place, params PreparedLine[] lines) =>
        new() { Id = "preparedencounters/" + id, Name = name, RegionId = place == null ? null : "r1", PlaceId = place, Lines = [.. lines] };

    private static PreparedLine Line(string entry, int count = 1, bool homebrew = false) => new() { EntryId = entry, Name = "as added", Count = count, IsHomebrew = homebrew };

    private static BookSource Inn(BookAudience audience = BookAudience.Dm, string template = BookTemplates.OneShot, params RegionDocument[] more)
    {
        var dm = audience == BookAudience.Dm;
        return new(audience, new BookCampaign("c1", "One Night at Hob's Rest", "srd5e", "", "The causeway is flooded.", ["srd5e"]),
            [Npc("a1", "Hob", "Pours the ale."), Npc("a2", "Tamsin", "Wants to leave."), Npc("a3", "Silent Pike", "")], [],
            [new FactDocument { Id = "f1", Summary = "The water rises" }],
            [new RegionDocument { Id = "r1", Name = "Hob's Rest", Locations = [
                new LocationDocument { Id = "l1", Name = "Common Room", Description = "Every chair is taken. [[actor:a1]] is behind the bar." },
                new LocationDocument { Id = "l2", Name = "Cellar", ParentId = "l1", Description = "Knee-deep water." }] }, .. more],
            [new WikiPageDocument { Id = "w1", Title = "Tell Hob", Slug = "tell-hob", Kind = WikiPageKind.Quest, Body = "Hob has been dead a year. It ends in [[place:l2]]." },
                new WikiPageDocument { Id = "w2", Title = "House rules", Slug = "house-rules", Kind = WikiPageKind.General, Body = "No singing." }],
            [], dm
                ? [new HomebrewEntryDocument { Id = "guid-1", EntryId = "drowned", Type = "monster", Name = "Drowned Guest", Properties = { ["armorClass"] = 12, ["hitPoints"] = 22 } },
                    new HomebrewEntryDocument { Id = "guid-2", EntryId = "bell", Type = "item", Name = "Hob's Bell", Description = "It rings once." }]
                : [], [])
        {
            Template = template,
            Prepared = dm ? [Fight("1", "Under the bar", "l2", Line("drowned", 3, homebrew: true), Line("goblin", 2)), Fight("2", "The last wave", null, Line("goblin"), Line("gone"))] : [],
            Creatures = dm ? [new BookCreature("monster", "goblin", language => Goblin(language == "ru"))] : [],
            Credits = dm ? _ => ["SRD 5.2.1 (CC-BY-4.0). Credit where due."] : null
        };
    }

    private static string Chapter(IReadOnlyList<BookDraftGenerated> book, string section) => book.Single(c => c.Section == section).Markdown;

    private static string Key(string subject) => BookSlots.KeyFor(subject);

    private static void InOrder(string text, params string[] parts)
    {
        var at = 0;
        foreach (var part in parts)
        {
            var next = text.IndexOf(part, at, StringComparison.Ordinal);
            Assert.True(next >= 0, $"\"{part}\" is missing, or before what should come first, in:\n{text}");
            at = next + part.Length;
        }
    }

    [Fact]
    public void TheEveningIsOneChapter_AfterWhatIsGoingOn_AndATableOfTheScenes()
    {
        var book = BookDraftWriter.Generate(Inn(), "en", null, Srd);

        var scenes = BookSlots.RegionSection("r1");
        Assert.Equal(["front", "overview", scenes, "homebrew"], book.Select(c => c.Section));
        InOrder(Chapter(book, "overview"), "The causeway is flooded.", "## What is going on", "### Tell Hob", "Hob has been dead a year.",
            "## The evening at a glance", "| Where | Who | Encounters |\n|:---|:---|:---|\n| [Common Room](#e-", ") | [Hob](#e-", ") |  |\n| [Cellar](#e-", ") |  | [Under the bar](#e-",
            // Whoever and whatever no place names is in the one place there is. Pike has nothing said of him, so he is only a name.
            "| [Hob\\'s Rest](#ch-" + scenes + ") | Silent Pike, [Tamsin](#e-", ") | [The last wave](#e-", "## Lore", "The water rises");
        InOrder(Chapter(book, scenes), "# Hob\\'s Rest", "## Common Room", "### Hob", "### Cellar", "#### Under the bar", "## People", "### Tamsin", "## Other pages", "### House rules",
            "## Encounters", "### The last wave", "## Sources", "{{small-print\nSRD 5\\.2\\.1", "\n}}");
        Assert.DoesNotContain("Tell Hob", Chapter(book, scenes)[..Chapter(book, scenes).IndexOf("## People", StringComparison.Ordinal)]);
        var ids = book.SelectMany(c => c.Markdown.Split('\n')).Select(BookDraftMerge.EntryId).OfType<string>().ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void WhatIsFought_HasItsNumbersThere_Once_AndNoLinkLeadsNowhere()
    {
        var book = BookDraftWriter.Generate(Inn(), "en", null, Srd);
        var scenes = Chapter(book, BookSlots.RegionSection("r1"));
        var (goblin, drowned) = (Key(BookSlots.CreatureSubject("monster", "goblin")), Key(BookSlots.HomebrewSubject("guid-1")));

        InOrder(scenes, "- 3 × [as added](#e-" + drowned + ")\n- 2 × [Goblin](#e-" + goblin + ")",
            // Its name is the heading: the block under it does not say it again.
            "##### Drowned Guest\n\n{{monster,frame,#sb-" + drowned + "\n___\n**Armor Class** 12",
            "##### Goblin\n\n{{monster,frame,#sb-" + goblin + "\n*Small*\n", "***Scimitar.*** Hit: 5.",
            "### The last wave", "- [Goblin](#e-" + goblin + ")\n- as added");
        Assert.Single(scenes.Split("#sb-" + goblin).Skip(1));
        Assert.DoesNotContain("PROSE_COPY", scenes);
        // The homebrew chapter holds what no fight has.
        InOrder(Chapter(book, "homebrew"), "# Homebrew", "### Hob\\'s Bell");
        Assert.DoesNotContain("Drowned", Chapter(book, "homebrew"));
        // An AI edit keeps the numbers back, as it does homebrew's.
        Assert.DoesNotContain("Scimitar", BookDraftEdits.Cut(scenes, 0, scenes.Length)!.Text);

        // A system that describes no creatures: the goblin is a name, and so are the links to it.
        var bare = Chapter(BookDraftWriter.Generate(Inn(), "en", null), BookSlots.RegionSection("r1"));
        Assert.DoesNotContain(goblin, bare);
        Assert.Contains("- 2 × Goblin\n", bare);
    }

    [Fact]
    public void ATranslatedCreature_IsItsTranslatedText_InTheBlock()
    {
        var scenes = Chapter(BookDraftWriter.Generate(Inn(), "ru", null, Srd), BookSlots.RegionSection("r1"));

        InOrder(scenes, "##### Гоблин\n\n{{monster,frame,#sb-", "\n*Маленькая фея*", "**КД** 15", "\n### Действия\n", "**Скимитар.** Попадание: 5 \\{урона\\}.\n}}");
    }

    [Fact]
    public void ACastMemberWithAStatBlockForASheet_HasItsNumbers_InTheOneShotOnly()
    {
        Dictionary<string, object> sheet = new() { [SheetRuleEngine.MethodKey] = SheetRuleEngine.PrintedMethod, ["armorClass"] = 17, ["actions"] = new List<object> { new Dictionary<string, object> { ["name"] = "Ladle", ["description"] = "Hit: 2." } } };
        string Hob(string template)
        {
            var source = Inn(template: template);
            source.Actors.Single(a => a.Id == "a1").Sheet = sheet;
            return Chapter(BookDraftWriter.Generate(source, "en", null, Srd), BookSlots.RegionSection("r1"));
        }

        InOrder(Hob(BookTemplates.OneShot), "### Hob", "Pours the ale.", "{{monster,frame,#sb-" + Key("actor:a1") + "\n## Hob\n", "**Armor Class** 17", "***Ladle.*** Hit: 2.", "### Cellar");
        Assert.DoesNotContain("Ladle", Hob(BookTemplates.World));
    }

    [Fact]
    public void ACastMemberFromTheLibrary_HasItsStatBlockInTheBooksLanguage()
    {
        var goblin = Goblin();
        goblin.Description = "**Armor Class** 15\n\n### Actions\n\n**Scimitar.** Hit: 5.";
        var registry = Substitute.For<IContentRegistry>();
        registry.IsLocalized("ru").Returns(true);
        registry.GetEntry("srd5e", "monster", "goblin").Returns(goblin);
        registry.Localize(goblin, "ru").Returns(Goblin(translated: true));
        var inn = Inn();
        var source = new BookSource(inn.Audience, inn.Campaign, inn.Actors, [], [], inn.Regions, [], [], [], [])
            { Template = BookTemplates.OneShot, CreatureIn = (own, from, language) => EntryChanges.InLanguage(registry, own, from, language) };
        var hob = source.Actors.Single(a => a.Id == "a1");
        hob.BlueprintId = "srd5e:goblin";
        hob.Sheet = new(goblin.Properties) { [SheetRuleEngine.MethodKey] = SheetRuleEngine.PrintedMethod };

        InOrder(Chapter(BookDraftWriter.Generate(source, "ru", null, Srd), BookSlots.RegionSection("r1")), "## Hob\n", "***Скимитар.***");
    }

    [Fact]
    public void ThePartysEdition_HasTheScenes_AndNothingOfTheFights()
    {
        var book = BookDraftWriter.Generate(Inn(BookAudience.Party), "en", null, Srd);

        InOrder(Chapter(book, "overview"), "| Where | Who |\n|:---|:---|\n", "[Common Room]", "[Hob]");
        Assert.All(book, c =>
        {
            Assert.DoesNotContain("oblin", c.Markdown);
            Assert.DoesNotContain("Encounters", c.Markdown);
            Assert.DoesNotContain("small-print", c.Markdown);
        });

        // A page about someone the party has not met stands among the pages, never beside the mask.
        var masked = new BookSource(BookAudience.Party, new BookCampaign("c1", "Inn", "srd5e", "", "", []), [Npc("a1", "Hooded figure", "Sits alone.", ActorVisibility.Unknown)], [], [],
            [new RegionDocument { Id = "r1", Name = "Rest", Locations = [new LocationDocument { Id = "l1", Name = "Bar", Description = "Dim." }] }],
            [new WikiPageDocument { Id = "w1", Title = "Queen Isolde", Slug = "q", Kind = WikiPageKind.Person, ActorId = "a1", Body = "Rules the north." }], [], [], []) { Template = BookTemplates.OneShot };
        var pages = BookDraftWriter.Generate(masked, "en", null, Srd);
        Assert.Contains("Queen Isolde", Chapter(pages, "pages"));
        Assert.DoesNotContain("Isolde", Chapter(pages, BookSlots.RegionSection("r1")));
    }

    [Fact]
    public void WithSeveralRegions_TheyShareTheScenes()
    {
        var fen = new RegionDocument { Id = "r2", Name = "The Fen", Locations = [new LocationDocument { Id = "l9", Name = "Mire", Description = "Wet." }] };
        var book = BookDraftWriter.Generate(Inn(more: [fen, new RegionDocument { Id = "r3", Name = "Nothing yet" }]), "en", null, Srd);

        InOrder(Chapter(book, "gazetteer"), "# Scenes", "## Hob\\'s Rest", "### Common Room", "## The Fen", "### Mire", "## Encounters", "### The last wave", "## People", "### Tamsin");
        Assert.DoesNotContain(book, c => c.Markdown.Contains("Nothing yet", StringComparison.Ordinal));
        Assert.Contains("| Elsewhere | Silent Pike, [Tamsin]", Chapter(book, "overview"));
    }

    [Fact]
    public void EditsComeAlong_FromTheWorldBook()
    {
        var (world, short_) = (BookDraftWriter.Generate(Inn(template: BookTemplates.World), "en", null, Srd), BookDraftWriter.Generate(Inn(), "en", null, Srd));
        var from = world.Single(c => c.Markdown.Contains("Hob has been dead a year.", StringComparison.Ordinal));
        BookDraftChapter Stored(BookDraftGenerated g, string text) => new() { Section = g.Section, Title = g.Title, Base = g.Markdown, BaseKey = g.Key, Markdown = text };

        var carried = BookDraftCarry.Into([Stored(from, from.Markdown.Replace("Hob has been dead a year.", "GM_WORDS"))], short_);

        Assert.Empty(carried.Kept);
        InOrder(carried.Texts["overview"], "### Tell Hob", "GM_WORDS");
    }

    [Fact]
    public void InTheWorldBook_AFightLinksToItsHomebrew()
    {
        var book = BookDraftWriter.Generate(Inn(template: BookTemplates.World), "en", null, Srd);

        Assert.Contains("- 3 × [as added](#e-" + Key(BookSlots.HomebrewSubject("guid-1")) + ")", Chapter(book, BookSlots.RegionSection("r1")));
    }
}
