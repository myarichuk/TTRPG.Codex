using Bunit;
using Codex.Localization;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Codex.Tests.Components;

/// <summary>
/// A reference field that says <c>multiple</c> in its definition holds a list of ids: the form shows each chosen entry by its name with a button that removes it, and a select that adds
/// one more (never one already chosen). A field that does not say it keeps its single select. The list is stored as a list of ids, so a saved entry reads back the same.
/// </summary>
public class SchemaFormReferenceListTests : ComponentTestBase
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<(string Id, string Name)>> Options = new Dictionary<string, IReadOnlyList<(string Id, string Name)>>
    {
        ["feat"] = new List<(string, string)> { ("cat-fall", "Cat Fall"), ("quick-jump", "Quick Jump"), ("assurance", "Assurance") }
    };

    private static UISchema Schema(bool multiple) => new("background", PreferredEditor.Form, new List<FieldDefinition>
    {
        new("skillFeat", "Skill feat", FieldType.EntityReference, targetEntityType: "feat") { Multiple = multiple }
    });

    private IRenderedComponent<SchemaForm> Show(Dictionary<string, object> values, bool multiple = true, bool readOnly = false) =>
        Render<SchemaForm>(p => p.Add(x => x.Schema, Schema(multiple)).Add(x => x.Values, values).Add(x => x.ReferenceOptions, Options).Add(x => x.ReadOnly, readOnly));

    [Fact]
    public void AListIsShownByNames_AndANewEntryWithNoneSaysSo()
    {
        var cut = Show(new Dictionary<string, object> { ["skillFeat"] = new List<object> { "cat-fall", "quick-jump" } });

        cut.WaitForAssertion(() => Assert.Equal(new[] { "Cat Fall", "Quick Jump" }, cut.FindAll(Id("reference-skillFeat")).Select(li => li.QuerySelector("span")!.TextContent)), Wait);
        Assert.Empty(cut.FindAll("select option[value='cat-fall']")); // already chosen: not offered again
        Assert.NotEmpty(cut.FindAll("select option[value='assurance']"));

        var empty = Show(new Dictionary<string, object>());
        empty.WaitForAssertion(() => Assert.Contains("Nothing chosen yet.", empty.Find(Id("reference-none-skillFeat")).TextContent), Wait);
    }

    [Fact]
    public void AnOldTextValueWithABar_IsShownAsTwoEntries()
    {
        var cut = Show(new Dictionary<string, object> { ["skillFeat"] = "cat-fall|quick-jump" });

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(Id("reference-skillFeat")).Count), Wait);
    }

    [Fact]
    public void AnItemThatSaysMoreThanItsId_IsShownWithIt_AndKeepsIt()
    {
        var noted = new Dictionary<string, object> { ["feat"] = "cat-fall", ["note"] = "at will" };
        var values = new Dictionary<string, object> { ["skillFeat"] = new List<object> { noted, "quick-jump" } };
        var cut = Show(values);

        cut.WaitForAssertion(() => Assert.Equal(new[] { "Cat Fall (at will)", "Quick Jump" }, cut.FindAll(Id("reference-skillFeat")).Select(li => li.QuerySelector("span")!.TextContent)), Wait);
        cut.Find("select[id$='-add']").Change("assurance");
        cut.WaitForAssertion(() => Assert.Equal(new object[] { noted, "quick-jump", "assurance" }, (IEnumerable<object>)values["skillFeat"]), Wait);
    }

    [Fact]
    public void AddingAndRemoving_StoreAListOfIds_AndASavedEntryReadsBackTheSame()
    {
        var values = new Dictionary<string, object>();
        var cut = Show(values);

        cut.Find("select[id$='-add']").Change("quick-jump");
        cut.WaitForAssertion(() => Assert.Equal(new[] { "quick-jump" }, ((IEnumerable<object>)values["skillFeat"]).Select(o => o.ToString())), Wait);
        cut.Find("select[id$='-add']").Change("cat-fall");
        cut.WaitForAssertion(() => Assert.Equal(new[] { "quick-jump", "cat-fall" }, ((IEnumerable<object>)values["skillFeat"]).Select(o => o.ToString())), Wait);

        // The values are what a save writes; a form made from them shows the same two.
        var again = Show(new Dictionary<string, object>(values));
        again.WaitForAssertion(() => Assert.Equal(new[] { "Quick Jump", "Cat Fall" }, again.FindAll(Id("reference-skillFeat")).Select(li => li.QuerySelector("span")!.TextContent)), Wait);

        cut.Find("button[aria-label='Remove Quick Jump']").Click();
        cut.WaitForAssertion(() => Assert.Equal(new[] { "cat-fall" }, ((IEnumerable<object>)values["skillFeat"]).Select(o => o.ToString())), Wait);
        cut.Find("button[aria-label='Remove Cat Fall']").Click();
        cut.WaitForAssertion(() => Assert.False(values.ContainsKey("skillFeat")), Wait); // nothing left: no empty list is kept
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<(string Id, string Name)>> LanguageOptions = new Dictionary<string, IReadOnlyList<(string Id, string Name)>>
    {
        ["language"] = new List<(string, string)> { ("common", "Common"), ("dwarven", "Dwarven"), ("fey-language", "Fey") }
    };

    /// <summary>The sheet's Chosen languages was a tag list of typed names and is a pick list of language entries now: a stored name that spells a language's id or name in any letter case reads as that language, and a name that matches none is kept and shown as typed.</summary>
    [Fact]
    public void ChosenLanguages_ReadsOldTypedNames_AsTheLanguages_AndKeepsAnUnmatchedOneAsTyped()
    {
        var schema = new UISchema("character", PreferredEditor.Form, new List<FieldDefinition>
        {
            new("chosenLanguages", "Chosen languages", FieldType.EntityReference, targetEntityType: "language") { Multiple = true }
        });
        var values = new Dictionary<string, object> { ["chosenLanguages"] = new List<object> { "dwarven", "DWARVEN", "fey", "Fey", "hand signs of the docks" } };
        var cut = Render<SchemaForm>(p => p.Add(x => x.Schema, schema).Add(x => x.Values, values).Add(x => x.ReferenceOptions, LanguageOptions));

        // "dwarven" and "DWARVEN" are one language, "fey" and "Fey" are one (matched by the name, as its id is another), and the text that matches none stays as typed.
        cut.WaitForAssertion(() => Assert.Equal(new[] { "Dwarven", "Fey", "hand signs of the docks" }, cut.FindAll(Id("reference-chosenLanguages")).Select(li => li.QuerySelector("span")!.TextContent)), Wait);
        Assert.Empty(cut.FindAll("select option[value='dwarven']")); // already chosen: not offered again
        Assert.NotEmpty(cut.FindAll("select option[value='common']"));

        // Adding one stores ids: the old names that matched are ids now, the unmatched one is kept.
        cut.Find("select[id$='-add']").Change("common");
        cut.WaitForAssertion(() => Assert.Equal(new[] { "dwarven", "fey-language", "hand signs of the docks", "common" }, ((IEnumerable<object>)values["chosenLanguages"]).Select(o => o.ToString())), Wait);
    }

    [Fact]
    public void AReadOnlyList_HasNoButtonsAndNoSelect_AndASingleFieldKeepsItsSelect()
    {
        var readOnly = Show(new Dictionary<string, object> { ["skillFeat"] = new List<object> { "cat-fall" } }, readOnly: true);
        readOnly.WaitForAssertion(() => Assert.Single(readOnly.FindAll(Id("reference-skillFeat"))), Wait);
        Assert.Empty(readOnly.FindAll("button"));
        Assert.Empty(readOnly.FindAll("select"));

        var single = Show(new Dictionary<string, object> { ["skillFeat"] = "assurance" }, multiple: false);
        single.WaitForAssertion(() => Assert.Single(single.FindAll("select#" + single.Find("select").Id)), Wait);
        Assert.Empty(single.FindAll(Id("reference-skillFeat")));
    }

    [Theory]
    [InlineData("ru", "Пока ничего не выбрано.", "Убрать: Cat Fall")]
    [InlineData("he", "עדיין לא נבחר דבר.", "הסרת Cat Fall")]
    public void TheNewWords_AreWorded_InEachLanguage(string culture, string none, string remove)
    {
        Services.AddSingleton(Localizer.For(culture));
        var empty = Show(new Dictionary<string, object>());
        empty.WaitForAssertion(() => Assert.Contains(none, empty.Find(Id("reference-none-skillFeat")).TextContent), Wait);

        var one = Show(new Dictionary<string, object> { ["skillFeat"] = new List<object> { "cat-fall" } });
        one.WaitForAssertion(() => Assert.NotEmpty(one.FindAll($"button[aria-label='{remove}']")), Wait);
    }
}
