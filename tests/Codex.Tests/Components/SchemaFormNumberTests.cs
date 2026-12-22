using System.Globalization;
using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>A number box shows the stored number whatever the reader's language: the browser reads "5" there, and draws "5,0" as an empty box.</summary>
public class SchemaFormNumberTests : ComponentTestBase
{
    public static TheoryData<object, string> Stored => new() { { 5L, "5" }, { 5.0m, "5" }, { 2.5m, "2.5" }, { 2.5, "2.5" }, { "7", "7" } };

    [Theory]
    [MemberData(nameof(Stored))]
    public void ANumberFromTheStore_IsWrittenTheWayTheBrowserReadsIt(object stored, string shown)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru");
        try
        {
            var schema = new UISchema("sheet", PreferredEditor.Form, new List<FieldDefinition> { new("level", "Level", FieldType.Number) });
            var cut = Render<SchemaForm>(p => p.Add(x => x.Schema, schema).Add(x => x.Values, new Dictionary<string, object> { ["level"] = stored }));

            Assert.Equal(shown, cut.Find("input[type=number]").GetAttribute("value"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
