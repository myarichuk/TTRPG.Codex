using Codex.Core;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>
/// A property that belongs to a Text or LongText field stays the text the pack printed, however it reads (<c>"2"</c>, <c>2</c>, <c>"0"</c>); a Number field reads as a number, and a property no field names is read as before.
/// The loader used to turn any quoted number into a number, so one field had two types (a Bulk of <c>L</c> and a Bulk of <c>2</c>).
/// </summary>
public class TextFieldsKeepTextTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "text-fields-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static readonly SystemDefinition Demo = Codex.Rules.Systems.SystemDefinitionLoader.Parse("""
        id: demo
        name: Demo
        entityTypes:
          - type: gear
            label: Gear
            folder: gear
            fields:
              - { key: bulk, label: Bulk, type: Text }
              - { key: price, label: Price, type: Text }
              - { key: note, label: Note, type: LongText }
              - { key: weight, label: Weight, type: Number }
        """);

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private async Task<ContentRegistry> LoadAsync()
    {
        Write("base/manifest.yaml", "id: base\nname: Base\nversion: 1.0.0\nsystemId: demo\n");
        // A quoted number, a bare number, a quoted zero, a letter, a LongText that is a number, a Number field written as a quoted number, and a property no field names.
        Write("base/gear/a.yaml", "id: quoted\ntype: gear\nname: Quoted\nproperties:\n  bulk: \"2\"\n  price: \"0\"\n  note: \"12\"\n  weight: \"2\"\n  extra: \"3\"\n");
        Write("base/gear/b.yaml", "id: bare\ntype: gear\nname: Bare\nproperties:\n  bulk: 2\n  price: 0\n  weight: 2.5\n");
        Write("base/gear/c.yaml", "id: light\ntype: gear\nname: Light\nproperties:\n  bulk: L\n  price: 5 sp\n");
        Write("ru/manifest.yaml", "id: base-ru\nname: Base (ru)\nversion: 1.0.0\nsystemId: demo\nkind: translation\nlocale: ru\ntranslationOf: base\ndependencies: [base]\npriority: 5\n");
        Write("ru/gear/gear.yaml", "- id: quoted\n  name: Названный\n  properties:\n    price: \"7\"\n    weight: \"9\"\n");

        var registry = new ContentRegistry();
        var loader = new YamlContentPackLoader(registry);
        await loader.LoadPackAsync(Path.Combine(_root, "base"), Demo);
        await loader.LoadPackAsync(Path.Combine(_root, "ru"), Demo);
        return registry;
    }

    [Fact]
    public async Task ATextField_KeepsTheScalarAsAString_QuotedOrNot_AndAZeroToo()
    {
        var registry = await LoadAsync();

        var quoted = registry.GetEntry("demo", "gear", "quoted")!;
        Assert.Equal("2", Assert.IsType<string>(quoted.Properties["bulk"]));
        Assert.Equal("0", Assert.IsType<string>(quoted.Properties["price"]));
        Assert.Equal("12", Assert.IsType<string>(quoted.Properties["note"])); // LongText too

        var bare = registry.GetEntry("demo", "gear", "bare")!;
        Assert.Equal("2", Assert.IsType<string>(bare.Properties["bulk"]));
        Assert.Equal("0", Assert.IsType<string>(bare.Properties["price"]));

        Assert.Equal("L", registry.GetEntry("demo", "gear", "light")!.Properties["bulk"]);
        Assert.Equal("5 sp", registry.GetEntry("demo", "gear", "light")!.Properties["price"]);
    }

    [Fact]
    public async Task ANumberField_StaysANumber_AndAPropertyNoFieldNamesIsReadAsBefore()
    {
        var registry = await LoadAsync();

        var quoted = registry.GetEntry("demo", "gear", "quoted")!;
        Assert.Equal(2L, quoted.Properties["weight"]);  // a Number field written as "2" is the number 2
        Assert.Equal(3L, quoted.Properties["extra"]);   // no field: the old reading
        Assert.Equal(2.5, registry.GetEntry("demo", "gear", "bare")!.Properties["weight"]);
    }

    [Fact]
    public async Task ATranslatedTextField_StaysText_AndATranslatedNumberFieldIsNeverTranslated()
    {
        var registry = await LoadAsync();

        var shown = registry.Localize(registry.GetEntry("demo", "gear", "quoted")!, "ru-RU");

        Assert.Equal("Названный", shown.Name);
        Assert.Equal("7", Assert.IsType<string>(shown.Properties["price"]));
        Assert.Equal(2L, shown.Properties["weight"]); // a Number field is not display text: the rules' number stays
    }

    /// <summary>The systems that ship, loaded with all their packs: no Text or LongText property is anything but a string, so nothing reads one as a number by accident.</summary>
    [Fact]
    public async Task EveryShippedTextProperty_IsAString()
    {
        var registry = new ContentRegistry();
        var packs = new YamlContentPackLoader(registry);
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance, new ComponentRegistry(), packs);
        await loader.LoadAndInitializeAsync(TestPaths.ContentRoot);

        var checkedFields = 0;
        foreach (var system in loader.Systems.Select(s => loader.GetDefinition(s.Id)!))
        {
            foreach (var type in system.EntityTypes)
            {
                var textKeys = type.Fields.Where(f => f.Type is FieldType.Text or FieldType.LongText).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
                foreach (var entry in registry.GetEntries(system.Id, type.Type, null))
                {
                    foreach (var (key, value) in entry.Properties.Where(p => textKeys.Contains(p.Key)))
                    {
                        checkedFields++;
                        Assert.True(value is string or System.Collections.IEnumerable, $"{system.Id}/{type.Type}/{entry.Id}: {key} is a {value.GetType().Name}");
                    }
                }
            }
        }

        Assert.True(checkedFields > 1000, $"only {checkedFields} Text properties were checked");
    }
}
