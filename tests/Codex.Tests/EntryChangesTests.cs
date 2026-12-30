using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>What a campaign changes in a book's entry (docs/ENTRY_CHANGES_DESIGN.md): worked out from an edited copy, laid over the book, undone, and compared with a newer book.</summary>
public class EntryChangesTests
{
    private static Dictionary<string, object> Row(string name, string text) => new() { ["name"] = name, ["description"] = text };

    private static ContentEntry Goblin(long hp = 10, string scimitar = "+4 to hit, 5 damage", params Dictionary<string, object>[] more) => new()
    {
        Id = "goblin", Type = "monster", SystemId = "demo", PackId = "base", Name = "Goblin", Description = $"**HP** {hp}. Scimitar. {scimitar}. Shortbow. +4 to hit.",
        Tags = ["goblinoid"],
        Properties = new()
        {
            ["hitPoints"] = hp, ["size"] = "Small",
            ["actions"] = new List<object> { Row("Scimitar", scimitar), Row("Shortbow", "+4 to hit") }.Concat(more).ToList()
        }
    };

    private static List<EntryChange> Between(ContentEntry book, Action<ContentEntry> edit, ChangedEntry? before = null)
    {
        var edited = EntryChanges.Ground(book, EntryChanges.Apply(book, book, before, true), true);
        edited.Properties["actions"] = ((List<object>)edited.Properties["actions"]).ToList();
        edit(edited);
        return EntryChanges.Between(book, book, edited, true, before?.Changes ?? []);
    }

    private static ChangedEntry Of(List<EntryChange> changes) => new() { Type = "monster", EntryId = "goblin", Name = "Goblin", Changes = changes };
    private static List<object> Actions(ContentEntry entry) => (List<object>)entry.Properties["actions"];
    private static string[] Names(ContentEntry entry) => Actions(entry).Cast<IDictionary<string, object>>().Select(r => (string)r["name"]).ToArray();

    [Fact]
    public void AChange_IsTheOneFieldThatDiffers_AndTheBookStaysAsItIs()
    {
        var book = Goblin();
        var change = Assert.Single(Between(book, e => e.Properties["hitPoints"] = 15L));

        Assert.Equal(("hitPoints", null, "10", "15"), (change.Field, change.Row, change.Was, change.Now));
        var entry = EntryChanges.Apply(book, book, Of([change]), true);
        Assert.Equal(15L, entry.Properties["hitPoints"]);
        Assert.Equal(10L, book.Properties["hitPoints"]);
        Assert.Contains("**HP** 10", book.Description);
    }

    [Fact]
    public void ACreaturesText_ThatRepeatsItsNumbers_IsLeftOff_AndAnythingElsesIsKept()
    {
        var book = Goblin();
        var changed = Of(Between(book, e => e.Properties["hitPoints"] = 15L));

        Assert.Null(EntryChanges.Apply(book, book, changed, true).Description);
        Assert.Equal(book.Description, EntryChanges.Apply(book, book, changed, false).Description);
    }

    [Fact]
    public void Rows_ChangeOneByOne_AndCanBeAddedRenamedAndTakenOut()
    {
        var book = Goblin();
        var changed = Of(Between(book, e =>
        {
            Actions(e).RemoveAt(0);
            Actions(e)[0] = Row("Shortbow", "+6 to hit");
            Actions(e).Add(Row("Net", "Restrains"));
        }));

        Assert.Equal(["Scimitar", "Shortbow", "Net"], changed.Changes.Select(c => c.Row));
        Assert.Equal(["Shortbow", "Net"], Names(EntryChanges.Apply(book, book, changed, true)));

        var renamed = Assert.Single(Between(book, e => Actions(e)[1] = Row("Longbow", "+4 to hit")));
        Assert.Equal("Shortbow", renamed.Row);
        Assert.Equal(["Scimitar", "Longbow"], Names(EntryChanges.Apply(book, book, Of([renamed]), true)));
    }

