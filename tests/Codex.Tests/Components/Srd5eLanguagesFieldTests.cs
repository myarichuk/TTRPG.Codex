using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Web.Components.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests.Components;

/// <summary>
/// The fifth edition sheet's Languages field is a pick list of the pack's <c>language</c> entries: the field the real system defines resolves to the real languages, one can be added and
/// removed, and a stored id reads back by its name.
/// </summary>
public class Srd5eLanguagesFieldTests : ComponentTestBase
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static async Task<(UISchema Schema, IReadOnlyDictionary<string, IReadOnlyList<(string Id, string Name)>> Options, int Count)> LoadAsync()
    {
        var registry = new ContentRegistry();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), new YamlContentPackLoader(registry));
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

        var all = registry.GetEntries("srd5e", "language", new HashSet<string> { "srd-5.2.1" }).ToList();
        var options = new Dictionary<string, IReadOnlyList<(string Id, string Name)>> { ["language"] = all.Select(e => (e.Id, e.Name)).ToList() };
        var actor = DataDrivenSystemPlugin.BuildActorSchema(loader.GetDefinition("srd5e")!);
        return (new UISchema("Actor", PreferredEditor.Form, actor.Fields.Where(f => f.Key == "languages").ToList()), options, all.Count);
    }

    [Fact]
    public async Task TheLanguagesField_IsAListOfLanguageEntries_AndOffersEveryLanguageOfThePack()
    {
        var (schema, options, count) = await LoadAsync();

        var field = Assert.Single(schema.Fields);
        Assert.Equal(FieldType.EntityReference, field.Type);
        Assert.Equal("language", field.TargetEntityType);
        Assert.True(field.Multiple);
        Assert.Equal(19, count);

        var values = new Dictionary<string, object>();
        var cut = Render<SchemaForm>(p => p.Add(x => x.Schema, schema).Add(x => x.Values, values).Add(x => x.ReferenceOptions, options));
        cut.WaitForAssertion(() => Assert.Equal(count, cut.FindAll("select[id$='-add'] option").Count(o => !string.IsNullOrEmpty(o.GetAttribute("value")))), Wait);
        Assert.NotEmpty(cut.FindAll("select option[value='thieves-cant']"));
    }

    [Fact]
    public async Task AddingALanguage_StoresItsId_AndAStoredIdIsShownByName_AndCanBeRemoved()
    {
        var (schema, options, _) = await LoadAsync();
        var values = new Dictionary<string, object>();
        var cut = Render<SchemaForm>(p => p.Add(x => x.Schema, schema).Add(x => x.Values, values).Add(x => x.ReferenceOptions, options));

        cut.Find("select[id$='-add']").Change("elvish");
        cut.WaitForAssertion(() => Assert.Equal(new[] { "elvish" }, ((IEnumerable<object>)values["languages"]).Select(o => o.ToString())), Wait);
        cut.WaitForAssertion(() => Assert.Equal(new[] { "Elvish" }, cut.FindAll(Id("reference-languages")).Select(li => li.QuerySelector("span")!.TextContent)), Wait);
        Assert.Empty(cut.FindAll("select option[value='elvish']")); // already chosen: not offered again

        cut.Find("button[aria-label='Remove Elvish']").Click();
        cut.WaitForAssertion(() => Assert.False(values.ContainsKey("languages")), Wait);
    }
}