    [Fact]
    public void RowsPutInAnotherOrder_OrWithOneNameTwice_AreOneChangeOfTheWholeList()
    {
        var book = Goblin();
        var order = Assert.Single(Between(book, e => Actions(e).Reverse()));
        Assert.Null(order.Row);
        Assert.Equal(["Shortbow", "Scimitar"], Names(EntryChanges.Apply(book, book, Of([order]), true)));

        Assert.Null(Assert.Single(Between(book, e => Actions(e).Add(Row("Scimitar", "again")))).Row);
    }

    [Fact]
    public void WhatAFormWritesForNothing_IsNoChange()
    {
        Assert.Empty(Between(Goblin(), e =>
        {
            e.Properties["languages"] = "";
            e.Properties["traits"] = new List<object>();
            e.Properties["hitPoints"] = "10";
            e.Description = "";
        }));
    }

    [Fact]
    public void AChangeThatStays_KeepsWhoMadeItAndWhen_WhenAnotherIsAdded()
    {
        var book = Goblin();
        var first = Between(book, e => e.Properties["hitPoints"] = 15L);
        (first[0].By, first[0].At) = ("ann", new DateTime(2026, 1, 1));

        var both = Between(book, e => e.Properties["size"] = "Medium", Of(first));

        Assert.Equal(("ann", new DateTime(2026, 1, 1)), (both.Single(c => c.Field == "hitPoints").By, both.Single(c => c.Field == "hitPoints").At));
        Assert.Equal("", both.Single(c => c.Field == "size").By);
    }

    [Fact]
    public void ANewerBook_ShowsThroughWhereNothingWasChanged_AndIsFlaggedWhereItWas()
    {
        var changed = Of(Between(Goblin(), e => { e.Properties["hitPoints"] = 15L; Actions(e)[1] = Row("Shortbow", "+9 to hit"); }));
        var newer = Goblin(12, "+5 to hit");

        var entry = EntryChanges.Apply(newer, newer, changed, true);
        Assert.Equal(15L, entry.Properties["hitPoints"]);
        Assert.Equal("+5 to hit", ((IDictionary<string, object>)Actions(entry)[0])["description"]);

        var views = EntryChanges.Compare(newer, changed, true);
        Assert.Equal([true, false], views.Select(v => v.BookMoved));
        Assert.Equal((10L, 12L, 15L), (views[0].Change.Old(), views[0].Book, views[0].Change.New()));

        // Kept: it stands against the new book, and is not flagged again.
        var kept = Of([EntryChanges.OnBookOfToday(views[0]), changed.Changes[1]]);
        Assert.DoesNotContain(EntryChanges.Compare(newer, kept, true), v => v.BookMoved);
    }

    [Fact]
    public void AChangeTheBookNowSaysItself_IsGone_AndTheEntryIsTheBooksOwn()
    {
        var changed = Of(Between(Goblin(), e => e.Properties["hitPoints"] = 15L));
        var newer = Goblin(15);

        Assert.Empty(EntryChanges.Compare(newer, changed, true));
        Assert.Same(newer, EntryChanges.Apply(newer, newer, changed, true));
    }

    [Fact]
    public void AChangedRowTheBookDropped_IsKeptAndFlagged()
    {
        var changed = Of(Between(Goblin(), e => Actions(e)[1] = Row("Shortbow", "+9 to hit")));
        var newer = Goblin();
        Actions(newer).RemoveAt(1);

        Assert.Equal(["Scimitar", "Shortbow"], Names(EntryChanges.Apply(newer, newer, changed, true)));
        var view = Assert.Single(EntryChanges.Compare(newer, changed, true));
        Assert.True(view.BookMoved);
        Assert.Null(view.Book);
    }

    [Fact]
    public void EditedInAnotherLanguage_OnlyWhatWasTouchedIsAChange_AndTheBooksOwnWordsAreWhatItWas()
    {
        var book = Goblin();
        var shown = book.Clone();
        shown.Name = "Гоблин";
        shown.Properties["actions"] = new List<object> { Row("Скимитар", "+4 к попаданию"), Row("Короткий лук", "+4 к попаданию") };
        var edited = EntryChanges.Ground(book, shown, true);
        edited.Properties["actions"] = new List<object> { Row("Скимитар", "+6 к попаданию"), Row("Короткий лук", "+4 к попаданию") };

        var change = Assert.Single(EntryChanges.Between(book, shown, edited, true, []));
        Assert.Equal("Scimitar", change.Row);
        Assert.Contains("5 damage", change.Was);

        Assert.Equal(["Скимитар", "Короткий лук"], Names(EntryChanges.Apply(book, shown, Of([change]), true)));
        Assert.Equal(["Скимитар", "Shortbow"], Names(EntryChanges.Apply(book, book, Of([change]), true)));
        Assert.Equal("Скимитар", ((IDictionary<string, object>)EntryChanges.Compare(book, Of([change]), true, shown)[0].Shown!)["name"]);
    }

    [Theory]
    [InlineData("srd5e", new[] { "monster", "spell", "equipment", "magic-item" })]
    [InlineData("four-degrees", new[] { "spell", "armor", "weapon", "gear", "trinket", "magic-item", "rune", "creature" })]
    [InlineData("fitd-srd", new[] { "item", "foe" })]
    public void CreaturesSpellsAndItems_CanBeChanged_AndNothingElseYet(string system, string[] types)
    {
        var definition = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", system, "system.yaml"));
        Assert.Equal(types.Order(), definition.EntityTypes.Select(t => t.Type).Where(t => EntryChanges.CanChange(definition, t)).Order());
    }

    // ---- Through the campaign's Library, on the shipped 5E packs ----

    private static readonly CampaignDocument Campaign = new() { Id = "c1", SystemId = "srd5e" };
    private static readonly CampaignAccess Gm = new("c1", "gm", CampaignRole.DM);
    private static readonly CampaignAccess Player = new("c1", "p", CampaignRole.Player);

    private sealed class Store
    {
        public EntryChangesDocument Document { get; } = new() { CampaignId = "c1" };
        public IHomebrewRepository Homebrew { get; } = Substitute.For<IHomebrewRepository>();

        public Store()
        {
            Homebrew.GetEntryChangesAsync("c1").Returns(_ => Task.FromResult<EntryChangesDocument?>(Document));
            Homebrew.TryChangeEntryAsync(Arg.Any<CampaignAccess>(), "", "", "", null!).ReturnsForAnyArgs(call =>
            {
                var (type, id) = (call.ArgAt<string>(1), call.ArgAt<string>(2));
                var entry = Document.Find(type, id);
                if (call.ArgAt<Func<IReadOnlyList<EntryChange>, IReadOnlyList<EntryChange>?>>(4)(entry?.Changes ?? []) is not { } next) return false;
                if (entry != null) Document.Entries.Remove(entry);
                if (next.Count > 0) Document.Entries.Add(new ChangedEntry { Type = type, EntryId = id, Name = call.ArgAt<string>(3), Changes = next.ToList() });
                return true;
            });
        }
    }

    private static async Task<(CampaignLibrary Library, Store Store, ContentRegistry Registry, PluginLoader Catalog)> ShippedAsync()
    {
        var registry = new ContentRegistry();
        var catalog = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new ShippedPacks(registry));
        await catalog.LoadAndInitializeAsync(TestPaths.ContentRoot);
        var store = new Store();
        return (new CampaignLibrary(registry, store.Homebrew, catalog), store, registry, catalog);
    }

    private static async Task ChangeAsync(CampaignLibrary library, string type, string id, Action<ContentEntry> edit, string? culture = null)
    {
        var item = (await library.GetAsync(Campaign, Gm, type, id, culture))!;
        var edited = library.ForEditing(Campaign, item).Clone();
        edit(edited);
        Assert.True(await library.SaveChangesAsync(Campaign, Gm, item, edited, culture));
    }

    [Fact]
    public async Task EveryWayTheLibraryIsRead_GivesTheChangedEntry_AndAnotherCampaignTheBooks()
    {
        var (library, _, registry, catalog) = await ShippedAsync();
        await ChangeAsync(library, "monster", "goblin-warrior", e => e.Properties["hitPoints"] = 15L);

        Assert.Equal(15L, (await library.GetAsync(Campaign, Gm, "monster", "goblin-warrior"))!.Entry.Properties["hitPoints"]);
        Assert.Equal(15L, (await library.GetAsync(Campaign, Gm, "monster", "goblin-warrior", isHomebrew: false))!.Entry.Properties["hitPoints"]);
        Assert.Equal(15L, (await library.LookupAsync(Campaign, Gm))("monster", "goblin-warrior", false)!.Entry.Properties["hitPoints"]);
        Assert.Equal(15L, (await library.SearchAsync(Campaign, Gm, "goblin warrior", "monster")).Single(i => i.IsChanged).Entry.Properties["hitPoints"]);
        Assert.Equal("goblin-warrior", Assert.Single(await library.ChangedAsync(Campaign, Gm)).Entry.Id);

        var other = await library.GetAsync(new CampaignDocument { Id = "c2", SystemId = "srd5e" }, new CampaignAccess("c2", "gm", CampaignRole.DM), "monster", "goblin-warrior");
        Assert.False(other!.IsChanged);
        Assert.Equal(10L, other.Entry.Properties["hitPoints"]);
        Assert.Equal(10L, registry.GetEntry("srd5e", "monster", "goblin-warrior")!.Properties["hitPoints"]);

        // The cast gets the campaign's version, still made from the book's creature.
        var cast = new CastService(null!, registry, null!, catalog, null!, null!);
        var item = (await library.GetAsync(Campaign, Gm, "monster", "goblin-warrior", "ru"))!;
        Assert.Equal(15, cast.Blueprint(item, Campaign, catalog.GetDefinition("srd5e"))!.Resources["HP"]);
    }

    [Theory]
    [InlineData("he")]
    [InlineData("ru")]
    public async Task ATranslation_DoesNotPutTheBooksWordsBack(string culture)
    {
        var (library, store, registry, _) = await ShippedAsync();
        await ChangeAsync(library, "monster", "goblin-warrior", e => e.Properties["hitPoints"] = 15L, culture);
        Assert.Equal("hitPoints", Assert.Single(Assert.Single(store.Document.Entries).Changes).Field);

        var shown = (await library.GetAsync(Campaign, Gm, "monster", "goblin-warrior", culture))!.Entry;
        Assert.Equal(15L, shown.Properties["hitPoints"]);
        Assert.Null(shown.Description);
        Assert.NotEqual("Goblin Warrior", shown.Name);
        Assert.True(Codex.Web.Components.Shared.MonsterCard.CanShow(shown));

        // The sheet holds the English entry and asks the registry for the reader's language itself.
        await ChangeAsync(library, "spell", "fireball", e => e.Description = "It is cold.");
        var english = (await library.GetAsync(Campaign, Player, "spell", "fireball"))!.Entry;
        Assert.Equal("It is cold.", registry.Localize(english, culture).Description);
        Assert.NotEqual("Fireball", registry.Localize(english, culture).Name);
    }

    /// <summary>A changed creature keeps its translated traits and actions, and each rolls what the book's rolls: an action the GM edits in this language still has its buttons.</summary>
    [Theory]
    [InlineData("he", 0, 0)]
    // Two creatures whose Russian text has a group the book lacks stay in English; five have a list the translation splits differently, and show it as it is.
    [InlineData("ru", 2, 6)]
    public async Task EveryCreature_KeepsItsTranslatedTraitsAndActions(string culture, int english, int split)
    {
        var (_, _, registry, _) = await ShippedAsync();
        List<string> inEnglish = [], otherwiseSplit = [], rolls = [];
        var rows = 0;
        foreach (var book in registry.GetEntries("srd5e", "monster").Where(e => e.PackId == "srd-5.2.1"))
        {
            var ground = EntryChanges.Ground(book, registry.Localize(book, culture), true);
            Assert.Null(ground.Description);
            foreach (var key in new[] { "traits", "actions", "bonusActions", "reactions", "legendaryActions" })
            {
                var (from, to) = (RowsOf(book, key), RowsOf(ground, key));
                if (from.Count == 0) continue;
                rows += to.Count;
                // A spell list the translation lost: the text ends where it should begin.
                Assert.True(to.Count(EndsOpen) <= from.Count(EndsOpen), $"{book.Id} {key}");
                if (to.Any(r => $"{r["name"]}".Any(char.IsAsciiLetter))) inEnglish.Add($"{book.Id} {key}");
                else if (from.Count != to.Count) otherwiseSplit.Add($"{book.Id} {key}");
                else rolls.AddRange(from.Zip(to).Where(p => Rolls(p.First) != Rolls(p.Second)).Select(p => $"{book.Id}: {p.First["name"]} {Rolls(p.First)} / {p.Second["name"]} {Rolls(p.Second)}"));
            }
        }

        Assert.True(rows > 1300, $"{rows} rows");
        Assert.True(inEnglish.Select(e => e.Split(' ')[0]).Distinct().Count() == english, string.Join("\n", inEnglish));
        Assert.True(otherwiseSplit.Count == split, string.Join("\n", otherwiseSplit));
        Assert.True(rolls.Count == 0, string.Join("\n", rolls));

        static List<IDictionary<string, object>> RowsOf(ContentEntry entry, string key) =>
            entry.Properties.GetValueOrDefault(key) is IEnumerable<object> list ? list.Cast<IDictionary<string, object>>().ToList() : [];
        static bool EndsOpen(IDictionary<string, object> row) => $"{row["description"]}".TrimEnd().EndsWith(':');
        static string Rolls(IDictionary<string, object> row) =>
            string.Join(", ", Codex.Rules.Systems.PrintedRolls.Read($"{row["name"]}", $"{row["description"]}").Select(r => $"{r.Kind} {r.Bonus}{r.Dice} {r.Detail?.Replace('–', '-')}").Order());
    }

    /// <summary>A creature in play has the book's own words on its sheet: every one of them reads like the Library's, and what the GM changed on it stays.</summary>
    [Theory]
    [InlineData("he")]
    [InlineData("ru")]
    public async Task EveryCreatureInPlay_IsShownInTheReadersLanguage(string culture)
    {
        var (_, _, registry, _) = await ShippedAsync();
        var system = SystemDefinitionLoader.Load(Path.Combine(TestPaths.ContentRoot, "systems", "srd5e", "system.yaml"));
        var type = system.FindType("monster")!;
        List<string> differs = [];
        foreach (var book in registry.GetEntries("srd5e", "monster").Where(e => e.PackId == "srd-5.2.1"))
        {
            var actor = new ActorDocument { Name = "Snaggletooth", SystemId = "srd5e", BlueprintId = "srd5e:" + book.Id };
            ActorSheetSync.SeedFromBlueprint(actor, YamlContentPackLoader.ToActorBlueprint(book, type, system.PrimaryResource), system, new ComponentRegistry());
            var own = CreatureSheets.ToEntry(system, type, actor.Name, actor.Sheet);
            var shown = EntryChanges.InLanguage(registry, own, actor.BlueprintId, culture);
            Assert.Equal("Snaggletooth", shown.Name);

            var library = EntryChanges.Ground(book, registry.Localize(book, culture), true);
            differs.AddRange(type.Fields.Where(f => !EntryChanges.Same(library.Properties.GetValueOrDefault(f.Key), shown.Properties.GetValueOrDefault(f.Key))).Select(f => $"{book.Id} {f.Key}"));

            if (book.Id != "goblin-warrior") continue;
            var actions = ((IEnumerable<object>)own.Properties["actions"]).ToList();
            actions[1] = new Dictionary<string, object>((IDictionary<string, object>)actions[1]) { ["description"] = "Ranged Attack Roll: +9" };
            own.Properties["actions"] = actions;
            own.Properties["speed"] = "90 ft.";
            var edited = EntryChanges.InLanguage(registry, own, actor.BlueprintId, culture);
            Assert.Equal("90 ft.", edited.Properties["speed"]);
            Assert.Equal("Shortbow", Names(edited)[1]);
            Assert.DoesNotContain(Names(edited)[0], char.IsAsciiLetter);
            Assert.Same(own, EntryChanges.InLanguage(registry, own, actor.BlueprintId, "en"));
            Assert.Same(own, EntryChanges.InLanguage(registry, own, null, culture));
        }

        Assert.True(differs.Count == 0, string.Join("\n", differs));
    }

    [Fact]
    public async Task AnActionEditedInHebrew_IsOneChangeOfThatAction()
    {
        var (library, store, _, _) = await ShippedAsync();
        await ChangeAsync(library, "monster", "goblin-warrior", e =>
        {
            var actions = ((IEnumerable<object>)e.Properties["actions"]).ToList();
            actions[0] = new Dictionary<string, object>((IDictionary<string, object>)actions[0]) { ["description"] = "התקפה בקרב פנים אל פנים: +9" };
            e.Properties["actions"] = actions;
        }, "he");

        var change = Assert.Single(Assert.Single(store.Document.Entries).Changes);
        Assert.Equal(("actions", "Scimitar"), (change.Field, change.Row));
        Assert.Contains("Melee Attack Roll: +4", change.Was);

        var names = Names((await library.GetAsync(Campaign, Gm, "monster", "goblin-warrior", "he"))!.Entry);
        Assert.Equal(2, names.Length);
        Assert.DoesNotContain(names, n => n.Any(char.IsAsciiLetter));
    }

    [Fact]
    public async Task Undo_TakesOneChangeBack_OrAllOfThem()
    {
        var (library, store, _, _) = await ShippedAsync();
        await ChangeAsync(library, "monster", "goblin-warrior", e => { e.Properties["hitPoints"] = 15L; e.Properties["armorClass"] = 18L; });
        var item = (await library.GetAsync(Campaign, Gm, "monster", "goblin-warrior"))!;

        Assert.True(await library.UndoAsync(Gm, item.Changed!, item.Changed!.Changes.Single(c => c.Field == "armorClass")));
        item = (await library.GetAsync(Campaign, Gm, "monster", "goblin-warrior"))!;
        Assert.Equal((15L, 15L), (item.Entry.Properties["hitPoints"], item.Entry.Properties["armorClass"]));

        Assert.True(await library.UndoAsync(Gm, item.Changed!));
        Assert.Empty(store.Document.Entries);
        Assert.False((await library.GetAsync(Campaign, Gm, "monster", "goblin-warrior"))!.IsChanged);
    }

    [Fact]
    public async Task ASaveOverSomeoneElsesNewerChange_IsRefused()
    {
        var (library, _, _, _) = await ShippedAsync();
        var opened = (await library.GetAsync(Campaign, Gm, "spell", "fireball"))!;
        await ChangeAsync(library, "spell", "fireball", e => e.Properties["range"] = "10 feet");

        var edited = opened.Entry.Clone();
        edited.Properties["duration"] = "1 minute";
        Assert.False(await library.SaveChangesAsync(Campaign, Gm, opened, edited));
    }

    [Fact]
    public async Task APlayer_ReadsTheChange_WithoutTheGmsBlocks_AndNoCreature()
    {
        var (library, _, registry, _) = await ShippedAsync();
        await ChangeAsync(library, "spell", "fireball", e => e.Description = "Hot.\n\n:::dm\nThe villain fears it.\n:::");
        await ChangeAsync(library, "monster", "goblin-warrior", e => e.Properties["hitPoints"] = 15L);

        var entry = (await library.GetAsync(Campaign, Player, "spell", "fireball"))!.Entry;
        Assert.Contains("Hot.", entry.Description);
        Assert.DoesNotContain("villain", entry.Description);
        Assert.DoesNotContain("villain", registry.Localize(entry, "ru").Description);
        Assert.Contains("villain", (await library.GetAsync(Campaign, Gm, "spell", "fireball"))!.Entry.Description);
        Assert.Equal("fireball", Assert.Single(await library.ChangedAsync(Campaign, Player)).Entry.Id);
    }

    [Fact]
    public async Task ChangesWhoseBookIsGone_AreListed()
    {
        var (library, store, _, _) = await ShippedAsync();
        store.Document.Entries.Add(new ChangedEntry { Type = "spell", EntryId = "no-such", Name = "Old Spell", Changes = { new EntryChange { Field = "range", Was = "\"a\"", Now = "\"b\"" } } });

        Assert.Equal("Old Spell", Assert.Single(await library.ChangedButGoneAsync(Campaign)).Name);
        Assert.Empty(await library.ChangedAsync(Campaign, Gm));
    }
}
